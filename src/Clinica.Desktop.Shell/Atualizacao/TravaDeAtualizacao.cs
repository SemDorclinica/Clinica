using System.IO;
using System.Text.Json;

namespace Clinica.Atualizacao;

/// <summary>
/// A TRAVA CONTRA O LAÇO DE ATUALIZAÇÃO (dez/2026, pedido do dono). Memória, em disco e entre uma
/// abertura e outra, da versão que o app mandou instalar ao fechar.
///
/// <para><b>O laço de out/2026:</b> o <c>Update.exe</c> do Velopack não conseguia trocar a pasta do app
/// ("O arquivo já está sendo usado por outro processo") e, chamado com reinício, reabria a versão
/// ANTIGA — que achava a mesma novidade no feed e mandava instalar de novo, sem memória nenhuma entre
/// aberturas. O dono reinstalou por acesso remoto. Lição em <c>docs/agentes/convencoes.md</c>.</para>
///
/// <para>As regras, todas aqui e com teste (<c>TravaDeAtualizacaoTests</c>):</para>
/// <list type="number">
/// <item>Só se agenda versão MAIOR que a instalada (sem downgrade, sem reaplicar a mesma).</item>
/// <item>Ao agendar, grava qual versão, de qual, e quando (<see cref="Registrar"/>), ANTES de entregar ao Velopack.</item>
/// <item>Na abertura seguinte (<see cref="ConferirAbertura"/>): se a instalada ainda é menor que a agendada,
/// a instalação falhou — aquela versão fica suspensa até <see cref="Intervalo"/> depois da tentativa, e a
/// frase vai para o log.</item>
/// <item>No máximo UMA tentativa por versão a cada <see cref="Intervalo"/>.</item>
/// </list>
///
/// <para>Nunca lança. Arquivo ilegível ou pasta sem permissão valem como "sem registro": o pior caso é
/// tentar uma vez por abertura — e, sem reinício automático em lugar nenhum, isso não vira laço.</para>
/// </summary>
public sealed class TravaDeAtualizacao(string arquivo)
{
    /// <summary>Uma tentativa por versão por dia.</summary>
    public static readonly TimeSpan Intervalo = TimeSpan.FromHours(24);

    /// <summary>O que fica gravado. Público só para o JSON e os testes.</summary>
    public sealed record Registro(
        string? Agendada = null, string? De = null, DateTime? AgendadaEmUtc = null,
        string? Suspensa = null, DateTime? SuspensaAteUtc = null);

    /// <summary>
    /// <c>%LocalAppData%\ClinicaSemDor\atualizacao\&lt;app&gt;.json</c> — fora da pasta versionada do
    /// Velopack (sobrevive à instalação) e um arquivo por app (os cinco podem estar na mesma máquina).
    /// </summary>
    public static string ArquivoPadrao(string app) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ClinicaSemDor", "atualizacao", $"{app}.json");

    /// <summary>
    /// Chamar UMA vez por abertura, antes de procurar novidade. Devolve a frase para o log quando a
    /// instalação agendada na sessão anterior não aconteceu; <c>null</c> quando não há o que dizer.
    /// </summary>
    public string? ConferirAbertura(string instalada, DateTime agoraUtc)
    {
        var r = Ler();
        if (r?.Agendada is not { } agendada) return null;

        if (VersaoDoApp.Comparar(instalada, agendada) >= 0)
        {
            // Instalou (ou já está à frente): a memória da tentativa não serve mais.
            Gravar(new Registro());
            return null;
        }

        var tentativa = r.AgendadaEmUtc is { } em && em <= agoraUtc ? em : agoraUtc;
        var ate = tentativa + Intervalo;
        Gravar(new Registro(Suspensa: agendada, SuspensaAteUtc: ate));
        return $"A versão {agendada} foi agendada para instalar ao fechar em {tentativa.ToLocalTime():dd/MM/yyyy HH:mm} " +
               $"e não foi instalada: o app abriu de novo na {instalada}. Ela não será tentada outra vez antes de " +
               $"{ate.ToLocalTime():dd/MM/yyyy HH:mm}. O motivo está no log do Velopack " +
               "(%LOCALAPPDATA%\\velopack\\velopack_<app>.log); o comum é outra janela do app aberta ou o antivírus.";
    }

    /// <summary><c>null</c> quando pode agendar <paramref name="alvo"/>; senão, o porquê (para o log).</summary>
    public string? MotivoParaNaoAgendar(string instalada, string alvo, DateTime agoraUtc)
    {
        if (!VersaoDoApp.Valida(instalada) || !VersaoDoApp.Valida(alvo))
            return $"Versão ilegível (instalada \"{instalada}\", no feed \"{alvo}\"): nada é agendado.";
        if (VersaoDoApp.Comparar(alvo, instalada) <= 0)
            return $"A versão do feed ({alvo}) não é maior que a instalada ({instalada}): nada é agendado.";

        var r = Ler();
        if (r is null) return null;
        if (Igual(r.Suspensa, alvo) && r.SuspensaAteUtc is { } ate && agoraUtc < ate)
            return $"A versão {alvo} falhou ao instalar e está suspensa até {ate.ToLocalTime():dd/MM/yyyy HH:mm}.";
        if (Igual(r.Agendada, alvo) && r.AgendadaEmUtc is { } em && agoraUtc - em < Intervalo && em <= agoraUtc)
            return $"A versão {alvo} já foi agendada em {em.ToLocalTime():dd/MM/yyyy HH:mm}; uma tentativa por dia.";
        return null;
    }

    /// <summary>Anota a tentativa. Chamar ANTES de entregar ao Velopack: se ele derrubar o processo, a memória já existe.</summary>
    public void Registrar(string instalada, string alvo, DateTime agoraUtc)
    {
        var r = Ler() ?? new Registro();
        Gravar(r with { Agendada = alvo, De = instalada, AgendadaEmUtc = agoraUtc });
    }

    /// <summary>O que está gravado (para os testes e o diagnóstico); <c>null</c> sem arquivo ou ilegível.</summary>
    public Registro? Ler()
    {
        try
        {
            return File.Exists(arquivo) ? JsonSerializer.Deserialize<Registro>(File.ReadAllText(arquivo)) : null;
        }
        catch
        {
            return null;
        }
    }

    private void Gravar(Registro r)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            File.WriteAllText(arquivo, JsonSerializer.Serialize(r));
        }
        catch
        {
            // Sem disco/permissão: segue sem memória. Sem reinício automático, isso não vira laço.
        }
    }

    private static bool Igual(string? a, string b) => a is not null && VersaoDoApp.Comparar(a, b) == 0;
}

/// <summary>
/// Comparação de versões no formato do Velopack (SemVer 2: <c>1.2.65</c>, <c>1.2.65-beta.1</c>,
/// metadados após <c>+</c> ignorados). Pura, sem o pacote do Velopack, para a trava ser testável.
/// </summary>
public static class VersaoDoApp
{
    public static bool Valida(string? v) => Partes(v) is not null;

    /// <summary>Negativo se a &lt; b, zero se iguais, positivo se a &gt; b. Ilegível conta como a menor de todas.</summary>
    public static int Comparar(string? a, string? b)
    {
        var pa = Partes(a); var pb = Partes(b);
        if (pa is null || pb is null) return (pa is null ? 0 : 1) - (pb is null ? 0 : 1);
        var (na, ra) = pa.Value; var (nb, rb) = pb.Value;
        for (var i = 0; i < Math.Max(na.Length, nb.Length); i++)
        {
            var c = (i < na.Length ? na[i] : 0).CompareTo(i < nb.Length ? nb[i] : 0);
            if (c != 0) return c;
        }
        if (ra.Length == 0 || rb.Length == 0) return (ra.Length == 0 ? 1 : 0) - (rb.Length == 0 ? 1 : 0); // sem pré > com pré
        for (var i = 0; i < Math.Min(ra.Length, rb.Length); i++)
        {
            var xa = long.TryParse(ra[i], out var la); var xb = long.TryParse(rb[i], out var lb);
            var c = xa && xb ? la.CompareTo(lb) : xa ? -1 : xb ? 1 : string.CompareOrdinal(ra[i], rb[i]);
            if (c != 0) return c;
        }
        return ra.Length.CompareTo(rb.Length);
    }

    private static (long[] Numeros, string[] Pre)? Partes(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var s = v.Trim().TrimStart('v', 'V');
        var mais = s.IndexOf('+'); if (mais >= 0) s = s[..mais];
        var traco = s.IndexOf('-');
        var nucleo = traco >= 0 ? s[..traco] : s;
        var pre = traco >= 0 ? s[(traco + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries) : [];
        var numeros = nucleo.Split('.');
        if (numeros.Length is < 1 or > 4) return null;
        var n = new long[numeros.Length];
        for (var i = 0; i < numeros.Length; i++)
            if (!long.TryParse(numeros[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n[i]))
                return null;
        return (n, pre);
    }
}
