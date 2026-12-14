using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// Recuperação por competência (Centro de comando do Gerente, dez/2026). SÓ LEITURA: monta as
/// guias de um mês e de uma operadora com o que o Faturamento e o Financeiro já sabem e entrega
/// para as contas puras (<see cref="CalculoDoFechamento"/>, <see cref="CalculoDaPrevisao"/>).
///
/// A competência é o mês do ATENDIMENTO (a produção), não o da baixa nem o do pagamento. Leituras
/// em sequência no mesmo repositório (o DbContext não aceita duas ao mesmo tempo). Nada aqui grava.
/// </summary>
public sealed class RecuperacaoCompetenciaService
{
    /// <summary>Quantos meses antes da competência entram no prazo histórico.</summary>
    public const int MesesDeHistorico = 12;

    private readonly IClinicaRepositorio _repo;
    private readonly PrecoConvenioService _precos;

    public RecuperacaoCompetenciaService(IClinicaRepositorio repo, PrecoConvenioService precos)
    {
        _repo = repo;
        _precos = precos;
    }

    public async Task<FechamentoDaCompetencia> FecharAsync(
        OperadoraRecuperacao operadora, DateOnly competencia, DateOnly hoje, CancellationToken ct = default)
    {
        var guias = await GuiasAsync(operadora, competencia, ct);
        var prazo = await PrazoAsync(operadora, competencia, ct);
        return CalculoDoFechamento.Calcular(operadora, competencia, hoje, guias, prazo);
    }

    /// <summary>As guias da operadora na competência, com lote, lançamentos e preço de tabela.</summary>
    public async Task<IReadOnlyList<GuiaDaCompetencia>> GuiasAsync(
        OperadoraRecuperacao operadora, DateOnly competencia, CancellationToken ct = default)
    {
        var inicio = new DateOnly(competencia.Year, competencia.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var codigos = DaOperadora(await _repo.CodigosNoPeriodoAsync(inicio, fim, ct), operadora);
        if (codigos.Count == 0) return [];

        var lotes = new Dictionary<int, LoteTiss>();
        foreach (var loteId in codigos.Where(c => c.LoteTissId is not null).Select(c => c.LoteTissId!.Value).Distinct())
            if (await _repo.ObterLoteTissAsync(loteId, ct) is { } lote) lotes[loteId] = lote;

        var lancamentos = (await _repo.LancamentosDeCodigosAsync(codigos.Select(c => c.Id).ToList(), ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var resultado = new List<GuiaDaCompetencia>(codigos.Count);
        foreach (var c in codigos)
        {
            var a = c.Atendimento!;
            var p = a.Paciente;
            var convenio = p?.ConvenioCodigo ?? p?.Convenio.ToString();
            var preco = await _precos.ResolverAsync(convenio, c.Tipo, a.Data, c.Especialidade, ct);
            var lote = c.LoteTissId is { } id ? lotes.GetValueOrDefault(id) : null;
            var meus = lancamentos.GetValueOrDefault(c.Id) ?? [];
            var realizados = meus.Where(l => l.Status == StatusLancamento.Realizado).ToList();
            var previstos = meus.Where(l => l.Status == StatusLancamento.Previsto).ToList();

            resultado.Add(new GuiaDaCompetencia(
                c.Id, a.Id, a.Data, p?.Nome ?? "Paciente", p?.Carteirinha, c.Tipo,
                string.IsNullOrWhiteSpace(c.NumeroGuiaReal) ? null : c.NumeroGuiaReal.Trim(),
                Baixada: c.Status == StatusCodigo.Baixado, c.DataBaixa,
                lote?.Numero, lote?.Status, lote?.DataEnvio, lote?.ProtocoloOperadora,
                c.Glosa, c.MotivoGlosa,
                ValorDeTabela: preco?.Valor,
                Recebido: realizados.Count > 0 ? realizados.Sum(l => l.Valor) : null,
                DataRecebimento: realizados.Select(l => l.DataPagamento ?? l.Data).DefaultIfEmpty().Max() is { } d && d != default ? d : null,
                Conciliado: realizados.Count > 0 && realizados.All(l => l.ConciliadoEm is not null && !string.IsNullOrWhiteSpace(l.IdBancario)),
                Previsto: previstos.Count > 0 ? previstos.Sum(l => l.Valor) : null,
                VencimentoPrevisto: previstos.Select(l => l.DataVencimento ?? l.Data).DefaultIfEmpty().Min() is { } v && v != default ? v : null));
        }
        return resultado;
    }

    /// <summary>
    /// A mediana da baixa ao pagamento nas guias da operadora já pagas nos
    /// <see cref="MesesDeHistorico"/> meses antes da competência. Abaixo da amostra mínima, a
    /// referência fixa — e a tela diz que é fixa.
    /// </summary>
    public async Task<PrazoDeReferencia> PrazoAsync(OperadoraRecuperacao operadora, DateOnly competencia, CancellationToken ct = default)
    {
        var mes = new DateOnly(competencia.Year, competencia.Month, 1);
        var codigos = DaOperadora(await _repo.CodigosNoPeriodoAsync(mes.AddMonths(-MesesDeHistorico), mes.AddDays(-1), ct), operadora)
            .Where(c => c.DataBaixa is not null).ToList();
        if (codigos.Count == 0) return PrazoDeReferencia.SemHistorico;

        var baixa = codigos.ToDictionary(c => c.Id, c => c.DataBaixa!.Value);
        var atrasos = (await _repo.LancamentosDeCodigosAsync(baixa.Keys.ToList(), ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.DataPagamento is not null)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .Select(g => g.Min(l => l.DataPagamento!.Value).DayNumber - baixa[g.Key].DayNumber);
        return PrazoDeReferencia.DoHistorico(atrasos);
    }

    /// <summary>Só convênio (não particular), atendimento não estornado, da operadora pedida.</summary>
    private static List<CodigoFaturamento> DaOperadora(IReadOnlyList<CodigoFaturamento> codigos, OperadoraRecuperacao operadora)
        => codigos.Where(c => c.Atendimento is { EstornadoEm: null, Particular: false } a
                              && a.Paciente is { } p
                              && OperadorasDaRecuperacao.Classificar(p.Convenio, p.ConvenioCodigo) == operadora)
                  .ToList();
}
