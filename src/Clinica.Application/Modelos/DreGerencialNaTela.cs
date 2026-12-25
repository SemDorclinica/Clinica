using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A DRE do mês, a única da Gestão (dez/2026, nova Gestão: antes havia três resultados na mesma tela). Conta pelo
/// ATENDIMENTO: a receita das sessões realizadas (convênio × tabela, particular pelo que entrou no balcão), menos as
/// taxas e os impostos descontados dela, menos o repasse dos profissionais, dá a margem de contribuição; menos as
/// despesas do mês (competência, pagas ou não), dá o resultado.
///
/// O repasse apurado vira conta a pagar na categoria "REPASSE": ela fica FORA das despesas, senão o mesmo repasse
/// saía duas vezes. O insumo não é descontado aqui: a compra dele já é despesa do mês em que foi feita, e o consumo
/// por sessão aparece na margem por sessão (Indicadores e metas).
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
    /// <summary>A parte da receita que é das sessões particulares; o resto é de convênio.</summary>
    public decimal ReceitaParticular { get; init; }
    public decimal ReceitaConvenio => Produzido - ReceitaParticular;

    /// <summary>A taxa da maquininha descontada dos recebimentos das sessões do mês.</summary>
    public decimal Taxas { get; init; }

    /// <summary>O imposto descontado dos recebimentos das sessões mais o retido pelos convênios que pagaram o mês.</summary>
    public decimal Impostos { get; init; }

    public decimal ReceitaLiquida => Produzido - Taxas - Impostos;
    public decimal MargemDeContribuicao => ReceitaLiquida - Repasse;
    public decimal Resultado => MargemDeContribuicao - Despesas;

    /// <summary>De cada real de receita, quanto sobrou no resultado. Nula sem receita: não é 0%.</summary>
    public decimal? MargemDoResultado => Produzido > 0m ? Resultado / Produzido : null;

    /// <summary>Quantas sessões realizadas o mês teve (com ou sem preço): a base do ponto de equilíbrio pela realidade.</summary>
    public int SessoesRealizadas { get; init; }

    /// <summary>As despesas do mês por categoria, pela competência (as mesmas categorias do Teto de gasto).</summary>
    public IReadOnlyList<DespesaPorCategoria> Categorias { get; init; } = [];

    /// <summary>A mesma receita, taxas, impostos e repasse abertos por quem paga: a soma das linhas é a DRE.</summary>
    public IReadOnlyList<LinhaDoPagador> Pagadores { get; init; } = [];

    /// <summary>O nome da categoria do repasse no plano de contas, quando existe: é nela que o teto do repasse mora.</summary>
    public string? CategoriaDoRepasse { get; init; }

    /// <summary>
    /// Nada em nenhuma linha da conta: o mês ainda não tem o que contar. O mês que só tem repasse, taxa ou imposto (a
    /// sessão de um mês fechado recebida depois) NÃO é vazio: o resultado dele não é zero, e a média conta com ele (D235).
    /// </summary>
    public bool Vazio => Produzido == 0m && Despesas == 0m && AtendimentosSemPreco == 0
                         && Repasse == 0m && Taxas == 0m && Impostos == 0m;
}

/// <summary>
/// Quanto um pagador (cada convênio, ou o particular) deixou no mês: a parte dele em cada linha da DRE, antes das
/// despesas. <see cref="Atendimentos"/> zero é a linha de ajuste do repasse (o que a apuração pagou a mais ou a
/// menos do que as sessões do mês dão).
/// </summary>
public sealed record LinhaDoPagador(
    string Nome,
    int Atendimentos,
    int ComPreco,
    decimal Receita,
    decimal Taxas,
    decimal Impostos,
    decimal Repasse)
{
    public decimal Margem => Receita - Taxas - Impostos - Repasse;
    public decimal? ReceitaPorSessao => ComPreco > 0 ? Math.Round(Receita / ComPreco, 2) : null;
    public decimal? MargemPorSessao => ComPreco > 0 ? Math.Round(Margem / ComPreco, 2) : null;
    public decimal? FracaoDaReceita => Receita > 0m ? Margem / Receita : null;
    public int SemPreco => Atendimentos - ComPreco;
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
/// O ponto de equilíbrio do mês (referência Salte): quantas sessões a clínica precisa para o que produz, menos taxas,
/// impostos e repasse, cobrir as despesas. É a margem de contribuição média por sessão COM PREÇO.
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
