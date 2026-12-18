using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A previsão de recebimento do mês na Mesa da direção (dez/2026, #15 F1). Só leitura. Reúne as
/// guias atendidas no mês, o dinheiro que já entrou, o que está lançado a receber e a tabela de
/// preços, e entrega a conta pronta de <see cref="PrevisaoDeRecebimentoDoMes"/>. Não depende da
/// baixa da guia para ter número: guia sem baixa entra em "a apurar" pelo preço da tabela.
/// </summary>
public sealed class PrevisaoDeRecebimentoService(IClinicaRepositorio repo, PrecoConvenioService precos, ParametrosService parametros)
{
    public async Task<PrevisaoDeRecebimento> MesAsync(DateOnly hoje, decimal? meta, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        // Leituras em FILA no mesmo DbContext (nunca Task.WhenAll sobre o mesmo repositório).
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var codigos = (await repo.CodigosNoPeriodoParaLeituraAsync(inicio, fim, ct))
            .Where(c => c.Atendimento?.Paciente is not null
                        && c.Atendimento.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .ToList();

        var lancamentos = codigos.Count == 0
            ? []
            : await repo.LancamentosDeCodigosAsync(codigos.Select(c => c.Id).ToList(), ct);
        var porCodigo = lancamentos
            .Where(l => l.CodigoFaturamentoId is not null && l.Tipo == TipoLancamento.Entrada)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var guias = Montar(codigos, porCodigo, tabela).Select(d => d.Guia).ToList();

        var agora = hoje.ToDateTime(TimeOnly.MinValue);
        var horarios = await repo.AgendamentosNoPeriodoParaLeituraAsync(agora, fim.ToDateTime(TimeOnly.MaxValue), ct);
        var agendados = horarios
            .Where(a => a.Status == StatusAgendamento.Agendado && !a.Particular && a.Paciente is not null)
            .Select(a => (Codigo: CodigoDoConvenio(a.Paciente!), Horario: a))
            .Where(x => !string.Equals(x.Codigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(x.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase))
            .Select(x => new AgendadoNaPrevisao(
                x.Codigo,
                PrecoConvenioService.Escolher(tabela.Where(p => p.Ativo), x.Codigo,
                    x.Horario.PrimeiroCodigo ?? TipoCodigo.Acupuntura, DateOnly.FromDateTime(x.Horario.DataHora))?.Valor))
            .ToList();

        // Pendência da Mesa: operadora com guia no mês e sem prazo de pagamento informado.
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        var semPrazo = ConveniosSemPrazo(guias.Select(g => g.ConvenioCodigo), prazos);

        var pagamentos = await PagamentosDoConvenioAsync(hoje, ct);
        return PrevisaoDeRecebimentoDoMes.Montar(guias, agendados, meta,
                pagamentos.GroupBy(p => p.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Sum(p => p.Valor), StringComparer.OrdinalIgnoreCase))
            with { ConveniosSemPrazo = semPrazo, AvisosDePreco = AvisosDePrecoDoConvenio.Montar(tabela, hoje) };
    }

    /// <summary>
    /// Os MESMOS avisos curtos da Mesa para a tela da Previsão (que lê as guias do mês por
    /// <see cref="GuiasDoMesAsync"/>): operadora com guia e sem prazo, e preço faltando.
    /// </summary>
    public async Task<AvisosDaPrevisao> AvisosDasGuiasAsync(IReadOnlyList<GuiaDetalhada> doMes, DateOnly hoje, CancellationToken ct = default)
    {
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return new AvisosDaPrevisao(
            ConveniosSemPrazo(doMes.Select(g => g.Guia.ConvenioCodigo), prazos),
            AvisosDePrecoDoConvenio.Montar(tabela, hoje));
    }

    /// <summary>
    /// Os avisos de <see cref="AvisosDasGuiasAsync"/> para o mês de <paramref name="hoje"/>, sem montar as
    /// guias: quem só precisa dos avisos (o contador da barra do Gerente v2) não lê o dinheiro de cada
    /// guia. Os convênios são os das MESMAS guias de <see cref="GuiasDoMesAsync"/> (mesmo filtro); o
    /// teste compara as duas formas.
    /// </summary>
    public async Task<AvisosDaPrevisao> AvisosDoMesAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var convenios = (await repo.CodigosNoPeriodoParaLeituraAsync(inicio, inicio.AddMonths(1).AddDays(-1), ct))
            .Where(c => c.Atendimento?.Paciente is not null
                        && c.Atendimento.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .Select(c => CodigoDoConvenio(c.Atendimento!.Paciente!))
            .ToList();
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return new AvisosDaPrevisao(ConveniosSemPrazo(convenios, prazos), AvisosDePrecoDoConvenio.Montar(tabela, hoje));
    }

    /// <summary>
    /// O que os convênios pagaram PELO MÊS de atendimento sem guia (o crédito registrado em
    /// Demonstrativos): entrada REALIZADA, com convênio, competência no mês e sem vínculo com atendimento,
    /// código, horário ou pacote — o que tem vínculo já está no recebido do próprio atendimento.
    /// É a fonte única do "Recebido" que a Previsão, a Mesa e os Demonstrativos mostram.
    /// </summary>
    public async Task<IReadOnlyList<PagamentoDoConvenio>> PagamentosDoConvenioAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var lancamentos = await repo.PagamentosDeConvenioPorCompetenciaAsync(inicio, inicio.AddMonths(1).AddDays(-1), ct);
        return lancamentos
            .Where(EhPagamentoDoConvenio)
            .Select(l => new PagamentoDoConvenio(l.Id, l.ConvenioCodigo!, l.Data, l.DataPagamento, l.Valor, l.DocumentoReferencia, l.CriadoPor))
            .ToList();
    }

    /// <summary>A regra do pagamento do convênio sem guia (ver <see cref="PagamentosDoConvenioAsync"/>).</summary>
    public static bool EhPagamentoDoConvenio(LancamentoFinanceiro l)
        => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado
           && !string.IsNullOrWhiteSpace(l.ConvenioCodigo)
           && !string.Equals(l.ConvenioCodigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
           && l.CodigoFaturamentoId is null && l.AtendimentoId is null && l.AgendamentoId is null && l.PacotePacienteId is null;

    private static List<string> ConveniosSemPrazo(IEnumerable<string> codigos, IReadOnlyDictionary<string, PrazoDePagamento> prazos)
        => codigos
            .Where(c => !string.Equals(c, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase)
                        && !prazos.ContainsKey(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo(c))
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// As guias de um mês com o que as telas do Gerente v2 precisam para listar (data, paciente,
    /// quem lançou, tipo, prazo de faturamento). A MESMA montagem da previsão: a soma das linhas é o
    /// número da Mesa. Só leitura; guia de eletro sem 2º código não entra, como na previsão.
    /// </summary>
    public async Task<IReadOnlyList<GuiaDetalhada>> GuiasDoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var codigos = (await repo.CodigosNoPeriodoParaLeituraAsync(inicio, fim, ct))
            .Where(c => c.Atendimento?.Paciente is not null
                        && c.Atendimento.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .ToList();
        var lancamentos = codigos.Count == 0
            ? []
            : await repo.LancamentosDeCodigosAsync(codigos.Select(c => c.Id).ToList(), ct);
        var porCodigo = lancamentos
            .Where(l => l.CodigoFaturamentoId is not null && l.Tipo == TipoLancamento.Entrada)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        return Montar(codigos, porCodigo, tabela);
    }

    private static List<GuiaDetalhada> Montar(
        IReadOnlyList<CodigoFaturamento> codigos,
        Dictionary<int, List<LancamentoFinanceiro>> porCodigo,
        IReadOnlyList<PrecoConvenio> tabela)
    {
        return codigos.Select(c =>
        {
            var doCodigo = porCodigo.GetValueOrDefault(c.Id) ?? [];
            var realizado = doCodigo.Where(l => l.Status == StatusLancamento.Realizado).Sum(l => l.Valor);
            var previstos = doCodigo.Where(l => l.Status == StatusLancamento.Previsto).ToList();
            var codigoConvenio = CodigoDoConvenio(c.Atendimento!.Paciente!);
            var preco = PrecoConvenioService.Escolher(tabela.Where(p => p.Ativo), codigoConvenio, c.Tipo, c.Atendimento.Data, c.Especialidade);
            var guia = new GuiaNaPrevisao(
                c.Id, codigoConvenio, c.Baixado, realizado,
                previstos.Count == 0 ? null : previstos.Sum(l => l.Valor),
                previstos.Select(l => l.DataVencimento).Where(d => d is not null).DefaultIfEmpty(null).Min(),
                preco?.Valor,
                Eletro: c.Tipo == TipoCodigo.Eletroacupuntura);
            return new GuiaDetalhada(guia, c.Atendimento.Data, c.Atendimento.Paciente!.Nome,
                c.Atendimento.LancadoPor, AtendimentoDoBalcaoNaTela.RotularTipo(c.Tipo), c.DataPrevistaFaturamento);
        }).ToList();
    }

    private static string CodigoDoConvenio(Paciente p) => p.ConvenioCodigo ?? p.Convenio.ToString();
}
