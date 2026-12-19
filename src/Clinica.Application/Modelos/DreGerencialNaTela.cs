using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A DRE gerencial do mês, pelo ATENDIMENTO (Gerente v2, Resultado do mês): o que a clínica PRODUZIU
/// (atendimento × preço de tabela, ou o que entrou no balcão do particular), menos o repasse dos
/// profissionais, dá a margem de contribuição; menos as despesas do mês (competência), dá o resultado.
/// Não entra insumo nem taxa de convênio: isso é a Margem por sessão, uma porta só para essa pergunta.
/// </summary>
public sealed record DreGerencial(
    int Ano,
    int Mes,
    decimal Produzido,
    int AtendimentosComPreco,
    int AtendimentosSemPreco,
    decimal Repasse,
    decimal Despesas)
{
    public decimal MargemDeContribuicao => Produzido - Repasse;
    public decimal Resultado => MargemDeContribuicao - Despesas;

    /// <summary>Quantas sessões realizadas o mês teve (com ou sem preço): a base do ponto de equilíbrio pela realidade.</summary>
    public int SessoesRealizadas { get; init; }

    /// <summary>Atendimentos do mês com guia em não conformidade: já estão no produzido (é problema da guia), avisados à parte.</summary>
    public int AtendimentosComGuiaEmNaoConformidade { get; init; }

    /// <summary>As despesas do mês por categoria, pela competência (as mesmas categorias do Teto de gasto).</summary>
    public IReadOnlyList<DespesaPorCategoria> Categorias { get; init; } = [];

    /// <summary>Nada produzido e nada gasto: o mês ainda não tem o que contar.</summary>
    public bool Vazio => Produzido == 0m && Despesas == 0m && AtendimentosSemPreco == 0;
}

/// <summary>A frase da DRE, pura. A tela só mostra.</summary>
public static class DreGerencialNaTela
{
    private static readonly System.Globalization.CultureInfo PtBr = new("pt-BR");

    /// <summary>"38%" da margem sobre o produzido, ou "—" sem produção (zero diria que não sobrou nada).</summary>
    public static string MargemSobreProduzido(DreGerencial d)
        => d.Produzido > 0m ? (d.MargemDeContribuicao / d.Produzido).ToString("P0", PtBr) : "—";

    /// <summary>O que ficou de fora do produzido, em uma frase; nulo quando nada ficou. Convênio com uma guia sem
    /// preço entra com o que tem preço (como na Produção pela tabela), por isso "o que falta".</summary>
    public static string? SemPreco(DreGerencial d)
        => d.AtendimentosSemPreco == 0 ? null
            : d.AtendimentosSemPreco == 1
                ? "1 atendimento sem preço apurado: o que falta não entra no produzido."
                : $"{d.AtendimentosSemPreco} atendimentos sem preço apurado: o que falta não entra no produzido.";
}

/// <summary>Uma categoria de despesa do mês, pela competência.</summary>
public sealed record DespesaPorCategoria(string Categoria, decimal Valor);

/// <summary>
/// O ponto de equilíbrio do mês (referência Salte): quantas sessões a clínica precisa para o que produz, menos o
/// repasse, cobrir as despesas. É a margem média por sessão COM PREÇO (produzido − repasse, sobre essas sessões).
/// Não há marcação de despesa fixa no cadastro de categorias: por isso todas as despesas entram, e a tela diz isso.
/// </summary>
public sealed record PontoDeEquilibrio(
    int? SessoesParaEmpatar,
    decimal? MargemMediaPorSessao,
    int SessoesRealizadas,
    decimal Despesas);

public static class PontoDeEquilibrioNaTela
{
    /// <summary>Sem margem positiva por sessão não há volume que empate: o ponto é nulo, e a frase diz por quê.</summary>
    public static PontoDeEquilibrio Montar(DreGerencial d)
    {
        var base_ = d.AtendimentosComPreco;
        decimal? margemMedia = base_ > 0 ? Math.Round(d.MargemDeContribuicao / base_, 2) : null;
        int? sessoes = null;
        if (d.Despesas <= 0m) sessoes = 0;
        else if (margemMedia is { } m && m > 0m) sessoes = (int)Math.Ceiling(d.Despesas / m);
        return new PontoDeEquilibrio(sessoes, margemMedia, d.SessoesRealizadas, d.Despesas);
    }

    /// <summary>
    /// A conta de despesas por categoria pela COMPETÊNCIA: saída do mês (pela data do fato), sem o cancelado.
    /// Lançamento sem categoria vai para "Sem categoria", nunca some. Ordem: a maior primeiro.
    /// </summary>
    public static IReadOnlyList<DespesaPorCategoria> DespesasDaCompetencia(
        IEnumerable<LancamentoDatado> lancamentos, DateOnly inicio, DateOnly fim)
        => lancamentos
            .Where(l => l.Tipo == TipoLancamento.Saida && l.Status != StatusLancamento.Cancelado
                        && l.Data >= inicio && l.Data <= fim)
            .GroupBy(l => string.IsNullOrWhiteSpace(l.Categoria) ? "Sem categoria" : l.Categoria!.Trim())
            .Select(g => new DespesaPorCategoria(g.Key, g.Sum(l => l.Valor)))
            .OrderByDescending(d => d.Valor)
            .ThenBy(d => d.Categoria, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), true))
            .ToList();

    /// <summary>"42 sessões", ou "—" sem margem por sessão para dividir.</summary>
    public static string Sessoes(int? n) => n is { } k ? (k == 1 ? "1 sessão" : $"{k} sessões") : "—";

    /// <summary>A frase de baixo do ponto: o que ele quer dizer e o que ficou de fora dele.</summary>
    public static string Frase(PontoDeEquilibrio p)
    {
        if (p.Despesas <= 0m) return "Sem despesa no mês: nada a cobrir.";
        if (p.SessoesParaEmpatar is null)
            return "A margem por sessão não é positiva: nenhum volume de sessões cobre as despesas com o preço atual.";
        return $"Empata com {Sessoes(p.SessoesParaEmpatar)} no mês; a clínica fez {p.SessoesRealizadas}. "
             + "Todas as despesas entram: o cadastro ainda não marca quais são fixas.";
    }
}
