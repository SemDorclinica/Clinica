using Clinica.Application.Formatacao;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// "Nenhum horário sem desfecho" (dez/2026): o Remarcou deixa rastro ligado ao horário novo, o
/// cancelamento guarda quem cancelou e o motivo, e o horário vencido cuja sessão foi lançada por fora
/// é encerrado sozinho apontando para ela. Dados fictícios.
/// </summary>
public class DesfechoDoHorarioTests : IDisposable
{
    private static readonly DateTime Vencido = new(2026, 10, 5, 9, 0, 0);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _prof;

    public DesfechoDoHorarioTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var prof = new Profissional { Nome = "Dra. Exemplo", Ativo = true };
        _db.Profissionais.Add(prof);
        _db.SaveChanges();
        _prof = prof.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
    }

    private async Task<int> PacienteAsync()
    {
        var p = new Paciente { Nome = "Paciente Exemplo", Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    private Task<Agendamento> MarcarAsync(int paciente, DateTime quando)
        => _agenda.AgendarAsync(paciente, quando, ModalidadeAtendimento.AcupunturaSimples, null,
            profissionalId: _prof, operador: "recepcao");

    // ------------------------------------------------------------ Remarcou

    [Fact]
    public async Task Remarcar_horario_vencido_deixa_o_rastro_no_dia_antigo_ligado_ao_horario_que_seguiu()
    {
        var paciente = await PacienteAsync();
        var horario = await MarcarAsync(paciente, Vencido);
        var novoDia = HoraDaClinica.Agora().Date.AddDays(9).AddHours(10);

        var seguiu = await _agenda.RemarcarAsync(horario.Id, novoDia, null, operador: "recepcao");

        seguiu.Id.Should().Be(horario.Id, "o horário que segue é o mesmo: guias e confirmação vão com ele");
        _db.ChangeTracker.Clear();
        var rastro = await _db.Agendamentos.SingleAsync(a => a.Id != horario.Id);
        rastro.DataHora.Should().Be(Vencido);
        rastro.Status.Should().Be(StatusAgendamento.Cancelado);
        rastro.RemarcadoParaId.Should().Be(horario.Id);
        rastro.ProfissionalId.Should().Be(_prof);
        rastro.Remarcado.Should().BeTrue();
        rastro.ContaComoCancelamento.Should().BeFalse("remarcar não é cancelar nem faltar");
        rastro.OcupaAgenda.Should().BeFalse();
        (await _db.Agendamentos.SingleAsync(a => a.Id == horario.Id)).DataHora.Should().Be(novoDia);
        (await _db.Auditoria.SingleAsync(e => e.Acao == "AgendamentoRemarcado")).Detalhe
            .Should().Contain("05/10/2026 09:00").And.Contain("guarda o rastro");
    }

    /// <summary>
    /// Os leitores que ainda contavam o rastro como cancelamento (dez/2026): a ocupação por profissional
    /// da Agenda do dia e o Relatório de atendimentos. E o rastro não herda a série — quem segue nela é o
    /// horário remarcado.
    /// </summary>
    [Fact]
    public async Task Rastro_da_remarcacao_fica_fora_da_ocupacao_do_relatorio_de_atendimentos_e_da_serie()
    {
        var paciente = await PacienteAsync();
        var horario = await MarcarAsync(paciente, Vencido);
        horario.SerieId = "serie-exemplo";
        await _db.SaveChangesAsync();
        await _agenda.RemarcarAsync(horario.Id, HoraDaClinica.Agora().Date.AddDays(9).AddHours(10), null, operador: "recepcao");

        _db.ChangeTracker.Clear();
        var rastro = await _db.Agendamentos.SingleAsync(a => a.Id != horario.Id);
        rastro.SerieId.Should().BeNull();
        (await _agenda.DaSerieAsync("serie-exemplo")).Select(a => a.Id).Should().Equal(horario.Id);
        AgendaService.CalcularOcupacao([rastro]).Single().Cancelados.Should().Be(0);

        var dia = DateOnly.FromDateTime(Vencido);
        var relatorio = await new RelatorioDeAtendimentosService(_repo).GerarAsync(
            new(dia, dia, Situacoes: [StatusAgendamento.Cancelado]));
        relatorio.Linhas.Should().BeEmpty("remarcar não é cancelar: o dia antigo não ganha um cancelamento no relatório");
    }

    [Fact]
    public async Task Remarcar_horario_futuro_so_move_e_reabrir_um_cancelado_limpa_o_desfecho()
    {
        var paciente = await PacienteAsync();
        var futuro = HoraDaClinica.Agora().Date.AddDays(5).AddHours(10);
        var horario = await MarcarAsync(paciente, futuro);

        await _agenda.RemarcarAsync(horario.Id, futuro.AddDays(2), null, operador: "recepcao");
        (await _db.Agendamentos.CountAsync()).Should().Be(1, "horário que ainda não venceu não precisa de rastro");

        await _agenda.CancelarComMotivoAsync(horario.Id, "viagem", "recepcao", quem: QuemCancelou.Paciente);
        await _agenda.RemarcarAsync(horario.Id, futuro.AddDays(3), null, operador: "recepcao");
        _db.ChangeTracker.Clear();
        var reaberto = await _db.Agendamentos.SingleAsync();
        reaberto.Status.Should().Be(StatusAgendamento.Agendado);
        reaberto.CanceladoPor.Should().BeNull();
        reaberto.MotivoCancelamento.Should().BeNull();
    }

    // ------------------------------------------------------------ Cancelou

    [Fact]
    public async Task Cancelar_grava_quem_cancelou_e_o_motivo_no_horario_e_na_trilha()
    {
        var paciente = await PacienteAsync();
        var horario = await MarcarAsync(paciente, Vencido);

        await FluentActions.Awaiting(() => _agenda.CancelarComMotivoAsync(horario.Id, "x", "recepcao", quem: "Outro"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*paciente ou a clínica*");
        await _agenda.CancelarComMotivoAsync(horario.Id, "médica de licença", "recepcao", quem: QuemCancelou.Clinica);

        _db.ChangeTracker.Clear();
        var cancelado = await _db.Agendamentos.SingleAsync();
        cancelado.Status.Should().Be(StatusAgendamento.Cancelado);
        cancelado.CanceladoPor.Should().Be(QuemCancelou.Clinica);
        cancelado.MotivoCancelamento.Should().Be("médica de licença");
        cancelado.ContaComoCancelamento.Should().BeTrue();
        (await _db.Auditoria.SingleAsync(e => e.Acao == "AgendamentoCancelado")).Detalhe
            .Should().Contain("pela clínica").And.Contain("médica de licença");
    }

    [Fact]
    public void A_pergunta_de_quem_cancelou_vira_o_valor_gravado()
    {
        ConciliacaoAgendaNaTela.OpcoesQuemCancelou.Should().HaveCount(2);
        ConciliacaoAgendaNaTela.QuemDaOpcao(0).Should().Be(QuemCancelou.Paciente);
        ConciliacaoAgendaNaTela.QuemDaOpcao(1).Should().Be(QuemCancelou.Clinica);
        ConciliacaoAgendaNaTela.QuemDaOpcao(null).Should().BeNull("desistir da pergunta não cancela");
        ConciliacaoAgendaNaTela.DesfechoCancelamento(QuemCancelou.Paciente, "viagem", []).Should().Be("Cancelado pelo paciente: viagem.");
    }

    [Fact]
    public void Outro_desfecho_guarda_remarcou_e_cancelou_e_a_remarcacao_recusa_a_mesma_data()
    {
        ConciliacaoAgendaNaTela.OutrosDesfechos(true).Select(i => (i.Acao, i.Habilitado))
            .Should().Equal((OutroDesfecho.Remarcou, true), (OutroDesfecho.Cancelou, true));
        ConciliacaoAgendaNaTela.OutrosDesfechos(false).Should().OnlyContain(i => !i.Habilitado && i.Motivo != null);

        var era = new DateTime(2026, 11, 24, 14, 0, 0);
        ConciliacaoAgendaNaTela.EraQuando(era).Should().Be("Era 24/11 14:00");
        ConciliacaoAgendaNaTela.RecusaDaRemarcacao(era, era).Should().Be("Escolha a nova data ou hora.");
        ConciliacaoAgendaNaTela.RecusaDaRemarcacao(era, era.AddHours(1)).Should().BeNull();
        ConciliacaoAgendaNaTela.RecusaDaRemarcacao(era, era.AddDays(2)).Should().BeNull();
    }

    // ------------------------------------------------------------ Veio, e a sessão foi lançada por fora

    private ConclusaoAutomaticaService Conclusao => new(_db, _repo, new(_repo, new(_repo)), new(_repo));

    [Fact]
    public async Task Horario_vencido_com_a_sessao_do_dia_lancada_por_fora_e_encerrado_sozinho_apontando_para_ela()
    {
        var paciente = await PacienteAsync();
        var horario = await MarcarAsync(paciente, Vencido);
        // A sessão lançada pelo Novo atendimento, direto (sem passar pelo horário).
        var sessao = await new AtendimentoService(_repo).LancarAsync(paciente, DateOnly.FromDateTime(Vencido),
            ModalidadeAtendimento.AcupunturaSimples);
        var codigosAntes = await _db.Codigos.CountAsync();
        var agora = Vencido.AddDays(2);

        var pares = await Conclusao.SubstituiveisAsync(agora);
        pares.Should().Equal((horario.Id, sessao.Atendimento.Id));
        (await Conclusao.SubstituirPelaSessaoDoDiaAsync(horario.Id, sessao.Atendimento.Id, agora)).Should().BeTrue();

        _db.ChangeTracker.Clear();
        var encerrado = await _db.Agendamentos.SingleAsync();
        encerrado.Status.Should().Be(StatusAgendamento.Substituido);
        encerrado.AtendimentoSubstitutoId.Should().Be(sessao.Atendimento.Id);
        (await _db.Codigos.CountAsync()).Should().Be(codigosAntes, "nenhuma guia nasce: a sessão já tem as dela");
        (await _db.Auditoria.SingleAsync(e => e.Acao == "AgendamentoSubstituido")).Operador
            .Should().Be(ConclusaoAutomaticaService.OperadorSubstituicao);

        // Rodar de novo não faz nada.
        (await Conclusao.SubstituiveisAsync(agora)).Should().BeEmpty();
        (await Conclusao.SubstituirPelaSessaoDoDiaAsync(horario.Id, sessao.Atendimento.Id, agora)).Should().BeFalse();
    }

    [Fact]
    public async Task Ambiguo_outra_modalidade_ou_horario_de_hoje_ficam_para_a_recepcao()
    {
        var paciente = await PacienteAsync();
        var dia = DateOnly.FromDateTime(Vencido);
        // Dois horários iguais no dia para UMA sessão: ambíguo.
        await MarcarAsync(paciente, Vencido);
        await MarcarAsync(paciente, Vencido.AddHours(4));
        await new AtendimentoService(_repo).LancarAsync(paciente, dia, ModalidadeAtendimento.AcupunturaSimples);
        // Outra paciente: horário de acupuntura, sessão de BSV no dia — outra modalidade.
        var outra = await PacienteAsync();
        await MarcarAsync(outra, Vencido);
        await new AtendimentoService(_repo).LancarAsync(outra, dia, ModalidadeAtendimento.BsvApenas);

        (await Conclusao.SubstituiveisAsync(Vencido.AddDays(2))).Should().BeEmpty();
        // O horário de HOJE ainda está no dia: não é vencido.
        (await Conclusao.SubstituiveisAsync(Vencido.AddHours(10))).Should().BeEmpty();
    }

    /// <summary>
    /// A disputa não pode depender de os dois horários caírem na mesma página (200, por Id). O laço avança
    /// por Id, e a releitura dentro da transação começa NO horário: o concorrente de Id menor ficava
    /// invisível, e o horário ambíguo era encerrado como se fosse o único.
    /// </summary>
    [Fact]
    public async Task Ambiguo_continua_ambiguo_quando_o_concorrente_ficou_em_outra_pagina()
    {
        var paciente = await PacienteAsync();
        var primeiro = await MarcarAsync(paciente, Vencido);
        var segundo = await MarcarAsync(paciente, Vencido.AddHours(4));
        var sessao = await new AtendimentoService(_repo).LancarAsync(paciente, DateOnly.FromDateTime(Vencido),
            ModalidadeAtendimento.AcupunturaSimples);
        var agora = Vencido.AddDays(2);

        // A página que começa DEPOIS do primeiro só enxerga o segundo.
        (await Conclusao.SubstituiveisAsync(agora, depois: primeiro.Id)).Should().BeEmpty();
        // E a porta que encerra relê a partir do próprio horário: também recusa.
        (await Conclusao.SubstituirPelaSessaoDoDiaAsync(segundo.Id, sessao.Atendimento.Id, agora)).Should().BeFalse();

        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.CountAsync(a => a.Status == StatusAgendamento.Agendado)).Should().Be(2);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
