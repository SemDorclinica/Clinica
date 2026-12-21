using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// A previsão de recebimento do mês na Mesa da direção. Só leitura. Desde dez/2026 (decisão da
/// direção: "nada, nada se baseia por guia") ela conta os ATENDIMENTOS de convênio realizados no mês
/// × o preço da tabela — a MESMA leitura da aba Produção pela tabela
/// (<see cref="ProducaoPorAtendimentoService.DeConvenioAsync"/>), da meta e da DRE — com a data de
/// recebimento pelo prazo do convênio ("sem prazo" quando não há). O que o convênio já pagou pelo mês
/// (Demonstrativos) é mostrado à parte e nunca somado ao produzido. Guia, baixa e lançamento ligado ao
/// código não mudam número nenhum daqui; as guias como documento (o que pedir ao paciente) continuam em
/// <see cref="GuiasAPedirAsync"/>.
/// </summary>
public sealed class PrevisaoDeRecebimentoService(IClinicaRepositorio repo, PrecoConvenioService precos, ParametrosService parametros)
{
    public async Task<PrevisaoDeRecebimento> MesAsync(DateOnly hoje, decimal? meta, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        // Leituras em FILA no mesmo DbContext (nunca Task.WhenAll sobre o mesmo repositório).
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        // Os horários do MÊS uma vez só: dizem quem atendeu (os realizados) e o que ainda vem (de hoje ao fim).
        // Eram duas idas ao banco com o mesmo filtro, uma contida na outra, na abertura da Mesa.
        var horariosDoMes = await repo.AgendamentosNoPeriodoParaLeituraAsync(
            inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct);
        var atendimentos = await LerAtendimentosAsync(inicio, fim, prazos, ct, horariosDoMes);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);

        var agora = hoje.ToDateTime(TimeOnly.MinValue);
        var agendados = horariosDoMes
            .Where(a => a.DataHora >= agora)
            .Where(a => a.Status == StatusAgendamento.Agendado && !a.Particular && a.Paciente is not null)
            .Select(a => (Codigo: CodigoDoConvenio(a.Paciente!), Horario: a))
            .Where(x => !string.Equals(x.Codigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(x.Codigo, ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase))
            .Select(x => new AgendadoNaPrevisao(
                x.Codigo,
                PrecoConvenioService.Escolher(tabela.Where(p => p.Ativo), x.Codigo,
                    x.Horario.PrimeiroCodigo ?? TipoCodigo.Acupuntura, DateOnly.FromDateTime(x.Horario.DataHora))?.Valor))
            .ToList();

        var pagamentos = await PagamentosDoConvenioAsync(hoje, ct);
        return PrevisaoDeRecebimentoDoMes.Montar(atendimentos, agendados, meta,
                pagamentos.GroupBy(p => p.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Sum(p => p.Valor), StringComparer.OrdinalIgnoreCase),
                prazos)
            with
            {
                ConveniosSemPrazo = ConveniosSemPrazo(atendimentos.Select(a => a.ConvenioCodigo), prazos),
                AvisosDePreco = AvisosDePrecoDoConvenio.Montar(tabela, hoje)
            };
    }

    /// <summary>
    /// Os atendimentos de convênio REALIZADOS no mês, um por linha, com o valor pela tabela e a data
    /// prevista de recebimento: a base da Mesa, da Previsão por faixa, do Circuito e da Apuração. A soma
    /// de <see cref="AtendimentoNaPrevisao.Valor"/> é o convênio da aba Produção pela tabela.
    /// </summary>
    public async Task<IReadOnlyList<AtendimentoNaPrevisao>> AtendimentosDoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return await LerAtendimentosAsync(inicio, inicio.AddMonths(1).AddDays(-1), prazos, ct);
    }

    /// <summary>
    /// Os MESMOS avisos curtos da Mesa para a tela da Previsão (que lê os atendimentos do mês por
    /// <see cref="AtendimentosDoMesAsync"/>): convênio atendido e sem prazo, e preço faltando.
    /// </summary>
    public async Task<AvisosDaPrevisao> AvisosDosAtendimentosAsync(IReadOnlyList<AtendimentoNaPrevisao> doMes, DateOnly hoje, CancellationToken ct = default)
    {
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return new AvisosDaPrevisao(
            ConveniosSemPrazo(doMes.Select(a => a.ConvenioCodigo), prazos),
            AvisosDePrecoDoConvenio.Montar(tabela, hoje));
    }

    /// <summary>
    /// Os avisos de <see cref="AvisosDosAtendimentosAsync"/> para o mês de <paramref name="hoje"/>, sem
    /// valorar os atendimentos: quem só precisa dos avisos (o contador da barra do Gerente v2) não
    /// resolve preço. Os convênios são os dos MESMOS atendimentos de <see cref="AtendimentosDoMesAsync"/>
    /// (mesmo filtro, <see cref="ProducaoPorAtendimentoService.ContaComoConvenio"/>); o teste compara as duas formas.
    /// </summary>
    public async Task<AvisosDaPrevisao> AvisosDoMesAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var convenios = (await repo.AtendimentosNoPeriodoAsync(inicio, inicio.AddMonths(1).AddDays(-1), ct))
            .Where(ProducaoPorAtendimentoService.ContaComoConvenio)
            .Select(a => ProducaoPorAtendimentoService.ChaveDoConvenio(a.Paciente!))
            .ToList();
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return new AvisosDaPrevisao(ConveniosSemPrazo(convenios, prazos), AvisosDePrecoDoConvenio.Montar(tabela, hoje));
    }

    private async Task<IReadOnlyList<AtendimentoNaPrevisao>> LerAtendimentosAsync(
        DateOnly inicio, DateOnly fim, IReadOnlyDictionary<string, PrazoDePagamento> prazos, CancellationToken ct,
        IReadOnlyList<Agendamento>? horariosDoPeriodo = null)
    {
        var lidos = (await repo.AtendimentosNoPeriodoAsync(inicio, fim, ct))
            .Where(a => a.RealizadoEm is not null && a.EstornadoEm is null && a.Paciente is not null)
            .ToList();
        if (lidos.Count == 0) return [];
        var porId = lidos.ToDictionary(a => a.Id);
        var deConvenio = await new ProducaoPorAtendimentoService(repo, precos).DeConvenioAsync(lidos, ct);

        // O horário só diz QUEM atendeu (o mais recente ganha, como na meta e no repasse). D96: pelo Rotulo (o nome
        // curto, senão o completo), o mesmo nome do Repasse do mês, das Regras de repasse e do relatório.
        var profissionais = (horariosDoPeriodo ?? await repo.AgendamentosNoPeriodoParaLeituraAsync(
                inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct))
            .Select(h => (Id: h.AtendimentoId ?? h.AtendimentoSubstitutoId, Horario: h))
            .Where(x => x.Id is not null)
            .GroupBy(x => x.Id!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Horario.Id).First().Horario.Profissional?.Rotulo);

        return deConvenio
            .Select(c =>
            {
                var a = porId[c.AtendimentoId];
                return new AtendimentoNaPrevisao(
                    c.AtendimentoId, c.Data, a.Paciente!.Nome, profissionais.GetValueOrDefault(c.AtendimentoId),
                    a.LancadoPor, c.ConvenioChave, c.ValorTabela, c.SemPreco,
                    PrevisaoDeRecebimentoDoMes.RecebimentoPrevisto(c.Data, prazos.GetValueOrDefault(c.ConvenioChave)));
            })
            .OrderByDescending(a => a.Data).ThenBy(a => a.Paciente, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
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
    /// As guias a pedir ao paciente que a Mesa e a Gestão › Pendências contam (homologação do PR 108, D152):
    /// a MESMA leitura e a mesma regra de Faturamento › Pendências e baixas (<see cref="PendenciaService.Pendentes"/>,
    /// sobre <c>CodigosEmAbertoAsync</c>), de TODOS os meses, até o maior limite das janelas (a semana pode
    /// passar do fim do mês). <see cref="PendenciasDoMes.Montar"/> recorta Hoje, Semana e Mês. Antes a Gestão
    /// lia só as guias do mês corrente e não tirava a não conformidade: em 01/01 as de dezembro sumiam dela e
    /// continuavam no Faturamento.
    /// </summary>
    public async Task<IReadOnlyList<GuiaDetalhada>> GuiasAPedirAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var ate = PendenciasDoMes.LimiteDaLeitura(hoje);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var codigos = PendenciaService.Pendentes(await repo.CodigosEmAbertoAsync(ct), ate)
            .Where(c => c.Atendimento?.Paciente is not null)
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
