using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>O que o motivo do fechamento diz que ele é. O motivo é texto livre: o que não começa por férias ou folga é "outro".</summary>
public enum NaturezaDaAusencia { Ferias, Folga, Outra }

/// <summary>Um período em que o profissional não atende (um fechamento de agenda só dele).</summary>
public sealed record AusenciaNaTela(
    int BloqueioId, int ProfissionalId, string Profissional, DateTime Inicio, DateTime Fim, string Motivo,
    NaturezaDaAusencia Natureza, int DiasNoAno, bool EmCurso, bool Futura, int MarcadosDentro)
{
    public string Periodo => FolgasDaEquipe.Periodo(Inicio, Fim);
}

/// <summary>A linha de cada profissional: quantos dias fora no ano, e o que está em curso ou vem a seguir.</summary>
public sealed record AusenciasDoProfissional(
    int ProfissionalId, string Nome, bool Ativo, int DiasDeFerias, int DiasDeFolga, int DiasOutros,
    AusenciaNaTela? EmCurso, AusenciaNaTela? Proxima)
{
    public int DiasFora => DiasDeFerias + DiasDeFolga + DiasOutros;
}

/// <summary>O quadro da aba "Folgas e férias": o resumo por pessoa e a lista do ano.</summary>
public sealed record QuadroDeAusencias(
    int Ano, IReadOnlyList<AusenciasDoProfissional> PorProfissional, IReadOnlyList<AusenciaNaTela> Periodos)
{
    /// <summary>Quem está fora hoje.</summary>
    public int ForaHoje => PorProfissional.Count(p => p.EmCurso is not null);

    /// <summary>Sessões marcadas dentro de uma ausência que ainda não passou: alguém precisa remarcar.</summary>
    public int SessoesARemarcar => Periodos.Where(p => p.EmCurso || p.Futura).Sum(p => p.MarcadosDentro);

    /// <summary>Quantos começam nos próximos 30 dias.</summary>
    public int ProximosTrintaDias { get; init; }
}

/// <summary>
/// Folgas e férias da equipe (Gerente v2, #108, etapa B item 1). NÃO há tabela nova: a ausência é o
/// MESMO fechamento de agenda (<see cref="BloqueioAgenda"/>) que a agenda já respeita — só o de um
/// profissional (feriado da clínica e sala em manutenção não entram). A natureza sai do motivo; a
/// conta dos dias é por dia de CALENDÁRIO tocado no ano (o fim é exclusivo: terminar à meia-noite
/// não conta o dia seguinte). Pura, com teste.
/// </summary>
public static class FolgasDaEquipe
{
    public static NaturezaDaAusencia Natureza(string? motivo)
    {
        var m = Normalizar(motivo);
        if (m.StartsWith("ferias", StringComparison.Ordinal)) return NaturezaDaAusencia.Ferias;
        if (m.StartsWith("folga", StringComparison.Ordinal) || m.StartsWith("day off", StringComparison.Ordinal))
            return NaturezaDaAusencia.Folga;
        return NaturezaDaAusencia.Outra;
    }

    public static string Rotulo(NaturezaDaAusencia n) => n switch
    {
        NaturezaDaAusencia.Ferias => "Férias",
        NaturezaDaAusencia.Folga => "Folga",
        _ => "Outro"
    };

    /// <summary>O último dia tocado: o fim é exclusivo, então terminar exatamente à meia-noite fecha o dia anterior.</summary>
    public static DateOnly UltimoDia(DateTime inicio, DateTime fim)
    {
        var ultimo = fim.TimeOfDay == TimeSpan.Zero && fim > inicio ? fim.Date.AddDays(-1) : fim.Date;
        return DateOnly.FromDateTime(ultimo < inicio.Date ? inicio.Date : ultimo);
    }

    /// <summary>Dias de calendário do período dentro do ano.</summary>
    public static int DiasNoAno(DateTime inicio, DateTime fim, int ano)
    {
        var primeiro = DateOnly.FromDateTime(inicio.Date);
        var ultimo = UltimoDia(inicio, fim);
        var de = primeiro.Year < ano ? new DateOnly(ano, 1, 1) : primeiro;
        var ate = ultimo.Year > ano ? new DateOnly(ano, 12, 31) : ultimo;
        return ate < de ? 0 : ate.DayNumber - de.DayNumber + 1;
    }

    public static string Periodo(DateTime inicio, DateTime fim)
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var primeiro = DateOnly.FromDateTime(inicio.Date);
        var ultimo = UltimoDia(inicio, fim);
        if (primeiro == ultimo)
        {
            var diaInteiro = inicio.TimeOfDay == TimeSpan.Zero && (fim.TimeOfDay == TimeSpan.Zero || fim.TimeOfDay >= new TimeSpan(23, 59, 0));
            return diaInteiro ? primeiro.ToString("dd/MM/yyyy", pt) : $"{primeiro.ToString("dd/MM/yyyy", pt)} · {inicio:HH:mm} às {fim:HH:mm}";
        }
        var dias = ultimo.DayNumber - primeiro.DayNumber + 1;
        return $"{primeiro.ToString("dd/MM", pt)} a {ultimo.ToString("dd/MM/yyyy", pt)} · {dias} dias";
    }

    /// <summary>
    /// Monta o quadro do ano. <paramref name="bloqueios"/> pode trazer qualquer fechamento: só entra o que é de
    /// UM profissional. <paramref name="marcadosDentro"/>: sessões marcadas dentro de cada fechamento (por id).
    /// </summary>
    public static QuadroDeAusencias Montar(
        int ano, IEnumerable<Profissional> profissionais, IEnumerable<BloqueioAgenda> bloqueios,
        IReadOnlyDictionary<int, int> marcadosDentro, DateTime agora)
    {
        var equipe = profissionais.ToList();
        var nomes = equipe.ToDictionary(p => p.Id, p => p.Rotulo);
        var periodos = bloqueios
            .Where(b => b.ProfissionalId is { } id && nomes.ContainsKey(id))
            .Select(b => new AusenciaNaTela(
                b.Id, b.ProfissionalId!.Value, nomes[b.ProfissionalId.Value], b.Inicio, b.Fim, b.Motivo,
                Natureza(b.Motivo), DiasNoAno(b.Inicio, b.Fim, ano),
                EmCurso: b.Inicio <= agora && agora < b.Fim, Futura: b.Inicio > agora,
                MarcadosDentro: marcadosDentro.TryGetValue(b.Id, out var n) ? n : 0))
            .Where(a => a.DiasNoAno > 0 || a.EmCurso || a.Futura)
            .OrderBy(a => a.Inicio).ThenBy(a => a.Profissional, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var porProfissional = equipe
            .Select(p =>
            {
                var dele = periodos.Where(a => a.ProfissionalId == p.Id).ToList();
                int Soma(NaturezaDaAusencia n) => dele.Where(a => a.Natureza == n).Sum(a => a.DiasNoAno);
                return new AusenciasDoProfissional(p.Id, p.Rotulo, p.Ativo,
                    Soma(NaturezaDaAusencia.Ferias), Soma(NaturezaDaAusencia.Folga), Soma(NaturezaDaAusencia.Outra),
                    dele.FirstOrDefault(a => a.EmCurso), dele.FirstOrDefault(a => a.Futura));
            })
            // Inativo só aparece se teve ausência no ano: a lista é de quem atende.
            .Where(p => p.Ativo || p.DiasFora > 0)
            .OrderByDescending(p => p.EmCurso is not null)
            .ThenBy(p => p.Proxima?.Inicio ?? DateTime.MaxValue)
            .ThenBy(p => p.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new QuadroDeAusencias(ano, porProfissional, periodos)
        {
            ProximosTrintaDias = periodos.Count(a => a.Futura && a.Inicio <= agora.AddDays(30))
        };
    }

    private static string Normalizar(string? s)
    {
        var t = (s ?? string.Empty).Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(t.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
}
