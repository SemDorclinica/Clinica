using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>A situação do repasse de um profissional no mês, pelo ATENDIMENTO.</summary>
public enum SituacaoDoRepasseDoMes { SemRegra, SemValor, AApurar, Apurado }

/// <summary>
/// Um profissional no repasse do mês (Gerente v2, 18/12/2026: "repasse por atendimento"). O cálculo é o
/// de <see cref="RepasseService.CalcularAsync"/> — sessões do mês, convênio ao preço da tabela, a eletro
/// contada pelo atendimento — e a apuração, quando já feita, é a que vale (o valor gravado não muda).
/// </summary>
public sealed record LinhaDoRepasseDoMes(RepasseCalculado Calculo, RepasseApurado? Apuracao)
{
    public SituacaoDoRepasseDoMes Situacao =>
        Apuracao is not null ? SituacaoDoRepasseDoMes.Apurado
        : !Calculo.TemRegra ? SituacaoDoRepasseDoMes.SemRegra
        : Calculo.Valor <= 0m ? SituacaoDoRepasseDoMes.SemValor
        : SituacaoDoRepasseDoMes.AApurar;

    /// <summary>O que a clínica deve a este profissional pelo mês: o apurado, ou o calculado enquanto não apurou.</summary>
    public decimal Valor => Apuracao?.Valor ?? (Calculo.TemRegra ? Calculo.Valor : 0m);

    public bool PodeApurar => Situacao == SituacaoDoRepasseDoMes.AApurar && !Calculo.JaApurado;
}

public sealed record ResumoDoRepasseDoMes(decimal Total, decimal Apurado, decimal AApurar, int Atendimentos, int SemRegra);

public static class ContaDoRepasseDoMes
{
    public static ResumoDoRepasseDoMes Resumir(IReadOnlyList<LinhaDoRepasseDoMes> linhas) => new(
        linhas.Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.Apurado).Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.AApurar).Sum(l => l.Valor),
        linhas.Sum(l => l.Calculo.Atendimentos),
        linhas.Count(l => l.Situacao == SituacaoDoRepasseDoMes.SemRegra));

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
