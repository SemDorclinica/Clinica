using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>Os totais de um lado só das contas (a pagar OU a receber), com a contagem de cada um.</summary>
public sealed record ResumoDoLado(
    decimal Vencido, int QuantasVencidas,
    decimal NaSemana, int QuantasNaSemana,
    decimal AVencer, int QuantasAVencer);

/// <summary>
/// O que a tela de Contas a pagar e a receber AFIRMA (out/2026, migração para Blazor).
///
/// Morava no <c>ContasViewModel</c> do WPF (<c>LinhaConta.De</c>, <c>LinhaRecorrente.De</c>,
/// a frase do resumo e a da geração das fixas) — e decisão dentro de ViewModel WPF é
/// decisão que o <c>dotnet test</c> não alcança. Subiu inteira para cá, pura, para a tela
/// Blazor só formatar e desenhar.
///
/// Datas em pt-BR FIXO: a prévia roda em Linux com a cultura invariante.
/// </summary>
public static class ContasDaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Os horizontes oferecidos na lista, em dias. 30 é o padrão: o mês que a clínica enxerga.</summary>
    public static readonly IReadOnlyList<int> Horizontes = [7, 15, 30, 60, 90];

    public const int HorizontePadrao = 30;

    /// <summary>
    /// O aviso depois da baixa (D11): a quitação diz que a conta foi quitada; a baixa parcial diz quanto ficou em
    /// aberto. "Eventual saldo restante" não diz nada a quem acabou de quitar.
    /// </summary>
    public static string MensagemDaBaixa(TipoLancamento tipo, decimal saldoRestante) => saldoRestante <= 0m
        ? tipo == TipoLancamento.Saida ? "Conta paga por inteiro: quitada." : "Conta recebida por inteiro: quitada."
        : $"Baixa parcial registrada. Ficam em aberto {saldoRestante.ToString("C", PtBr)}.";

    /// <summary>O rótulo da data na baixa (D12): "Data do recebimento" na conta a receber, "Data do pagamento" na a pagar.</summary>
    public static string RotuloDaDataDaBaixa(TipoLancamento tipo)
        => tipo == TipoLancamento.Entrada ? "Data do recebimento" : "Data do pagamento";

    /// <summary>O rótulo do valor na baixa (D12): "Valor recebido" na conta a receber, "Valor efetivamente pago" na a pagar.</summary>
    public static string RotuloDoValorDaBaixa(TipoLancamento tipo)
        => tipo == TipoLancamento.Entrada ? "Valor recebido" : "Valor efetivamente pago";

    /// <summary>
    /// O prazo em palavras, porque é assim que se pensa nele no balcão: ninguém calcula
    /// "10/08 menos hoje", pensa "venceu faz cinco dias".
    /// </summary>
    public static string Prazo(int? dias) => dias switch
    {
        null => "sem vencimento",
        0 => "vence HOJE",
        1 => "vence amanhã",
        // Homologação da 108: o vencimento gravado errado (01/01/0001) dizia "venceu faz 739969 dia(s)".
        < -36500 => "data de vencimento inválida",
        -1 => "venceu ontem",
        < 0 and var d => $"venceu faz {-d} dias",
        var d => $"em {d} dias"
    };

    /// <summary>A descrição com a parcela do parcelamento ("Reforma — 2/6").</summary>
    public static string Descricao(LancamentoFinanceiro l) =>
        l.NumeroParcelaConta is { } numero ? $"{l.Descricao} — {numero}/{l.TotalParcelasConta}" : l.Descricao;

    /// <summary>
    /// De quem é, que documento e que categoria — o que vier preenchido, nessa ordem. O
    /// fornecedor digitado vence o paciente (a conta a pagar não tem paciente; a a receber
    /// de paciente quase nunca tem contraparte digitada).
    /// </summary>
    public static string Contexto(LancamentoFinanceiro l) =>
        string.Join(" · ", new[] { l.Contraparte ?? l.Paciente?.Nome, l.DocumentoReferencia, l.Categoria?.Nome, Competencia(l) }
            .Where(x => !string.IsNullOrWhiteSpace(x)));

    /// <summary>
    /// A competência, quando é de outro mês que o vencimento (A41, homologação 11/12/2026): é
    /// ela que decide em que mês do Caixa a conta aparece, e sem mostrá-la a conta "sumia".
    /// </summary>
    public static string? Competencia(LancamentoFinanceiro l) =>
        l.DataVencimento is { } v && (l.Data.Year != v.Year || l.Data.Month != v.Month)
            ? $"competência {l.Data.ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}"
            : null;

    /// <summary>Veio de conta fixa — a lista diz de onde ela veio.</summary>
    public static bool DeContaFixa(LancamentoFinanceiro l) => l.OrigemRecorrencia is not null;

    /// <summary>
    /// O recorte da lista por tipo. O RESUMO dos cartões não passa por aqui: ele é o retrato
    /// do horizonte e mudaria de significado se encolhesse junto com a lista.
    /// </summary>
    public static IReadOnlyList<LancamentoFinanceiro> Filtrar(
        IReadOnlyList<LancamentoFinanceiro> abertas, TipoLancamento? tipo) =>
        tipo is null ? abertas : abertas.Where(l => l.Tipo == tipo).ToList();

    /// <summary>
    /// A frase acima da lista. Conta as vencidas DA LISTA, não do horizonte inteiro: com o
    /// filtro "Só a pagar", "3 conta(s) em aberto · 5 JÁ VENCIDA(S)" (o WPF contava as
    /// vencidas a receber junto) é uma frase que se contradiz.
    /// </summary>
    public static string Resumo(IReadOnlyList<LancamentoFinanceiro> lista, TipoLancamento? tipo, int horizonteDias, DateOnly hoje)
    {
        var oQue = tipo switch
        {
            TipoLancamento.Saida => "a pagar",
            TipoLancamento.Entrada => "a receber",
            _ => "em aberto"
        };
        if (lista.Count == 0) return $"Nada {oQue} vencendo nos próximos {horizonteDias} dias.";
        var vencidas = lista.Count(l => l.EstaVencido(hoje));
        return vencidas > 0
            ? $"{Contas(lista.Count)} {oQue} · {vencidas} JÁ {(vencidas == 1 ? "VENCIDA" : "VENCIDAS")}."
            : $"{Contas(lista.Count)} {oQue}, nenhuma vencida.";
        static string Contas(int n) => n == 1 ? "1 conta" : $"{n} contas";
    }

    /// <summary>Quantos dias a "semana" do cartão alcança: de hoje até hoje + 7, inclusive.</summary>
    public const int DiasDaSemana = 7;

    /// <summary>
    /// Os três números de UM lado (Gerente v2: "A receber" e "A pagar" são abas separadas, e
    /// cada uma mostra só o seu). Vencido é o que passou do prazo; "na semana" é o que vence
    /// de hoje até <see cref="DiasDaSemana"/> dias, a pergunta de segunda-feira; "a vencer" é
    /// todo o não vencido do horizonte, a semana incluída. Sem vencimento não entra em janela.
    /// </summary>
    public static ResumoDoLado Lado(IReadOnlyList<LancamentoFinanceiro> abertas, TipoLancamento tipo, DateOnly hoje)
    {
        var doLado = abertas.Where(l => l.Tipo == tipo && l.DataVencimento is not null).ToList();
        var vencidas = doLado.Where(l => l.EstaVencido(hoje)).ToList();
        var aVencer = doLado.Where(l => !l.EstaVencido(hoje)).ToList();
        var semana = aVencer.Where(l => l.DiasAteVencer(hoje) is >= 0 and <= DiasDaSemana).ToList();
        return new ResumoDoLado(
            vencidas.Sum(l => l.Valor), vencidas.Count,
            semana.Sum(l => l.Valor), semana.Count,
            aVencer.Sum(l => l.Valor), aVencer.Count);
    }

    /// <summary>"3 conta(s)" ou "nenhuma conta" — a nota do cartão.</summary>
    public static string Quantas(int n) => n == 0 ? "nenhuma conta" : n == 1 ? "1 conta" : $"{n} contas";

    /// <summary>"de 05/01/2026 até 05/12/2026" ou "desde 05/01/2026, sem prazo".</summary>
    public static string Vigencia(LancamentoRecorrente r) =>
        r.UltimoVencimento is { } fim
            ? $"de {r.PrimeiroVencimento.ToString("dd/MM/yyyy", PtBr)} até {fim.ToString("dd/MM/yyyy", PtBr)}"
            : $"desde {r.PrimeiroVencimento.ToString("dd/MM/yyyy", PtBr)}, sem prazo";

    /// <summary>
    /// O desfecho do "Gerar fixas". Aviso não é sucesso: com falha, a frase é ERRO e fica na
    /// tela; sem falha, ela distingue "não fez nada" de "não rodou" — a contagem do que já
    /// existia é o que separa as duas.
    /// </summary>
    public static (bool EhErro, string Texto) DesfechoDaGeracao(ResultadoGeracaoContas r, DateOnly ate)
    {
        if (r.Avisos.Count > 0)
            return (true, $"{r.Geradas} conta(s) gerada(s), mas houve falha em: " + string.Join(" · ", r.Avisos));
        if (r.FezAlgo)
            return (false, $"{r.Geradas} conta(s) prevista(s) criada(s) até {ate.ToString("dd/MM/yyyy", PtBr)}.");
        return (false, r.JaExistiam > 0
            ? $"Nada a criar — as {r.JaExistiam} ocorrência(s) do período já existem."
            : "Nenhuma conta fixa ativa com vencimento no período.");
    }
}
