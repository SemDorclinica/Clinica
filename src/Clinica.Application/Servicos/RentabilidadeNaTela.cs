using System.Globalization;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela de RENTABILIDADE POR CONVÊNIO da Gestão AFIRMA. Quem lê o banco é o
/// <see cref="RentabilidadeConvenioService"/>; aqui ficam a janela de meses, as frases de
/// pendência, a comparação "rende mais / rende menos" e o CSV. O valor é o atendimento × preço da
/// tabela; o recebido (Demonstrativos) fica ao lado, sem se somar — nenhuma frase fala de guia.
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
            SemPreco: r.SemPreco,
            Producao: Dinheiro(r.Producao),
            PorAtendimento: r.ProducaoPorAtendimento is { } m ? Dinheiro(m) : Travessao,
            Recebido: Dinheiro(r.Recebido),
            Retido: Dinheiro(r.Retido),
            PercentualRetido: r.PercentualRetido is { } p ? $"{p.ToString("0.##", PtBr)}%" : Travessao,
            // A comparação só aparece com DUAS operadoras medidas, e com empate no valor por
            // atendimento o serviço devolve a mesma operadora nas duas pontas — sem diferença a
            // dizer, a frase não se escreve.
            MelhorEPior: r.MaisRentavel is { } melhor && r.MenosRentavel is { } pior
                         && melhor.ProducaoPorAtendimento != pior.ProducaoPorAtendimento
                ? $"Rende mais por atendimento: {melhor.Convenio} ({Dinheiro(melhor.ProducaoPorAtendimento!.Value)}) · "
                  + $"rende menos: {pior.Convenio} ({Dinheiro(pior.ProducaoPorAtendimento!.Value)})"
                : null,
            Resumo: linhas.Count == 0
                ? "Nenhum atendimento de convênio no período."
                : pendentes == 0
                    ? $"{Plural.Contar(linhas.Count, "convênio", "convênios")} no período."
                    : $"{Plural.Contar(linhas.Count, "convênio", "convênios")} · {pendentes} com atendimento sem preço ou sem pagamento registrado.",
            ComPendencia: pendentes,
            Linhas: linhas);
    }

    public static LinhaDeRentabilidade LinhaDe(RentabilidadeConvenio c) => new(
        // A chave da linha na tela: o nome se repete (duas entradas do cadastro com o mesmo nome), e
        // chave repetida derrubava a sessão na segunda pintura (homologação do PR 108, D110).
        Codigo: c.Codigo,
        // `Convenio` JÁ vem resolvido pelo serviço (CatalogoConvenios.NomeOuCodigo(codigo)).
        Convenio: c.Convenio,
        Atendimentos: c.Atendimentos,
        Producao: c.Producao > 0m ? Dinheiro(c.Producao) : Travessao,
        // Média sobre nenhum atendimento com preço é invenção.
        PorAtendimento: c.ProducaoPorAtendimento is { } m ? Dinheiro(m) : Travessao,
        Recebido: c.Recebido > 0m ? Dinheiro(c.Recebido) : Travessao,
        // Zero retido vira "—": a operadora que não retém e a que não pagou nada apareceriam
        // iguais escritas como "R$ 0,00".
        Retido: c.Retido > 0m ? Dinheiro(c.Retido) : Travessao,
        Pendencias: Pendencias(c),
        TemPendencia: c.SemPreco > 0 || (c.Atendimentos > 0 && c.Recebido <= 0m),
        Fracao: Math.Clamp(c.Fracao, 0, 1));

    /// <summary>
    /// O que falta para o número fechar: atendimento com parte sem preço na tabela e convênio que
    /// ainda não registrou o pagamento do período em Demonstrativos.
    /// </summary>
    public static string Pendencias(RentabilidadeConvenio c)
    {
        var partes = new List<string>();
        if (c.SemPreco > 0) partes.Add($"{c.SemPreco} sem preço na tabela");
        if (c.Atendimentos > 0 && c.Recebido <= 0m) partes.Add("sem pagamento registrado");
        return partes.Count == 0 ? Travessao : string.Join(" · ", partes);
    }

    /// <summary>O CSV que a clínica usa para renegociar tabela com a operadora.</summary>
    public static (IReadOnlyList<string> Cabecalho, IReadOnlyList<IReadOnlyList<string>> Linhas) Csv(PainelDeRentabilidade painel)
        => (["Convenio", "Atendimentos", "Producao tabela", "Producao/atendimento", "Recebido (Demonstrativos)", "Retido", "Pendencias"],
            painel.Linhas.Select(c => (IReadOnlyList<string>)
                [c.Convenio, c.Atendimentos.ToString(PtBr), c.Producao, c.PorAtendimento, c.Recebido, c.Retido, c.Pendencias]).ToList());

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}

public sealed record LinhaDeRentabilidade(
    string Codigo, string Convenio, int Atendimentos, string Producao, string PorAtendimento, string Recebido, string Retido,
    string Pendencias, bool TemPendencia, double Fracao);

public sealed record PainelDeRentabilidade(
    string Periodo, int Atendimentos, int SemPreco, string Producao, string PorAtendimento, string Recebido, string Retido,
    string PercentualRetido, string? MelhorEPior, string Resumo,
    int ComPendencia, IReadOnlyList<LinhaDeRentabilidade> Linhas);
