using System.Globalization;
using Clinica.Application.Servicos;

namespace Clinica.Application.Modelos;

/// <summary>O papel da linha na tabela: a tela só escolhe a letra.</summary>
public enum NivelDaLinha { Normal, Detalhe, Subtotal, Total }

/// <summary>
/// Uma linha da DRE com as colunas de comparação. <see cref="Anterior"/> e <see cref="Media"/> são nulas quando os
/// meses de trás não puderam ser lidos ou não têm nada — nunca zero. <see cref="Teto"/> só na linha com teto no mês.
/// </summary>
public sealed record LinhaDaDre(
    string Rotulo,
    NivelDaLinha Nivel,
    decimal Valor,
    decimal? DaReceita,
    decimal? Anterior,
    decimal? Media,
    OrcamentoApurado? Teto = null,
    bool Deducao = false,
    bool Categoria = false);

/// <summary>A tabela do Resultado do mês, pura: que linhas, em que ordem, e o que cada coluna compara.</summary>
public static class DreDoMesNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Quantos meses de trás entram na média.</summary>
    public const int MesesDaMedia = 3;

    /// <summary>
    /// As linhas da DRE. <paramref name="anteriores"/> são os meses de trás, do mais novo para o mais velho; o
    /// primeiro é o mês anterior. Mês sem nada (a clínica ainda não usava o sistema) não entra na média: puxaria o
    /// número para baixo com um zero que não aconteceu.
    /// </summary>
    public static IReadOnlyList<LinhaDaDre> Linhas(
        DreGerencial mes, IReadOnlyList<DreGerencial> anteriores, IReadOnlyList<OrcamentoApurado>? tetos = null)
    {
        var anterior = anteriores.FirstOrDefault(a => MesmoMes(a, mes, -1));
        if (anterior is { Vazio: true }) anterior = null;
        var base_ = anteriores.Where(a => !a.Vazio).Take(MesesDaMedia).ToList();

        LinhaDaDre L(string rotulo, NivelDaLinha nivel, Func<DreGerencial, decimal> valor, bool deducao = false,
            OrcamentoApurado? teto = null, bool categoria = false)
            => new(rotulo, nivel, valor(mes),
                mes.Produzido > 0m ? valor(mes) / mes.Produzido : null,
                anterior is null ? null : valor(anterior),
                base_.Count == 0 ? null : Math.Round(base_.Average(valor), 2),
                teto, deducao, categoria);

        OrcamentoApurado? TetoDe(string? categoria) => categoria is null ? null
            : tetos?.FirstOrDefault(t => Igual(t.Categoria, categoria));

        var linhas = new List<LinhaDaDre>
        {
            L("Receita dos atendimentos", NivelDaLinha.Subtotal, d => d.Produzido),
            L("Particular", NivelDaLinha.Detalhe, d => d.ReceitaParticular),
            L("Convênio", NivelDaLinha.Detalhe, d => d.ReceitaConvenio),
            L("Taxas de cartão", NivelDaLinha.Normal, d => d.Taxas, deducao: true),
            L("Impostos", NivelDaLinha.Normal, d => d.Impostos, deducao: true),
            L("Repasse dos profissionais", NivelDaLinha.Normal, d => d.Repasse, deducao: true, teto: TetoDe(mes.CategoriaDoRepasse)),
            L("Margem de contribuição", NivelDaLinha.Subtotal, d => d.MargemDeContribuicao),
            L("Despesas do mês", NivelDaLinha.Normal, d => d.Despesas, deducao: true)
        };

        // A categoria com teto e sem gasto, e a que só teve gasto nos meses de trás, também têm linha: a primeira
        // some do combinado se faltar, a segunda explica a diferença para o mês anterior.
        var nomes = mes.Categorias.Select(c => c.Categoria)
            .Concat((tetos ?? []).Select(t => t.Categoria).Where(c => !Igual(c, mes.CategoriaDoRepasse)))
            .Concat((anterior?.Categorias ?? []).Select(c => c.Categoria))
            .Distinct(StringComparer.Create(PtBr, true));
        foreach (var nome in nomes)
            linhas.Add(L(nome, NivelDaLinha.Detalhe,
                d => d.Categorias.Where(c => Igual(c.Categoria, nome)).Sum(c => c.Valor), teto: TetoDe(nome), categoria: true));

        linhas.Add(L("Resultado", NivelDaLinha.Total, d => d.Resultado));
        return linhas;
    }

    private static bool Igual(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private static bool MesmoMes(DreGerencial d, DreGerencial mes, int meses)
    {
        var alvo = new DateOnly(mes.Ano, mes.Mes, 1).AddMonths(meses);
        return d.Ano == alvo.Year && d.Mes == alvo.Month;
    }

    /// <summary>"38%", ou "—" sem receita: percentual sobre zero não existe.</summary>
    public static string Percentual(decimal? fracao) => fracao is { } f ? f.ToString("P0", PtBr) : "—";

    /// <summary>
    /// O aviso do mês de hoje: a receita vai até hoje e as despesas são as do mês todo, e as colunas ao lado são de meses
    /// fechados. Sem ele, todo começo de mês pareceria prejuízo.
    /// </summary>
    public const string MesEmAndamento =
        "Mês em andamento: a receita vai até hoje, e as despesas já são as lançadas para o mês todo. O mês anterior e a "
        + "média são de meses inteiros.";

    /// <summary>A frase de cima: o mês em uma linha. O mês de hoje ainda não fechou, e a frase não diz que fechou.</summary>
    public static string Resumo(DreGerencial d, bool emAndamento = false)
    {
        if (d.Vazio) return "Nada produzido e nenhuma despesa lançada neste mês.";
        // Só o repasse (ou taxa e imposto): "o mês fecha no vermelho" esconderia que ninguém atendeu, e "nada" desmentiria o resultado.
        if (d.Produzido == 0m && d.Despesas == 0m && d.AtendimentosSemPreco == 0)
            return $"Nada produzido e nenhuma despesa lançada neste mês. O resultado de {Dinheiro(d.Resultado)} vem só "
                 + (d.Taxas == 0m && d.Impostos == 0m ? "do repasse." : "do repasse, das taxas e dos impostos.");
        if (emAndamento)
            return d.Resultado < 0m
                ? $"Até hoje, faltam {Dinheiro(-d.Resultado)} para cobrir as despesas do mês."
                : $"Até hoje, o mês cobre as despesas e sobram {Dinheiro(d.Resultado)}.";
        if (d.Resultado < 0m) return $"O mês fecha {Dinheiro(-d.Resultado)} no vermelho.";
        return $"O mês fecha com {Dinheiro(d.Resultado)}" + (d.MargemDoResultado is { } m ? $", {Percentual(m)} da receita." : ".");
    }

    /// <summary>
    /// O caixa explicado ao lado do resultado: por que os dois números não são o mesmo. É conferência, e a tela diz isso.
    /// </summary>
    public static string ResultadoContraCaixa(DreGerencial d, ResultadoMensal caixa)
    {
        var diferenca = d.Resultado - caixa.Resultado;
        if (diferenca == 0m) return "O dinheiro que se moveu no mês dá o mesmo valor do resultado.";
        return $"O resultado é {Dinheiro(Math.Abs(diferenca))} {(diferenca > 0m ? "maior" : "menor")} que o caixa: ele conta o que "
             + "pertence ao mês, e o caixa conta o dia em que o dinheiro se moveu (o convênio de hoje entra em outro mês, "
             + "a conta de hoje pode ser do mês passado).";
    }

    /// <summary>O que ficou fora da conta, por extenso: sempre a regra do insumo, e os atendimentos sem preço quando há.</summary>
    public static string ForaDaConta(DreGerencial d)
        => (DreGerencialNaTela.SemPreco(d) is { } s ? s + " " : string.Empty)
           + "O material usado nas sessões não é descontado aqui: a compra dele já está nas despesas do mês em que foi feita.";

    /// <summary>Por que a margem por sessão daqui é maior que a de Indicadores e metas.</summary>
    public const string MargemSemInsumo =
        "Esta margem por sessão não desconta o insumo. A de Indicadores e metas desconta, por isso é menor.";

    /// <summary>As linhas do CSV para o contador: a mesma tabela da tela.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Csv(IReadOnlyList<LinhaDaDre> linhas)
        => linhas.Select(l => (IReadOnlyList<string>)
        [
            (l.Nivel == NivelDaLinha.Detalhe ? "  " : string.Empty) + (l.Deducao ? "(-) " : string.Empty) + l.Rotulo,
            Dinheiro(l.Valor), Percentual(l.DaReceita),
            l.Anterior is { } a ? Dinheiro(a) : "—", l.Media is { } m ? Dinheiro(m) : "—",
            l.Teto is { } t ? Dinheiro(t.Teto) : string.Empty
        ]).ToList();

    public static IReadOnlyList<string> CabecalhoDoCsv { get; } =
        ["Linha", "Mês", "% da receita", "Mês anterior", "Média de 3 meses", "Teto"];

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}
