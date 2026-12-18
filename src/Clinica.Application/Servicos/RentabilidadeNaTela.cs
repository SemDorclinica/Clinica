using System.Globalization;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela de RENTABILIDADE POR CONVÊNIO da Gestão AFIRMA. Quem lê o banco é o
/// <see cref="RentabilidadeConvenioService"/>; aqui ficam a janela de meses, as frases de
/// pendência, a comparação "rende mais / rende menos" e o CSV. Tudo conta pelo atendimento
/// e pelo preço da tabela — nenhuma frase fala de guia.
/// </summary>
public static class RentabilidadeNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private const string Travessao = "—";

    /// <summary>As janelas oferecidas, em meses.</summary>
    public static IReadOnlyList<int> Janelas { get; } = [1, 3, 6, 12];

    public const int JanelaPadrao = 6;

    /// <summary>
    /// Do primeiro dia do mês (N−1 meses atrás) ao último dia do mês corrente — o período é o
    /// do ATENDIMENTO, e o mês corrente entra inteiro.
    /// </summary>
    public static (DateOnly Inicio, DateOnly Fim) Intervalo(DateOnly hoje, int meses)
    {
        meses = Math.Max(1, meses);
        var primeiroDoMes = new DateOnly(hoje.Year, hoje.Month, 1);
        return (primeiroDoMes.AddMonths(-(meses - 1)), primeiroDoMes.AddMonths(1).AddDays(-1));
    }

    public static string RotuloDoPeriodo((DateOnly Inicio, DateOnly Fim) p)
        => $"{p.Inicio.ToString("MM/yyyy", PtBr)} a {p.Fim.ToString("MM/yyyy", PtBr)}";

    public static PainelDeRentabilidade Montar(IReadOnlyList<RentabilidadeConvenio> porConvenio, (DateOnly Inicio, DateOnly Fim) periodo)
    {
        var r = RentabilidadeConvenioService.Resumir(porConvenio);
        var linhas = porConvenio.Select(LinhaDe).ToList();
        var pendentes = linhas.Count(l => l.TemPendencia);

        return new PainelDeRentabilidade(
            Periodo: RotuloDoPeriodo(periodo),
            Atendimentos: r.Atendimentos,
            Producao: Dinheiro(r.Producao),
            Bruto: Dinheiro(r.Bruto),
            Retido: Dinheiro(r.Retido),
            Liquido: Dinheiro(r.Liquido),
            PercentualRetido: r.PercentualRetido is { } p ? $"{p.ToString("0.##", PtBr)}%" : Travessao,
            TaxaGlosa: r.TaxaGlosa is { } g ? $"{g.ToString("0.#", PtBr)}%" : Travessao,
            // A comparação só aparece com DUAS operadoras medidas, e com empate no líquido por
            // atendimento o serviço devolve a mesma operadora nas duas pontas — sem diferença a
            // dizer, a frase não se escreve.
            MelhorEPior: r.MaisRentavel is { } melhor && r.MenosRentavel is { } pior
                         && melhor.LiquidoPorAtendimento != pior.LiquidoPorAtendimento
                ? $"Rende mais por atendimento: {melhor.Convenio} ({Dinheiro(melhor.LiquidoPorAtendimento!.Value)}) · "
                  + $"rende menos: {pior.Convenio} ({Dinheiro(pior.LiquidoPorAtendimento!.Value)})"
                : null,
            Resumo: linhas.Count == 0
                ? "Nenhum atendimento de convênio no período."
                : pendentes == 0
                    ? $"{linhas.Count} convênio(s) no período."
                    : $"{linhas.Count} convênio(s) · {pendentes} com atendimento sem preço ou sem recebimento.",
            ComPendencia: pendentes,
            Linhas: linhas);
    }

    public static LinhaDeRentabilidade LinhaDe(RentabilidadeConvenio c) => new(
        // `Convenio` JÁ vem resolvido pelo serviço (CatalogoConvenios.Nome(codigo)).
        Convenio: c.Convenio,
        Atendimentos: c.Atendimentos,
        Producao: c.Producao > 0m ? Dinheiro(c.Producao) : Travessao,
        Bruto: Dinheiro(c.Bruto),
        // Zero retido vira "—": a operadora que não retém e a que não pagou nada apareceriam
        // iguais escritas como "R$ 0,00".
        Retido: c.Retido > 0m ? Dinheiro(c.Retido) : Travessao,
        Liquido: Dinheiro(c.Liquido),
        // Média sobre nenhum atendimento é invenção.
        PorAtendimento: c.LiquidoPorAtendimento is { } m ? Dinheiro(m) : Travessao,
        Pendencias: Pendencias(c),
        TemPendencia: c.SemPreco > 0 || c.SemRecebimento > 0,
        Fracao: Math.Clamp(c.Fracao, 0, 1));

    /// <summary>
    /// O que falta para o número fechar: sessão sem preço na tabela, atendimento sem nenhum
    /// recebimento vinculado e glosa registrada.
    /// </summary>
    public static string Pendencias(RentabilidadeConvenio c)
    {
        var partes = new List<string>();
        if (c.SemPreco > 0) partes.Add($"{c.SemPreco} sem preço na tabela");
        if (c.SemRecebimento > 0) partes.Add($"{c.SemRecebimento} sem recebimento");
        if (c.ComGlosa > 0) partes.Add($"{c.ComGlosa} com glosa");
        return partes.Count == 0 ? Travessao : string.Join(" · ", partes);
    }

    /// <summary>O CSV que a clínica usa para renegociar tabela com a operadora.</summary>
    public static (IReadOnlyList<string> Cabecalho, IReadOnlyList<IReadOnlyList<string>> Linhas) Csv(PainelDeRentabilidade painel)
        => (["Convenio", "Atendimentos", "Producao tabela", "Recebido", "Retido", "Liquido", "Liquido/atendimento", "Pendencias"],
            painel.Linhas.Select(c => (IReadOnlyList<string>)
                [c.Convenio, c.Atendimentos.ToString(PtBr), c.Producao, c.Bruto, c.Retido, c.Liquido, c.PorAtendimento, c.Pendencias]).ToList());

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}

public sealed record LinhaDeRentabilidade(
    string Convenio, int Atendimentos, string Producao, string Bruto, string Retido, string Liquido,
    string PorAtendimento, string Pendencias, bool TemPendencia, double Fracao);

public sealed record PainelDeRentabilidade(
    string Periodo, int Atendimentos, string Producao, string Bruto, string Retido, string Liquido,
    string PercentualRetido, string TaxaGlosa, string? MelhorEPior, string Resumo,
    int ComPendencia, IReadOnlyList<LinhaDeRentabilidade> Linhas);
