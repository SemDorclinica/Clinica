using Clinica.Domain.Entities;
namespace Clinica.Application.Servicos;

public sealed partial class ContasService
{
    public async Task<IReadOnlyList<LancamentoFinanceiro>> HistoricoObrigacaoAsync(int lancamentoId, CancellationToken ct = default)
    {
        var conta = await _repo.ObterLancamentoAsync(lancamentoId, ct)
            ?? throw new InvalidOperationException("Conta não encontrada.");
        return conta.GrupoObrigacao is { } grupo ? await _repo.LancamentosDaObrigacaoAsync(grupo, ct) : [conta];
    }

    /// <summary>
    /// A coluna "Origem" do histórico da obrigação, linha a linha (homologação 21/12/2026: a conta do repasse apurado
    /// mostrava "—"). A conta lançada por uma apuração diz de qual repasse ela nasceu ("Repasse de novembro de 2026"); o
    /// saldo de uma baixa parcial diz de qual lançamento ele saiu; as outras, de onde vieram.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, string>> OrigensNoHistoricoAsync(
        IReadOnlyList<LancamentoFinanceiro> linhas, CancellationToken ct = default)
    {
        var ids = linhas.Select(l => l.Id).ToHashSet();
        var apuracoes = linhas.Any(l => l.Tipo == TipoLancamento.Saida)
            ? (await _repo.RepassesApuradosAsync(ct: ct))
                .Where(r => r.LancamentoFinanceiroId is { } id && ids.Contains(id))
                .GroupBy(r => r.LancamentoFinanceiroId!.Value)
                // A viva primeiro; sem viva, a mais recente (a conta cancelada junto com a apuração também nasceu dela).
                .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Cancelado).ThenByDescending(r => r.Id).First())
            : new Dictionary<int, RepasseApurado>();
        return linhas.ToDictionary(l => l.Id, l => OrigemNoHistorico(l, apuracoes.GetValueOrDefault(l.Id)));
    }

    /// <summary>A origem de uma linha do histórico; <paramref name="apuracao"/> é a apuração de repasse que lançou a conta.</summary>
    public static string OrigemNoHistorico(LancamentoFinanceiro l, RepasseApurado? apuracao)
        => apuracao is not null ? Modelos.ContaDoRepasseDoMes.OrigemDaConta(apuracao)
            : l.OrigemDesdobramentoId is { } o ? $"Saldo do #{o}"
            : l.CodigoFaturamentoId is not null ? "Guia do faturamento"
            : !string.IsNullOrWhiteSpace(l.OrigemRecorrencia) ? "Conta fixa"
            : l.PacotePacienteId is not null ? "Pacote"
            : "—";

    /// <summary>Como o reagendamento cita o lançamento no detalhe da trilha: " (lançamento #12)".</summary>
    internal static string MarcaDoLancamento(int lancamentoId) => $" (lançamento #{lancamentoId})";

    /// <summary>
    /// As mudanças de vencimento das linhas de uma obrigação (D52, 11/12/2026): antes o
    /// "Reagendar" só deixava rastro na trilha geral, e o histórico da conta não mostrava que
    /// o vencimento mudou. Lê a trilha pelo número de cada lançamento — reagendamentos
    /// gravados antes desta versão não citam o número e não aparecem aqui.
    /// </summary>
    public async Task<IReadOnlyList<AlteracaoDeVencimento>> AlteracoesDeVencimentoAsync(
        IEnumerable<int> lancamentoIds, CancellationToken ct = default)
    {
        var lista = new List<AlteracaoDeVencimento>();
        foreach (var id in lancamentoIds.Distinct())
        {
            var marca = MarcaDoLancamento(id).Trim();
            var eventos = await _repo.ConsultarAuditoriaAsync(
                new Modelos.FiltroAuditoria { Acao = "ContaReagendada", Termo = marca, Limite = 50 }, ct);
            foreach (var e in eventos)
            {
                var detalhe = e.Detalhe ?? "";
                var i = detalhe.IndexOf(marca + ":", StringComparison.Ordinal);
                if (i < 0) continue;
                lista.Add(new AlteracaoDeVencimento(e.DataHora, e.Operador, id, detalhe[(i + marca.Length + 1)..].Trim()));
            }
        }
        return lista.OrderBy(a => a.Quando).ToList();
    }

    /// <summary>A recusa da baixa acima do saldo (D13): diz que passou e quanto é o saldo.</summary>
    public static string MensagemAcimaDoSaldo(decimal saldo)
        => $"O valor passa do saldo em aberto desta conta, que é {saldo.ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}.";

    // Chamado dentro da transação do pagamento. O lançamento recebido permanece como
    // prova do valor pago; o saldo vira outra previsão, vinculada à mesma obrigação.
    internal async Task PrepararBaixaParcialAsync(LancamentoFinanceiro conta, decimal valorPago,
        DateOnly? vencimentoSaldo, string? operador, CancellationToken ct)
    {
        // D13: uma frase por regra, e a do saldo diz quanto ele é.
        if (conta.Status != StatusLancamento.Previsto)
            throw new InvalidOperationException("Esta conta já foi baixada; atualize a lista.");
        if (valorPago <= 0)
            throw new InvalidOperationException("Informe um valor maior que zero.");
        if (decimal.Round(valorPago, 2) != valorPago)
            throw new InvalidOperationException("Informe o valor em reais e centavos, com no máximo duas casas depois da vírgula.");
        if (valorPago > conta.Valor)
            throw new InvalidOperationException(MensagemAcimaDoSaldo(conta.Valor));
        if (valorPago == conta.Valor) return;
        // D134 (homologação da 108, 19/12/2026): o campo apagado chegava como 01/01/0001 e o
        // saldo era gravado vencido nessa data. Vale para a Recepção e para o Financeiro.
        // Vencimento no passado continua aceito: a parcela vencida paga em parte abre com o dela.
        Clinica.Domain.Regras.DatasDigitadas.Exigir(vencimentoSaldo, "o novo vencimento do saldo",
            DateOnly.FromDateTime(DateTime.Today), aceitaFuturo: true);
        var vencimento = vencimentoSaldo!.Value;
        var anterior = conta.Valor;
        conta.GrupoObrigacao ??= Guid.NewGuid();
        conta.ValorOriginalObrigacao ??= anterior;
        var restante = CopiarSaldo(conta, anterior - valorPago, vencimento, operador);
        // Retenções já previstas são divididas em centavos. A taxa de cartão da baixa
        // é recalculada pelo recebimento sobre o montante efetivamente pago.
        if (conta.ValorImposto is { } imposto)
        {
            conta.ValorImposto = decimal.Round(imposto * valorPago / anterior, 2, MidpointRounding.AwayFromZero);
            restante.ValorImposto = imposto - conta.ValorImposto;
        }
        if (conta.ValorTaxa is { } taxa)
        {
            conta.ValorTaxa = decimal.Round(taxa * valorPago / anterior, 2, MidpointRounding.AwayFromZero);
            restante.ValorTaxa = taxa - conta.ValorTaxa;
        }
        conta.Valor = valorPago;
        await _repo.AdicionarLancamentoAsync(restante, ct);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria {
            Acao = "ContaBaixadaParcialmente", Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            PacienteId = conta.PacienteId,
            Detalhe = $"Conta #{conta.Id}: saldo anterior {anterior:C2}; baixa {valorPago:C2}; restante {restante.Valor:C2}, vencimento {vencimento:dd/MM/yyyy}."
        }, ct);
    }

    internal async Task ReabrirBaixaDesdobradaAsync(LancamentoFinanceiro pago, string? operador, CancellationToken ct)
    {
        if (pago.Status != StatusLancamento.Realizado || pago.GrupoObrigacao is null) return;
        var reaberta = CopiarSaldo(pago, pago.Valor, pago.DataVencimento ?? pago.Data, operador);
        await _repo.AdicionarLancamentoAsync(reaberta, ct);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria {
            Acao = "BaixaEstornadaNaObrigacao", Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            PacienteId = pago.PacienteId,
            Detalhe = $"Pagamento #{pago.Id} estornado: {pago.Valor:C2} voltou a ficar em aberto na obrigação {pago.GrupoObrigacao}."
        }, ct);
    }

    private static LancamentoFinanceiro CopiarSaldo(LancamentoFinanceiro origem, decimal valor, DateOnly vencimento, string? operador)
        => new() {
            GrupoObrigacao = origem.GrupoObrigacao, ValorOriginalObrigacao = origem.ValorOriginalObrigacao,
            OrigemDesdobramentoId = origem.Id, Data = origem.Data, DataVencimento = vencimento,
            Tipo = origem.Tipo, Descricao = origem.Descricao, Valor = valor, Status = StatusLancamento.Previsto,
            CategoriaFinanceiraId = origem.CategoriaFinanceiraId, PacienteId = origem.PacienteId,
            AtendimentoId = origem.AtendimentoId, CodigoFaturamentoId = origem.CodigoFaturamentoId,
            PacotePacienteId = origem.PacotePacienteId, Convenio = origem.Convenio, ConvenioCodigo = origem.ConvenioCodigo,
            Contraparte = origem.Contraparte, DocumentoReferencia = origem.DocumentoReferencia,
            NumeroParcelaConta = origem.NumeroParcelaConta, TotalParcelasConta = origem.TotalParcelasConta,
            // Chaves de geração identificam somente a obrigação original. O saldo a
            // referencia por OrigemDesdobramentoId, sem criar outra parcela contratual.
            FormaPagamento = origem.FormaPagamento, AliquotaImposto = origem.AliquotaImposto,
            ValorImposto = origem.ValorImposto, DetalheImposto = origem.DetalheImposto,
            Observacoes = origem.Observacoes, CriadoPor = operador
        };
}

/// <summary>Uma mudança de vencimento no histórico da obrigação: quando, quem, em qual linha e "de → para".</summary>
public sealed record AlteracaoDeVencimento(DateTime Quando, string Operador, int LancamentoId, string Mudanca);
