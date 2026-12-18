using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>A situação do repasse de um profissional no mês, pelo ATENDIMENTO.</summary>
public enum SituacaoDoRepasseDoMes { SemRegra, SemValor, AApurar, Apurado }

/// <summary>
/// Um item do repasse do mês: um código de convênio (atendimento × tipo, ao preço da tabela) ou uma
/// sessão particular (pelo que entrou). <see cref="Regra"/> nula = nenhuma regra alcança o item.
/// </summary>
public sealed record ItemDoRepasseDoMes(
    int AtendimentoId, DateOnly Data, string Paciente, string Convenio, string Tipo,
    decimal Base, decimal Valor, string? Regra,
    string ConvenioCodigo = "", TipoCodigo? TipoCodigo = null);

/// <summary>
/// Um profissional no repasse do mês (Gerente v2, 18/12/2026: "repasse por atendimento"). A regra é
/// escolhida ITEM A ITEM — convênio, tipo e modalidade, vigente no dia do atendimento, a mesma escolha
/// do fechamento (<c>FechamentoRepasseService.EscolherRegra</c>) —, porque as regras da clínica são por
/// convênio. A apuração, quando já feita, é a que vale: o valor gravado não muda.
/// </summary>
public sealed record LinhaDoRepasseDoMes(
    int ProfissionalId, string Profissional, IReadOnlyList<ItemDoRepasseDoMes> Itens, RepasseApurado? Apuracao)
{
    public int Sessoes => Itens.Select(i => i.AtendimentoId).Distinct().Count();
    public decimal Base => Itens.Sum(i => i.Base);
    public decimal Calculado => Itens.Sum(i => i.Valor);
    public int ItensSemRegra => Itens.Count(i => i.Regra is null);

    public string RegraDescricao
    {
        get
        {
            if (Apuracao?.RegraDescricao is { Length: > 0 } gravada) return gravada;
            var regras = Itens.Where(i => i.Regra is not null).Select(i => i.Regra!).Distinct().ToList();
            return regras.Count switch { 0 => "—", 1 => regras[0], _ => $"{regras.Count} regras" };
        }
    }

    public SituacaoDoRepasseDoMes Situacao =>
        Apuracao is not null ? SituacaoDoRepasseDoMes.Apurado
        : Itens.Count > 0 && ItensSemRegra == Itens.Count ? SituacaoDoRepasseDoMes.SemRegra
        : Calculado <= 0m ? SituacaoDoRepasseDoMes.SemValor
        : SituacaoDoRepasseDoMes.AApurar;

    /// <summary>O que a clínica deve a este profissional pelo mês: o apurado, ou o calculado enquanto não apurou.</summary>
    public decimal Valor => Apuracao?.Valor ?? Calculado;

    public bool PodeApurar => Situacao == SituacaoDoRepasseDoMes.AApurar;
}

public sealed record ResumoDoRepasseDoMes(decimal Total, decimal Apurado, decimal AApurar, int Sessoes, int SemRegra);

public static class ContaDoRepasseDoMes
{
    /// <summary>
    /// O valor do item pela regra. Fixo: uma vez por SESSÃO quando os itens dela caem na MESMA regra
    /// (acupuntura + eletro numa regra geral pagam uma vez); regras diferentes pagam cada uma.
    /// Percentual: sobre a base do item.
    /// </summary>
    public static decimal Valor(RegraRepasse regra, decimal baseDoItem, bool fixoJaPagoNaSessao)
        => regra.Base == BaseRepasse.ValorPorAtendimento
            ? fixoJaPagoNaSessao ? 0m : Math.Round(regra.ValorPorAtendimento ?? 0m, 2, MidpointRounding.AwayFromZero)
            : Math.Round(baseDoItem * (regra.Percentual ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero);

    public static ResumoDoRepasseDoMes Resumir(IReadOnlyList<LinhaDoRepasseDoMes> linhas) => new(
        linhas.Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.Apurado).Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.AApurar).Sum(l => l.Valor),
        linhas.Sum(l => l.Sessoes),
        linhas.Count(l => l.ItensSemRegra > 0 && l.Situacao != SituacaoDoRepasseDoMes.Apurado));

    public static string Rotulo(SituacaoDoRepasseDoMes s) => s switch
    {
        SituacaoDoRepasseDoMes.Apurado => "Apurado",
        SituacaoDoRepasseDoMes.SemRegra => "Sem regra",
        SituacaoDoRepasseDoMes.SemValor => "Sem valor",
        _ => "A apurar"
    };

    public static string Tom(SituacaoDoRepasseDoMes s) => s switch
    {
        SituacaoDoRepasseDoMes.Apurado => "sucesso",
        SituacaoDoRepasseDoMes.SemRegra => "perigo",
        SituacaoDoRepasseDoMes.SemValor => "neutro",
        _ => "aviso"
    };
}
