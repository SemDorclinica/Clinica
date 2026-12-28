using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// D132 (homologação do PR 108, 19/12/2026): pela Semana, o profissional concluiu às 06:32 de 19/12 a
/// sessão de 22/12 — evolução de data futura no prontuário e sessão Realizada, com presença e guias,
/// três dias antes. A sessão de dia que ainda não chegou não se conclui nem ganha evolução, por nenhuma
/// porta; a de hoje e a de dia passado continuam concluindo como sempre.
/// </summary>
public sealed class SessaoDeDiaQueNaoChegouTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly ProntuarioService _prontuario;
    private readonly int _paciente, _profissional;

    // O "hoje" da regra (o relógio mais adiantado entre a máquina e a clínica), para o teste não
    // virar de dia no CI em UTC.
    private static DateTime Hoje => RegraDoDiaDaSessao.Agora().Date;

    public SessaoDeDiaQueNaoChegouTests()
    {
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
        _prontuario = new ProntuarioService(_repo);
        var paciente = new Paciente { Nome = "TESTE D132", Convenio = Convenio.UnimedIntercambio };
        var profissional = new Profissional { Nome = "Profissional de teste" };
        _db.AddRange(paciente, profissional);
        _db.SaveChanges();
        _paciente = paciente.Id; _profissional = profissional.Id;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private Task<Agendamento> Marcar(DateTime quando) => _agenda.AgendarAsync(_paciente, quando,
        ModalidadeAtendimento.AcupunturaComEletro, null, profissionalId: _profissional, encaixe: true);

    private Task<Evolucao> Escrever(int? horario, DateOnly data) => _prontuario.SalvarAsync(new Evolucao
    {
        PacienteId = _paciente, Data = data, AgendamentoId = horario, ProfissionalId = _profissional,
        EvaAntes = 5, EvaDepois = 2, TextoEvolucao = "Evolução fictícia"
    }, "teste");

    [Fact]
    public void A_regra_vale_por_dia_e_nao_por_hora()
    {
        var agora = new DateTime(2026, 12, 19, 6, 32, 0);

        RegraDoDiaDaSessao.AindaNaoChegou(new DateTime(2026, 12, 22, 15, 0, 0), agora).Should().BeTrue();
        RegraDoDiaDaSessao.AindaNaoChegou(new DateTime(2026, 12, 20, 0, 0, 0), agora).Should().BeTrue();
        // Hoje, antes ou depois da hora marcada, e dia passado: concluem.
        RegraDoDiaDaSessao.AindaNaoChegou(new DateTime(2026, 12, 19, 23, 0, 0), agora).Should().BeFalse();
        RegraDoDiaDaSessao.AindaNaoChegou(new DateTime(2026, 12, 19, 6, 0, 0), agora).Should().BeFalse();
        RegraDoDiaDaSessao.AindaNaoChegou(new DateTime(2026, 12, 16, 15, 0, 0), agora).Should().BeFalse();
    }

    [Fact]
    public void As_frases_dizem_o_dia_e_a_hora_da_sessao()
    {
        var agora = new DateTime(2026, 12, 19, 6, 32, 0);
        var futuro = new Agendamento { DataHora = new DateTime(2026, 12, 22, 15, 0, 0) };

        RegraDoDiaDaSessao.RecusaAoConcluir(futuro, agora).Should()
            .StartWith("A sessão de 22/12/2026 às 15:00 ainda não aconteceu").And.Contain("Nada foi concluído");
        RegraDoDiaDaSessao.RecusaAoConcluir(new Agendamento { DataHora = agora.Date.AddHours(15) }, agora).Should().BeNull();

        RegraDoDiaDaSessao.RecusaDaEvolucao(new DateOnly(2026, 12, 19), futuro.DataHora, agora).Should()
            .Contain("sessão de 22/12/2026 às 15:00").And.Contain("O que você escreveu continua na tela");
        RegraDoDiaDaSessao.RecusaDaEvolucao(new DateOnly(2026, 12, 22), null, agora).Should()
            .Contain("(22/12/2026) ainda não chegou");
        RegraDoDiaDaSessao.RecusaDaEvolucao(new DateOnly(2026, 12, 19), agora.Date.AddHours(15), agora).Should().BeNull();
        RegraDoDiaDaSessao.RecusaDaEvolucao(new DateOnly(2026, 12, 16), new DateTime(2026, 12, 16, 9, 0, 0), agora).Should().BeNull();
    }

    [Fact]
    public void O_agora_da_regra_nunca_fica_atras_da_hora_da_clinica_nem_da_maquina()
    {
        var antes = (Maquina: DateTime.Now, Clinica: HoraDaClinica.Agora());
        var agora = RegraDoDiaDaSessao.Agora();

        agora.Should().BeOnOrAfter(antes.Maquina).And.BeOnOrAfter(antes.Clinica);
    }

    [Fact]
    public async Task Sessao_de_dia_que_nao_chegou_nao_conclui_nem_grava_evolucao_por_nenhuma_porta()
    {
        var futuro = await Marcar(Hoje.AddDays(3).AddHours(15));
        var diaFuturo = DateOnly.FromDateTime(futuro.DataHora);

        // A folha (Consultório e portal) e o tablet gravam pelo ProntuarioService: a data futura e o
        // horário futuro são recusados com frase que chega à tela.
        var pelaData = await FluentActions.Awaiting(() => Escrever(futuro.Id, diaFuturo))
            .Should().ThrowAsync<InvalidOperationException>();
        pelaData.Which.Message.Should().Contain("o dia ainda não chegou");
        ErroFormularioTablet.EhPublico(pelaData.Which).Should().BeTrue();
        await FluentActions.Awaiting(() => Escrever(futuro.Id, DateOnly.FromDateTime(Hoje)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*o dia ainda não chegou*");
        await FluentActions.Awaiting(() => Escrever(null, diaFuturo))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ainda não chegou*");

        // A conclusão do profissional, do gerente, do tablet e da rotina passa por aqui.
        var concluir = await FluentActions.Awaiting(() => _agenda.ConcluirAtendimentoClinicoAsync(futuro.Id, "teste"))
            .Should().ThrowAsync<InvalidOperationException>();
        concluir.Which.Message.Should().Contain("ainda não aconteceu").And.Contain("Nada foi concluído");
        ErroFormularioTablet.EhPublico(concluir.Which).Should().BeTrue();
        // A presença do balcão também: presença é de quem veio.
        await FluentActions.Awaiting(() => _agenda.ConfirmarPresencaAsync(futuro.Id, operador: "teste"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ainda não aconteceu*");

        _db.ChangeTracker.Clear();
        var depois = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == futuro.Id);
        depois.Status.Should().Be(StatusAgendamento.Agendado);
        depois.FimAtendimentoEm.Should().BeNull();
        depois.AtendimentoId.Should().BeNull();
        (await _db.Evolucoes.CountAsync()).Should().Be(0);
        (await _db.Atendimentos.CountAsync()).Should().Be(0);
        (await _db.Codigos.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Sessao_de_hoje_conclui_antes_da_hora_marcada()
    {
        var hoje = await Marcar(Hoje.AddHours(23).AddMinutes(30));

        await Escrever(hoje.Id, DateOnly.FromDateTime(hoje.DataHora));
        var fim = await _agenda.ConcluirAtendimentoClinicoAsync(hoje.Id, "teste");

        hoje.Status.Should().Be(StatusAgendamento.Realizado);
        hoje.FimAtendimentoEm.Should().NotBeNull();
        fim.Atendimento.Codigos.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Sessao_de_dia_passado_sem_evolucao_ganha_a_evolucao_e_conclui()
    {
        var passado = await Marcar(Hoje.AddDays(-2).AddHours(9));

        var evo = await Escrever(passado.Id, DateOnly.FromDateTime(passado.DataHora));
        var fim = await _agenda.ConcluirAtendimentoClinicoAsync(passado.Id, "teste");

        passado.Status.Should().Be(StatusAgendamento.Realizado);
        evo.AtendimentoId.Should().Be(fim.Atendimento.Id);
        (await _db.Evolucoes.CountAsync()).Should().Be(1);
    }
}
