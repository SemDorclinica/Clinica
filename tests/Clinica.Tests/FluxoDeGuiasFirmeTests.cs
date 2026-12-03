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
/// O fluxo de guias mais firme (dez/2026, diagnóstico de 02/12): o lançamento avulso se liga sozinho ao
/// horário do dia; a mesma senha não vai para duas sessões do mesmo paciente no mesmo dia; e o horário
/// com evolução e sem atendimento aparece como pendência. Dados fictícios.
/// </summary>
public class FluxoDeGuiasFirmeTests : IDisposable
{
    private static readonly DateTime Manha = new(2026, 10, 5, 9, 0, 0);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _prof;

    public FluxoDeGuiasFirmeTests()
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

    private async Task<int> PacienteAsync(Convenio convenio = Convenio.UnimedPadrao)
    {
        var p = new Paciente { Nome = "Paciente Exemplo", Convenio = convenio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    // ------------------------------------------------------------ 1. o horário do dia se liga sozinho

    [Fact]
    public async Task Avulso_com_horario_do_dia_da_mesma_modalidade_vai_para_o_horario_e_o_conclui()
    {
        var paciente = await PacienteAsync();
        var marcado = await _agenda.AgendarAsync(paciente, Manha, ModalidadeAtendimento.AcupunturaSimples, null,
            profissionalId: _prof, operador: "recepcao");

        var (horario, lancamento) = await _agenda.LancarAvulsoAsync(paciente, Manha.AddMinutes(20),
            ModalidadeAtendimento.AcupunturaSimples, null, operador: "recepcao");

        horario.Id.Should().Be(marcado.Id, "o lançamento foi para o horário marcado, sem encaixe novo");
        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.CountAsync()).Should().Be(1);
        var relido = await _db.Agendamentos.SingleAsync();
        relido.Status.Should().Be(StatusAgendamento.Realizado);
        relido.AtendimentoId.Should().Be(lancamento.Atendimento.Id);
    }

    [Fact]
    public async Task Avulso_de_outra_modalidade_nao_se_liga_e_nasce_encaixe()
    {
        var paciente = await PacienteAsync();
        var marcado = await _agenda.AgendarAsync(paciente, Manha.AddHours(5), ModalidadeAtendimento.BsvApenas, null,
            profissionalId: _prof, operador: "recepcao");

        var (horario, _) = await _agenda.LancarAvulsoAsync(paciente, Manha,
            ModalidadeAtendimento.AcupunturaSimples, null, operador: "recepcao");

        horario.Id.Should().NotBe(marcado.Id);
        horario.Encaixe.Should().BeTrue();
        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.SingleAsync(a => a.Id == marcado.Id)).Status.Should().Be(StatusAgendamento.Agendado);
    }

    [Fact]
    public void Entre_dois_horarios_iguais_liga_o_mais_perto_da_hora()
    {
        var cedo = new Agendamento { Id = 1, DataHora = Manha, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, ModalidadeCodigo = "AcupunturaSimples" };
        var tarde = new Agendamento { Id = 2, DataHora = Manha.AddHours(6), ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, ModalidadeCodigo = "AcupunturaSimples" };
        var feito = new Agendamento { Id = 3, DataHora = Manha.AddHours(5), Status = StatusAgendamento.Realizado, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples };

        AgendaService.HorarioParaLigar([cedo, tarde, feito], Manha.AddHours(5), "AcupunturaSimples", null)!.Id.Should().Be(2);
        AgendaService.HorarioParaLigar([cedo, tarde], Manha.AddHours(1), "AcupunturaSimples", null)!.Id.Should().Be(1);
        AgendaService.HorarioParaLigar([cedo, tarde], Manha, "BsvApenas", null).Should().BeNull();
        var comAtendimento = new Agendamento { Id = 4, DataHora = Manha, AtendimentoId = 99, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, ModalidadeCodigo = "AcupunturaSimples" };
        AgendaService.HorarioParaLigar([comAtendimento], Manha, "AcupunturaSimples", null).Should().BeNull("já tem atendimento");
    }

    // ------------------------------------------------------------ 3. a mesma senha em duas sessões do dia

    [Fact]
    public async Task A_mesma_senha_nas_duas_sessoes_do_mesmo_dia_e_recusada_e_em_outro_dia_passa()
    {
        var paciente = await PacienteAsync();
        var atendimentos = new AtendimentoService(_repo);
        var dia = DateOnly.FromDateTime(Manha);
        var manha = await atendimentos.LancarAsync(paciente, dia, ModalidadeAtendimento.AcupunturaSimples);
        ResultadoLancamento tarde;
        using (RepeticaoDoAtendimento.Confirmar())
            tarde = await atendimentos.LancarAsync(paciente, dia, ModalidadeAtendimento.AcupunturaSimples);
        var outroDia = await atendimentos.LancarAsync(paciente, dia.AddDays(7), ModalidadeAtendimento.AcupunturaSimples);
        var faturamento = new FaturamentoService(_repo);

        await faturamento.DarBaixaAsync(manha.Atendimento.Codigos.First().Id, dia, "123456789", "sec", null);

        var acao = () => faturamento.DarBaixaAsync(tarde.Atendimento.Codigos.First().Id, dia, "123456789", "sec", null);
        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage("*outra sessão*Cada sessão tem a sua senha*");
        (await _db.Codigos.AsNoTracking().SingleAsync(c => c.Id == tarde.Atendimento.Codigos.First().Id)).DataBaixa.Should().BeNull();

        // Em outro dia é aviso (a baixa avisa antes), não recusa.
        await faturamento.DarBaixaAsync(outroDia.Atendimento.Codigos.First().Id, dia.AddDays(7), "123456789", "sec", null);
    }

    // ------------------------------------------------------------ 2. evolução sem atendimento vira pendência

    [Fact]
    public async Task Horario_com_evolucao_e_sem_atendimento_aparece_no_sino_dizendo_que_o_paciente_veio()
    {
        var paciente = await PacienteAsync();
        var ontem = new Agendamento
        {
            PacienteId = paciente, ProfissionalId = _prof, DataHora = Manha,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        };
        _db.Agendamentos.Add(ontem);
        await _db.SaveChangesAsync();
        _db.Evolucoes.Add(new Evolucao
        {
            PacienteId = paciente, AgendamentoId = ontem.Id, ProfissionalId = _prof,
            Data = DateOnly.FromDateTime(Manha), CriadoEm = Manha.AddMinutes(40)
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var servico = new ConclusaoAutomaticaService(_db, _repo, new(_repo, new(_repo)), new(_repo));
        var aviso = Assert.Single(await servico.SemChegadaAsync(Manha.AddDays(1)));

        aviso.DeDiasAnteriores.Should().BeTrue();
        aviso.ComEvolucao.Should().Be(1);
        aviso.Frase.Should().Contain("já tem evolução").And.Contain("registre a chegada");
        (await _db.Atendimentos.CountAsync()).Should().Be(0, "a evolução sozinha não gera guia (decisão do dono)");
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
