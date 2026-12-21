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
/// código não mudam número nenhum daqui. Desde 21/12/2026 a Mesa abre na previsão de RECEBIMENTO do mês
/// (<see cref="EntradaDoMesAsync"/>: particular e convênio, com o que já entrou), e as "guias a pedir ao
/// paciente" saíram da Gestão (a guia continua só no app do Faturamento).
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
        var convenios = await ConveniosAtendidosNoMesAsync(hoje, ct);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return new AvisosDaPrevisao(ConveniosSemPrazo(convenios, prazos), AvisosDePrecoDoConvenio.Montar(tabela, hoje));
    }

    /// <summary>
    /// Os códigos dos convênios com atendimento no mês de <paramref name="hoje"/> — o MESMO filtro de
    /// <see cref="AvisosDoMesAsync"/> (e, por ele, da lista "sem prazo" da Mesa). A aba Prazos usa para dizer quais das
    /// operadoras sem prazo a Mesa cita (homologação 21/12/2026). Sem repetição, sem diferença de maiúscula.
    /// </summary>
    public async Task<IReadOnlyList<string>> ConveniosAtendidosNoMesAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        return (await repo.AtendimentosNoPeriodoAsync(inicio, inicio.AddMonths(1).AddDays(-1), ct))
            .Where(ProducaoPorAtendimentoService.ContaComoConvenio)
            .Select(a => ProducaoPorAtendimentoService.ChaveDoConvenio(a.Paciente!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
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
    /// A PREVISÃO DE RECEBIMENTO do mês de <paramref name="hoje"/>, o destaque da Mesa (regra em
    /// <see cref="EntradaDoMes.Montar"/>): o particular que entrou e o que ainda vence no mês, e o convênio
    /// que já pagou e o que o prazo traz para este mês pelos atendimentos × tabela (o convênio sem prazo cadastrado,
    /// pelos atendimentos do próprio mês, desde a homologação de 21/12/2026). Nada de guia.
    /// Os atendimentos são lidos para trás pela janela do maior prazo (<see cref="EntradaDoMes.JanelaDosAtendimentos"/>),
    /// sem ler horários (quem atendeu não muda a previsão).
    /// </summary>
    public async Task<EntradaPrevistaNoMes> EntradaDoMesAsync(DateOnly hoje, CancellationToken ct = default)
    {
        // Leituras em FILA no mesmo DbContext (nunca Task.WhenAll sobre o mesmo repositório). A Mesa
        // lê as duas metades em escopos separados, em paralelo (AberturaDosAppsTests conta as idas em série).
        var lancamentos = await LancamentosDaEntradaAsync(hoje, ct);
        var atendimentos = await AtendimentosDaEntradaAsync(hoje, ct: ct);
        return EntradaDoMes.Montar(hoje, lancamentos, atendimentos);
    }

    /// <summary>Os lançamentos do mês de <paramref name="hoje"/> que a previsão do mês lê (metade de <see cref="EntradaDoMesAsync"/>).</summary>
    public Task<IReadOnlyList<LancamentoFinanceiro>> LancamentosDaEntradaAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        return repo.LancamentosNoPeriodoAsync(inicio, inicio.AddMonths(1).AddDays(-1), ct: ct);
    }

    /// <summary>Os atendimentos de convênio que a previsão do mês lê, pela janela do maior prazo (metade de <see cref="EntradaDoMesAsync"/>).</summary>
    /// <param name="hoje">O dia da leitura: os atendimentos vão até o fim do mês dele.</param>
    /// <param name="desde">O primeiro recebimento que interessa; sem ele, o começo do mês de <paramref name="hoje"/>.</param>
    public async Task<IReadOnlyList<AtendimentoNaPrevisao>> AtendimentosDaEntradaAsync(DateOnly hoje, DateOnly? desde = null, CancellationToken ct = default)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        return await LerAtendimentosAsync(
            (desde ?? inicio).AddDays(-EntradaDoMes.JanelaDosAtendimentos(prazos.Values)), fim, prazos, ct, horariosDoPeriodo: []);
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

    private static string CodigoDoConvenio(Paciente p) => p.ConvenioCodigo ?? p.Convenio.ToString();
}
