using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Formatacao;

/// <summary>
/// O que a tela "Pagamentos" da Recepção AFIRMA (out/2026, migrado do
/// <c>PagamentosViewModel</c> WPF). Dinheiro em pt-BR FIXO — o WPF usava a cultura da
/// máquina (<c>:C2</c>), e a prévia em Linux escreveria "¤".
/// </summary>
public static class PagamentosNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// Quem pode RECEBER a cobrança no balcão — o bit do pacote (balcão), o do lançamento
    /// (passo do caixa do Finalizar) ou o do Financeiro. Era o <c>QuemRecebe</c> da
    /// <c>CobrancaDoPacienteViewModel</c> WPF, que saiu em out/2026; esta é a definição das
    /// telas Blazor.
    /// </summary>
    public const Permissao QuemRecebe = Permissao.EditarFinanceiro | Permissao.LancarAtendimento | Permissao.VenderPacote;

    public static bool EmAberto(LancamentoFinanceiro l) => l.Status == StatusLancamento.Previsto;

    public static bool Recebido(LancamentoFinanceiro l) => l.Status == StatusLancamento.Realizado;

    /// <summary>
    /// O vencimento que vale, ou nulo. Homologação 21/12/2026 (2ª rodada): a parcela 2/2 de um pacote aparecia
    /// "vencida em 01/01/0001" — o saldo de uma baixa parcial gravado com o campo de data apagado, antes da recusa
    /// do D134 (19/12/2026). A linha já gravada diz "sem vencimento" e não conta como vencida.
    /// </summary>
    public static DateOnly? VencimentoValido(LancamentoFinanceiro l)
        => l.DataVencimento is { } v && v.Year >= Domain.Regras.DatasDigitadas.AnoMinimo ? v : null;

    /// <summary>"21/12/2026" ou "sem vencimento".</summary>
    public static string Vencimento(LancamentoFinanceiro l)
        => VencimentoValido(l) is { } v ? v.ToString("dd/MM/yyyy", PtBr) : "sem vencimento";

    public static bool Vencido(LancamentoFinanceiro l, DateOnly hoje)
        => EmAberto(l) && VencimentoValido(l) is { } v && v < hoje;

    public static string Situacao(LancamentoFinanceiro l, DateOnly hoje) => l.Status switch
    {
        StatusLancamento.Realizado =>
            // Sem forma gravada, nada de "·" solto no fim (QA do Design, dez/2026).
            RotulosEnum.De(l.FormaPagamento) is { Length: > 0 } forma
                ? $"Recebido em {l.DataPagamento?.ToString("dd/MM/yyyy", PtBr) ?? "—"} · {forma}"
                : $"Recebido em {l.DataPagamento?.ToString("dd/MM/yyyy", PtBr) ?? "—"}",
        StatusLancamento.Cancelado => "Cancelado",
        _ => Vencido(l, hoje) ? "Vencido" : "A receber"
    };

    /// <summary>
    /// D140: a linha sob o selo — só quando diz algo a MAIS que ele ("Recebido em 19/12/2026 · PIX").
    /// "A receber" e "Vencido" já estão no selo; repetidos, o leitor de tela lia a situação duas vezes.
    /// </summary>
    public static string? DetalheDaSituacao(LancamentoFinanceiro l, DateOnly hoje)
        => Recebido(l) ? Situacao(l, hoje) : null;

    public static decimal AReceber(IEnumerable<LancamentoFinanceiro> itens) => itens.Where(EmAberto).Sum(l => l.Valor);

    public static int EmAbertoContagem(IEnumerable<LancamentoFinanceiro> itens) => itens.Count(EmAberto);

    /// <summary>"Nenhuma cobrança em aberto", "1 cobrança em aberto", "2 cobranças em aberto" (D3).</summary>
    public static string CobrancasEmAberto(IEnumerable<LancamentoFinanceiro> itens) => EmAbertoContagem(itens) switch
    {
        0 => "Nenhuma cobrança em aberto",
        1 => "1 cobrança em aberto",
        var n => $"{n} cobranças em aberto"
    };

    /// <summary>"R$ 180,00 a receber · 2 cobranças em aberto"; sem nada em aberto, "Nenhuma cobrança em aberto" (D3).</summary>
    public static string Resumo(IReadOnlyList<LancamentoFinanceiro> itens) => EmAbertoContagem(itens) == 0
        ? CobrancasEmAberto(itens)
        : $"{AReceber(itens).ToString("C", PtBr)} a receber · {CobrancasEmAberto(itens).ToLower(PtBr)}";
}
