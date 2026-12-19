using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que a tela do Caixa afirma sobre cada lançamento (homologação 11/12/2026, D13 e D24): a
/// data que aparece na linha e as colunas do CSV. A tela só desenha; a regra mora aqui, com teste.
/// </summary>
public static class CaixaNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string Subtitulo =
        "O que entrou e saiu no mês: o realizado pela data do pagamento, o previsto pelo vencimento. "
        + "O resultado do mês não é o saldo da conta bancária — confira os créditos no extrato.";

    /// <summary>
    /// O recorte do Caixa: o mês escolhido no seletor ou só HOJE (Gerente v2, a aba "Caixa do
    /// dia"). O dia usa a MESMA data do caixa (<see cref="DataDoCaixa"/>) pelo mesmo filtro do
    /// repositório — hoje é um período de um dia, não uma regra nova.
    /// </summary>
    public static PeriodoDoCaixa Periodo(DateOnly mes, bool soHoje, DateOnly hoje)
    {
        if (soHoje) return new PeriodoDoCaixa(hoje, hoje, true);
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        return new PeriodoDoCaixa(inicio, inicio.AddMonths(1).AddDays(-1), false);
    }

    /// <summary>
    /// A data que põe o lançamento no mês do Caixa — a MESMA do filtro do repositório e do
    /// Fluxo (<see cref="LancamentoDatado.DataDoFluxo"/>): realizado pelo pagamento, previsto
    /// pelo vencimento, cancelado pela competência. A linha mostrava a competência: o repasse
    /// pago em 11/12 aparecia "Realizado 31/12" (D24) e a conta vencida em 1999 aparecia em
    /// dezembro de 2026 (D13).
    /// </summary>
    public static DateOnly DataDoCaixa(LancamentoFinanceiro l) => l.Status switch
    {
        StatusLancamento.Realizado => l.DataPagamento ?? l.Data,
        StatusLancamento.Previsto => l.DataVencimento ?? l.Data,
        _ => l.Data
    };

    /// <summary>A origem do lançamento no CSV: de onde ele nasceu.</summary>
    public static string Origem(LancamentoFinanceiro l, bool ehRepasse)
        => l.CodigoFaturamentoId is not null ? "guia do faturamento"
            : ehRepasse ? "repasse"
            : l.PacotePacienteId is not null ? "pacote"
            : "lançamento manual";

    public static readonly IReadOnlyList<string> CabecalhoCsv =
        ["Data", "Descrição", "Categoria", "Tipo", "Valor", "Situação", "Origem"];

    /// <summary>
    /// Uma linha do CSV: data COM ano, valor como NÚMERO pt-BR com sinal ("-160,00" — a
    /// planilha soma; "-R$ 160,00" era texto) e a origem "repasse" para a saída do fechamento.
    /// </summary>
    public static IReadOnlyList<string> LinhaCsv(LancamentoFinanceiro l, bool ehRepasse) =>
    [
        DataDoCaixa(l).ToString("dd/MM/yyyy", PtBr),
        l.Descricao,
        l.Categoria?.Nome ?? "—",
        l.Tipo == TipoLancamento.Entrada ? "Entrada" : "Saída",
        (l.Tipo == TipoLancamento.Entrada ? l.Valor : -l.Valor).ToString("0.00", PtBr),
        Situacao(l.Status),
        Origem(l, ehRepasse)
    ];

    public static string Situacao(StatusLancamento s) => s switch
    {
        StatusLancamento.Previsto => "Previsto",
        StatusLancamento.Realizado => "Realizado",
        StatusLancamento.Cancelado => "Cancelado",
        _ => s.ToString()
    };

    /// <summary>As datas de um lançamento com data inválida, ditas para quem vai cancelá-lo.</summary>
    public static string DatasDoLancamento(LancamentoFinanceiro l)
    {
        var partes = new List<string> { $"competência {l.Data.ToString("dd/MM/yyyy", PtBr)}" };
        if (l.DataVencimento is { } v) partes.Add($"vencimento {v.ToString("dd/MM/yyyy", PtBr)}");
        if (l.DataPagamento is { } p) partes.Add($"pagamento {p.ToString("dd/MM/yyyy", PtBr)}");
        return string.Join(" · ", partes);
    }
}

/// <summary>O período que o Caixa soma e lista, e as palavras que mudam com ele.</summary>
public sealed record PeriodoDoCaixa(DateOnly Inicio, DateOnly Fim, bool SoHoje)
{
    public string Titulo => SoHoje ? "Caixa de hoje" : "Caixa do mês";

    public string Subtitulo => SoHoje
        ? "O que entrou e saiu hoje: o realizado pela data do pagamento, o previsto pelo vencimento."
        : CaixaNaTela.Subtitulo;

    /// <summary>"do mês" ou "de hoje" — o fim do rótulo dos cartões ("Resultado do mês").</summary>
    public string DoPeriodo => SoHoje ? "de hoje" : "do mês";

    /// <summary>"no mês" ou "hoje" — o fim da nota dos cartões ("Despesas realizadas no mês").</summary>
    public string NoPeriodo => SoHoje ? "hoje" : "no mês";

    public string NomeDoCsv => SoHoje
        ? $"caixa-{Inicio.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.csv"
        : $"caixa-{Inicio.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.csv";
}
