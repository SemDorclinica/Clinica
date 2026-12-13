using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// Monta a <see cref="LeituraDaAgenda"/> do motor de previsão a partir da MESMA foto do mês que
/// apura os seis números (<see cref="FotoDoMes"/>) e das tabelas (<see cref="TabelasDoCentro"/>).
/// Pura: não lê banco, não grava. As decisões de pagador seguem as da visão executiva
/// (<see cref="SessaoParticular"/>, "a definir" na ficha, código do convênio da ficha), para os
/// dois lados da tela não discordarem sobre QUEM paga.
/// </summary>
public static class MontagemDaLeituraDaAgenda
{
    public static LeituraDaAgenda Montar(FotoDoMes foto, TabelasDoCentro tabelas)
    {
        ArgumentNullException.ThrowIfNull(foto);
        ArgumentNullException.ThrowIfNull(tabelas);

        Paciente? Ficha(int id) => foto.Pacientes.TryGetValue(id, out var p) ? p : null;

        var agendamentos = foto.Agendamentos.GroupBy(a => a.Id).Select(g => g.First()).ToList();
        var horarios = agendamentos.Select(a =>
        {
            var ficha = Ficha(a.PacienteId);
            return new HorarioDaAgenda(
                a.Id, a.PacienteId, a.DataHora, a.Status, a.ModalidadePrevista, Pagador(ficha, a.Particular),
                a.EspecialidadeConsulta, a.ColetaPreventivo, a.ProfissionalId, a.AtendimentoId, a.AtendimentoSubstitutoId,
                a.Encaixe, a.CasalId, a.CasalTitular, ficha?.PossuiApp,
                ModalidadeCodigo: a.ModalidadeCodigo, EspecialidadeCodigo: a.EspecialidadeConsultaCodigo);
        }).ToList();

        // O atendimento não guarda o profissional nem o casal: vêm do horário ligado a ele
        // (o horário próprio primeiro; depois o que o substituiu).
        var horarioDaSessao = agendamentos
            .Where(a => a.AtendimentoId is not null).GroupBy(a => a.AtendimentoId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Id).First());
        foreach (var a in agendamentos.Where(a => a.AtendimentoSubstitutoId is not null).OrderBy(a => a.Id))
            horarioDaSessao.TryAdd(a.AtendimentoSubstitutoId!.Value, a);

        var atendimentos = foto.Atendimentos.GroupBy(a => a.Id).Select(g => g.First()).ToList();
        var sessoes = atendimentos.Select(s =>
        {
            var ficha = Ficha(s.PacienteId);
            horarioDaSessao.TryGetValue(s.Id, out var h);
            return new SessaoDoAtendimento(
                s.Id, s.PacienteId, s.Data, s.Modalidade, Pagador(ficha, s.Particular), s.RealizadoEm, s.EstornadoEm,
                s.EspecialidadeConsulta, s.ColetaPreventivo, h?.ProfissionalId, ficha?.PossuiApp, h?.CasalId, h?.CasalTitular,
                s.ModalidadeCodigo, s.EspecialidadeConsultaCodigo);
        }).ToList();

        // Entrada ligada pelo código de faturamento (recebimento de guia) pertence ao atendimento do código.
        var atendimentoDoCodigo = atendimentos.SelectMany(a => a.Codigos.Select(c => (c.Id, a.Id)))
            .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().Item2);
        var entradas = foto.EntradasLigadas.GroupBy(l => l.Id).Select(g => g.First())
            .Where(l => l.Tipo == TipoLancamento.Entrada)
            .Select(l => new EntradaFinanceira(
                l.Id, l.Valor, Situacao(l.Status),
                l.AtendimentoId ?? (l.CodigoFaturamentoId is { } cod && atendimentoDoCodigo.TryGetValue(cod, out var at) ? at : null),
                l.AgendamentoId,
                SemFormaDePagamento: l.FormaPagamento is null))
            .ToList();

        var consumos = foto.Consumos.Where(c => c.AtendimentoId is not null)
            .Select(c => new ConsumoDePacote(c.AtendimentoId!.Value, c.PacotePacienteId, c.CanceladoEm is null))
            .ToList();
        var pacotes = tabelas.Pacotes
            .Select(p => new PacoteDoPaciente(p.Id, p.PacienteId, p.DataCompra, p.ValidoAte, p.SaldoSessoes, p.Cancelado))
            .ToList();

        // Linha sem código de modalidade não vale para "todas": fica de fora (vira pendência, nunca preço alheio).
        var precosParticular = tabelas.PrecosParticular
            .Where(p => !string.IsNullOrWhiteSpace(p.ModalidadeCodigo))
            .Select(p => new PrecoParticularVigente(p.Id, p.Valor, p.VigenteDe ?? DateOnly.MinValue, p.VigenteAte,
                ProfissionalId: p.ProfissionalId, Ativo: p.Ativo,
                ModalidadeCodigo: p.ModalidadeCodigo.Trim(),
                EspecialidadeCodigo: string.IsNullOrWhiteSpace(p.EspecialidadeCodigo) ? null : p.EspecialidadeCodigo.Trim()))
            .ToList();
        var precosConvenio = tabelas.PrecosConvenio
            .Where(p => !string.IsNullOrWhiteSpace(p.ConvenioCodigo))
            .Select(p => new PrecoConvenioVigente(p.Id, p.ConvenioCodigo.Trim(), p.Tipo, p.Valor,
                p.VigenteDe ?? DateOnly.MinValue, p.VigenteAte, p.Especialidade, p.Ativo))
            .ToList();

        var planos = horarios.Select(h => h.Pagador).Concat(sessoes.Select(s => s.Pagador))
            .Where(p => p.Tipo == TipoPagador.Convenio && p.Familia == Domain.Convenio.Personalizado && p.CodigoPlano is not null)
            .Select(p => p.CodigoPlano!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(codigo => (codigo, cfg: CatalogoConvenios.Config(codigo)))
            .Where(x => x.cfg is not null)
            .Select(x => RegraDoPlano(x.codigo, x.cfg!))
            .ToList();

        return new LeituraDaAgenda(horarios, sessoes, precosParticular, precosConvenio, entradas, pacotes, consumos, planos);
    }

    /// <summary>
    /// Quem paga, pela ficha: sem ficha lida = a definir (nunca particular por omissão); depois a
    /// regra única do particular; depois "convênio a definir"; senão o convênio e o código da ficha.
    /// </summary>
    public static PagadorInformado Pagador(Paciente? ficha, bool marcadaParticular)
    {
        if (ficha is null) return PagadorInformado.ADefinir;
        if (SessaoParticular.Eh(ficha, marcadaParticular)) return PagadorInformado.Particular;
        if (ficha.ConvenioADefinir) return PagadorInformado.ADefinir;
        return new PagadorInformado(TipoPagador.Convenio, ficha.Convenio, VisaoExecutivaCalculo.CodigoDoConvenio(ficha), ficha.ConvenioNome);
    }

    /// <summary>
    /// A configuração da <see cref="RegraGenerica"/> traduzida para o motor: eletro no mesmo dia ou
    /// como 2º código (dependendo do aplicativo, se for o caso); BSV com acupuntura gera os dois só
    /// quando há 2º código, e a acupuntura depende do aplicativo como na regra.
    /// </summary>
    public static RegraDoPlanoPersonalizado RegraDoPlano(string codigo, ConfiguracaoRegraGenerica cfg)
    {
        var bsv = !cfg.FaturaBsv ? ComposicaoBsvComAcupuntura.SoAcupuntura
            : cfg.TemSegundoCodigo ? ComposicaoBsvComAcupuntura.Ambos
            : ComposicaoBsvComAcupuntura.SoBsv;
        return new RegraDoPlanoPersonalizado(
            codigo,
            CobreAcupuntura: true,
            EletroGeraSegundo: cfg.FazEletro && (cfg.EletroNoMesmoDia || cfg.TemSegundoCodigo),
            EletroDependeDeAplicativo: cfg.FazEletro && !cfg.EletroNoMesmoDia && cfg.SegundoCodigoDependeApp,
            BsvComAcupuntura: bsv,
            CobreBsv: cfg.FaturaBsv,
            AcupunturaDoBsvDependeDeAplicativo: cfg.FaturaBsv && cfg.TemSegundoCodigo && cfg.SegundoCodigoDependeApp);
    }

    private static SituacaoEntrada Situacao(StatusLancamento s) => s switch
    {
        StatusLancamento.Realizado => SituacaoEntrada.Realizada,
        StatusLancamento.Cancelado => SituacaoEntrada.Cancelada,
        _ => SituacaoEntrada.Prevista,
    };
}
