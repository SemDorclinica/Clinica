using System.Globalization;
using System.Text.RegularExpressions;

namespace Clinica.Domain;

/// <summary>Uma linha do extrato do banco, como o OFX a entrega.</summary>
/// <param name="Id">
/// O <c>FITID</c> — identificador que o BANCO dá à transação. É a chave de idempotência
/// da conciliação: importar o mesmo extrato duas vezes não pode conciliar nada duas vezes.
/// </param>
/// <param name="Data">Quando o dinheiro se moveu na conta (<c>DTPOSTED</c>).</param>
/// <param name="Valor">Positivo = entrou; negativo = saiu. É o sinal do próprio OFX.</param>
/// <param name="Descricao">O <c>MEMO</c> — "PIX RECEBIDO MARIA", "PAGTO ALUGUEL".</param>
public sealed record LinhaExtrato(string Id, DateOnly Data, decimal Valor, string Descricao)
{
    public bool IdentidadeBancariaInformada { get; init; } = true;
    public bool Entrada => Valor > 0;

    /// <summary>Quanto se moveu, sem sinal — é o que casa com o valor do lançamento.</summary>
    public decimal ValorAbsoluto => Math.Abs(Valor);
}

/// <summary>O extrato inteiro: as linhas e o período que o arquivo cobre.</summary>
public sealed record Extrato(
    IReadOnlyList<LinhaExtrato> Linhas, DateOnly? Inicio, DateOnly? Fim, string? Conta)
{
    public string? IdentificacaoConta { get; init; }

    /// <summary>
    /// Transações que o leitor NÃO aproveitou, ditas em frases (A10 e A22, homologação
    /// 11/12/2026): valor ilegível, FITID repetido no mesmo arquivo, data fora do período que
    /// o próprio arquivo declara. Antes eram puladas em silêncio.
    /// </summary>
    public IReadOnlyList<string> Avisos { get; init; } = [];
}

/// <summary>
/// LEITOR DE OFX (parcela 63) — o extrato que o banco exporta.
///
/// Até aqui o extrato era conferido A OLHO contra a tela de recebíveis: a pessoa abria o
/// internet banking de um lado, o sistema do outro, e comparava linha por linha. É o
/// último lugar do financeiro em que a conferência do mês depende de alguém não se
/// distrair.
///
/// <b>Por que um leitor à mão e não uma biblioteca:</b> os cinco apps se auto-atualizam
/// por Velopack, e dependência nova é risco desproporcional — a mesma decisão que fez os
/// gráficos serem desenhados com os tokens. O OFX 1.x é SGML simples, e o que a
/// conciliação precisa dele são cinco campos.
///
/// ⚠️ <b>O OFX 1.x tem tags que NÃO FECHAM</b> (<c>&lt;TRNAMT&gt;-150.00</c> e ponto), e é
/// por isso que ler isto com um parser de XML não funciona: o arquivo não é XML bem
/// formado. O valor de um campo vai da tag até a próxima tag ou até o fim da linha.
/// O OFX 2.x é XML de verdade e passa pelo mesmo caminho, porque as tags fechadas também
/// terminam numa tag ("&lt;/TRNAMT&gt;").
/// </summary>
public static class LeitorOfx
{
    /// <summary>Nenhuma transação do extrato da clínica é anterior a 2000 (mesma régua de <c>DatasDigitadas</c>).</summary>
    private const int AnoMinimo = 2000;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// Valor a partir do qual a linha é tida como absurda (D51, 11/12/2026): um arquivo
    /// adulterado ou mal exportado trazia R$ 999.999.999.999,99, e a linha entrava na conferência.
    /// </summary>
    public const decimal ValorAbsurdo = 1_000_000_000m;

    private static readonly Regex Transacao = new(
        @"<STMTTRN>(?<corpo>.*?)</STMTTRN>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Um campo do OFX: da tag até a próxima "&lt;" ou o fim da linha. Cobre as duas
    /// versões do formato sem precisar saber qual está lendo.
    /// </summary>
    private static string? Campo(string corpo, string tag)
    {
        var m = Regex.Match(
            corpo, $@"<{tag}>(?<v>[^<\r\n]*)", RegexOptions.IgnoreCase);

        var v = m.Success ? m.Groups["v"].Value.Trim() : null;
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    /// <summary>
    /// Lê o extrato. Linha sem data ou sem valor é IGNORADA em silêncio — o arquivo tem
    /// blocos de cabeçalho e de saldo que não são transação, e tratá-los como erro faria
    /// um extrato perfeitamente válido ser recusado.
    ///
    /// O que NÃO é ignorado é o arquivo inteiro sem uma transação: quem chamou precisa
    /// distinguir "extrato vazio" de "escolhi o arquivo errado", e é a contagem zero que
    /// permite a tela dizer isso.
    /// </summary>
    public static Extrato Ler(string conteudo)
    {
        if (string.IsNullOrWhiteSpace(conteudo))
            return new Extrato([], null, null, null);

        var linhas = new List<LinhaExtrato>();
        var ilegiveis = new List<string>();
        var repetidas = 0;
        var semData = new List<string>();
        var absurdas = new List<decimal>();
        var fitids = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match m in Transacao.Matches(conteudo))
        {
            var corpo = m.Groups["corpo"].Value;

            // D51: transação COM valor e sem data válida (ausente, ilegível ou antes de 2000)
            // era pulada em silêncio — agora vira aviso. Bloco sem valor nem data continua
            // sendo ignorado: não é transação.
            if (LerData(Campo(corpo, "DTPOSTED")) is not { } data || data.Year < AnoMinimo)
            {
                if (Campo(corpo, "TRNAMT") is not null) semData.Add(Campo(corpo, "DTPOSTED") ?? "sem data");
                continue;
            }
            if (LerValor(Campo(corpo, "TRNAMT")) is not { } valor)
            {
                if (Campo(corpo, "TRNAMT") is { } bruto) ilegiveis.Add(bruto);
                continue;
            }
            if (Math.Abs(valor) >= ValorAbsurdo)
            {
                absurdas.Add(valor);
                continue;
            }
            // A10: o mesmo FITID duas vezes no arquivo é a mesma transação — conciliar as
            // duas casaria um lançamento a uma linha que não existe.
            if (Campo(corpo, "FITID") is { } fitid && !fitids.Add(fitid))
            {
                repetidas++;
                continue;
            }

            // Sem FITID o banco não deu identificador — cai para um sintético com os
            // dados da própria linha. Não é tão bom (dois PIX iguais no mesmo dia
            // colidem), mas é melhor do que descartar a transação por falta de um campo
            // que alguns bancos simplesmente não mandam.
            var id = Campo(corpo, "FITID")
                     ?? $"{data:yyyyMMdd}|{valor.ToString(CultureInfo.InvariantCulture)}|{linhas.Count}";

            var descricao = Campo(corpo, "MEMO")
                            ?? Campo(corpo, "NAME")
                            ?? Campo(corpo, "TRNTYPE")
                            ?? "—";

            linhas.Add(new LinhaExtrato(id, data, valor, descricao)
                { IdentidadeBancariaInformada = Campo(corpo, "FITID") is not null });
        }

        var declaradoInicio = LerData(Campo(conteudo, "DTSTART"));
        var declaradoFim = LerData(Campo(conteudo, "DTEND"));
        var avisos = new List<string>();
        if (ilegiveis.Count > 0)
            avisos.Add(ilegiveis.Count == 1
                ? $"1 linha não pôde ser lida (valor '{ilegiveis[0]}')."
                : $"{ilegiveis.Count} linhas não puderam ser lidas (valores {string.Join(", ", ilegiveis.Take(3).Select(v => $"'{v}'"))}).");
        if (repetidas > 0)
            avisos.Add(repetidas == 1 ? "1 linha repetida (mesmo identificador do banco) foi ignorada."
                                      : $"{repetidas} linhas repetidas (mesmo identificador do banco) foram ignoradas.");
        if (semData.Count > 0)
            avisos.Add(semData.Count == 1
                ? $"1 linha foi ignorada por não ter data válida ('{semData[0]}')."
                : $"{semData.Count} linhas foram ignoradas por não terem data válida ({string.Join(", ", semData.Take(3).Select(v => $"'{v}'"))}).");
        if (absurdas.Count > 0)
            avisos.Add(absurdas.Count == 1
                ? $"1 linha foi ignorada por ter valor fora do normal ({absurdas[0].ToString("N2", PtBr)}): confira o arquivo no banco."
                : $"{absurdas.Count} linhas foram ignoradas por terem valor fora do normal ({string.Join(", ", absurdas.Take(3).Select(v => v.ToString("N2", PtBr)))}): confira o arquivo no banco.");
        var fora = linhas.Where(l => (declaradoInicio is { } di && l.Data < di) || (declaradoFim is { } df && l.Data > df))
            .Select(l => l.Data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)).ToList();
        if (fora.Count > 0)
            avisos.Add(fora.Count == 1
                ? $"1 linha tem data fora do período que o próprio arquivo declara ({fora[0]})."
                : $"{fora.Count} linhas têm data fora do período que o próprio arquivo declara ({string.Join(", ", fora.Distinct().Take(5))}).");
        // D51: o extrato de conta em outra moeda não se confere contra o caixa em reais.
        if (Campo(conteudo, "CURDEF") is { } moeda && !moeda.Equals("BRL", StringComparison.OrdinalIgnoreCase))
            avisos.Add($"O arquivo declara a moeda '{moeda}', não real (BRL): confira se é o extrato da conta certa.");

        return new Extrato(
            linhas,
            declaradoInicio ?? linhas.MinBy(l => l.Data)?.Data,
            declaradoFim ?? linhas.MaxBy(l => l.Data)?.Data,
            Campo(conteudo, "ACCTID"))
        {
            IdentificacaoConta = Campo(conteudo, "ACCTID") is { } conta
                ? $"{Campo(conteudo, "BANKID")}|{Campo(conteudo, "BRANCHID")}|{conta}" : null,
            Avisos = avisos
        };
    }

    /// <summary>
    /// A data do OFX é <c>AAAAMMDD</c> com hora e fuso opcionais
    /// (<c>20260805120000[-3:BRT]</c>). Só os oito primeiros dígitos importam: o que a
    /// conciliação casa é o DIA em que o dinheiro se moveu, e o fuso do arquivo do banco
    /// não muda isso.
    /// </summary>
    private static DateOnly? LerData(string? texto)
    {
        if (texto is null || texto.Length < 8) return null;

        return DateOnly.TryParseExact(
            texto[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
    }

    /// <summary>
    /// O valor do OFX é SEMPRE com ponto decimal (o formato é internacional), e o sinal
    /// diz a direção.
    ///
    /// ⚠️ Lido com <see cref="CultureInfo.InvariantCulture"/> de propósito: numa máquina
    /// em pt-BR, "-150.00" lido na cultura local viraria <b>-15000</b>, e a conciliação
    /// apontaria uma diferença de cem vezes sem ninguém entender por quê. É a mesma
    /// armadilha que o <c>ParametrosService</c> já evita ao ler número que precisa voltar
    /// a ser número.
    ///
    /// A22 (homologação 11/12/2026): há banco que exporta com VÍRGULA decimal ("150,00",
    /// "-1.250,00"). Lido em invariante, "150,00" virava 15000 (a vírgula passava por milhar)
    /// e "1.250,00" era pulado em silêncio. Regra: quando há vírgula e ela é o ÚLTIMO
    /// separador, ela é a decimal e o ponto é milhar; senão, o formato padrão do OFX.
    /// </summary>
    public static decimal? LerValor(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Trim();
        var virgula = t.LastIndexOf(',');
        if (virgula >= 0 && virgula > t.LastIndexOf('.'))
        {
            // Vírgula decimal: no máximo 2 casas depois dela; o ponto, se houver, é milhar.
            if (t.Length - virgula - 1 is < 1 or > 2) return null;
            t = t.Replace(".", "").Replace(',', '.');
        }
        else if (virgula >= 0)
        {
            // "1,250.00": vírgula de milhar no padrão americano — tirada antes de ler.
            t = t.Replace(",", "");
        }
        return decimal.TryParse(t, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
