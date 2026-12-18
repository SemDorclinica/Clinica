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

    /// <summary>O que ficou de fora do produzido, em uma frase; nulo quando nada ficou.</summary>
    public static string? SemPreco(DreGerencial d)
        => d.AtendimentosSemPreco == 0 ? null
            : d.AtendimentosSemPreco == 1
                ? "1 atendimento sem preço apurado ficou de fora do produzido."
                : $"{d.AtendimentosSemPreco} atendimentos sem preço apurado ficaram de fora do produzido.";
}
