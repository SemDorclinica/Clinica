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
/// O segundo atendimento IGUAL no mesmo dia é recusado na montagem (dez/2026) — a conferência das
/// GRDs achou dois pacientes com dois atendimentos iguais no mesmo dia, de números seguidos. A
/// pergunta da tela continua; o "sim" dela é o <see cref="RepeticaoDoAtendimento"/>. Dados fictícios.
/// </summary>
public class AtendimentoRepetidoTests : IDisposable
{
    private static readonly DateOnly Dia = new(2026, 10, 5);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public AtendimentoRepetidoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    private AtendimentoService Servico => new(_repo);

    [Fact]
    public async Task O_segundo_igual_no_dia_e_recusado_e_nada_e_gravado()
    {
        var paciente = await PacienteAsync();
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaComEletro);
        var codigosAntes = await _db.Codigos.CountAsync();

        var acao = () => Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaComEletro);

        var erro = (await acao.Should().ThrowAsync<AtendimentoRepetidoException>()).Which;
        erro.Message.Should().Contain("Paciente Exemplo").And.Contain("05/10/2026").And.Contain("guia em dobro");
        erro.Numeros.Should().ContainSingle();
        (await _db.Atendimentos.CountAsync()).Should().Be(1);
        (await _db.Codigos.CountAsync()).Should().Be(codigosAntes);
    }

    [Fact]
    public async Task Confirmado_pela_tela_o_segundo_passa_e_o_escopo_acaba_no_using()
    {
        var paciente = await PacienteAsync();
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);

        using (RepeticaoDoAtendimento.Confirmar())
            await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);

        (await _db.Atendimentos.CountAsync()).Should().Be(2);
        RepeticaoDoAtendimento.Confirmada.Should().BeFalse("o salvo-conduto vale só dentro do using");
        await FluentActions.Awaiting(() => Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples))
            .Should().ThrowAsync<AtendimentoRepetidoException>();
    }

    [Fact]
    public async Task Outra_modalidade_outro_dia_ou_outro_paciente_nao_sao_repeticao()
    {
        var paciente = await PacienteAsync();
        var outro = await PacienteAsync("Outro Exemplo");
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);

        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.BsvApenas);
        await Servico.LancarAsync(paciente, Dia.AddDays(1), ModalidadeAtendimento.AcupunturaSimples);
        await Servico.LancarAsync(outro, Dia, ModalidadeAtendimento.AcupunturaSimples);

        (await _db.Atendimentos.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task Consulta_compara_a_especialidade()
    {
        var paciente = await PacienteAsync();
        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.Consulta, especialidadeConsulta: Especialidade.Psiquiatria);

        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.Consulta, especialidadeConsulta: Especialidade.Geriatria);
        await FluentActions.Awaiting(() => Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.Consulta,
                especialidadeConsulta: Especialidade.Psiquiatria))
            .Should().ThrowAsync<AtendimentoRepetidoException>();
    }

    [Fact]
    public async Task Estornado_ou_sessao_que_caiu_nao_contam()
    {
        var paciente = await PacienteAsync();
        var estornado = await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);
        var a = await _db.Atendimentos.SingleAsync(x => x.Id == estornado.Atendimento.Id);
        a.EstornadoEm = new DateTime(2026, 10, 5, 12, 0, 0);
        await _db.SaveChangesAsync();

        var caiu = await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);
        foreach (var c in await _db.Codigos.Where(c => c.AtendimentoId == caiu.Atendimento.Id).ToListAsync())
        {
            c.Status = StatusCodigo.NaoAplicavel;
            c.ObservacaoPendencia = $"{AtendimentoService.MarcaSuspensao} (falta) em 05/10/2026 — guia suspensa";
        }
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await Servico.LancarAsync(paciente, Dia, ModalidadeAtendimento.AcupunturaSimples);
        (await _db.Atendimentos.CountAsync()).Should().Be(3);
    }

    /// <summary>
    /// Duas sessões DE VERDADE no mesmo dia, cada uma com o seu horário na agenda: a segunda presença não é
    /// repetição. Antes só as duas telas que perguntam passavam; a Fila, a Agenda do dia, a conclusão pelo
    /// médico e a conclusão automática recusavam, e o horário ficava "Agendado" para sempre.
    /// </summary>
    [Fact]
    public async Task Dois_horarios_no_dia_sao_duas_sessoes_e_a_presenca_do_segundo_passa()
    {
        var paciente = await PacienteAsync();
        var agenda = new AgendaService(_repo, Servico);
        var prof = await ProfissionalAsync();
        var manha = await agenda.AgendarAsync(paciente, Dia.ToDateTime(new TimeOnly(9, 0)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        var tarde = await agenda.AgendarAsync(paciente, Dia.ToDateTime(new TimeOnly(15, 0)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);

        await agenda.ConfirmarPresencaAsync(manha.Id);
        await agenda.ConfirmarPresencaAsync(tarde.Id);

        _db.ChangeTracker.Clear();
        (await _db.Atendimentos.CountAsync()).Should().Be(2);
        (await _db.Agendamentos.CountAsync(a => a.Status == StatusAgendamento.Realizado)).Should().Be(2);
        RepeticaoDoAtendimento.DeUmHorario.Should().BeFalse("o escopo do horário acaba com o lançamento");
    }

    /// <summary>
    /// O que a recusa protege continua protegido: a MESMA sessão lançada duas vezes. O avulso do balcão cria
    /// o próprio encaixe — e encaixe de avulso não é "outro horário marcado".
    /// </summary>
    [Fact]
    public async Task Avulso_e_horario_do_mesmo_dia_continuam_sendo_repeticao_nas_duas_ordens()
    {
        var agenda = new AgendaService(_repo, Servico);
        var prof = await ProfissionalAsync();

        // 1) O balcão lançou por fora (avulso, com encaixe); depois alguém confirma a presença do horário marcado.
        var paciente = await PacienteAsync();
        // (O avulso entra ANTES de o horário existir: com o horário em aberto no dia, o balcão o aproveita.)
        await agenda.LancarAvulsoAsync(paciente, Dia.ToDateTime(new TimeOnly(9, 12)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        var horario = await agenda.AgendarAsync(paciente, Dia.ToDateTime(new TimeOnly(9, 0)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        await FluentActions.Awaiting(() => agenda.ConfirmarPresencaAsync(horario.Id))
            .Should().ThrowAsync<AtendimentoRepetidoException>();

        // 2) O horário marcado foi atendido; depois o avulso por cima dele.
        var outro = await PacienteAsync("Outro Exemplo");
        var atendido = await agenda.AgendarAsync(outro, Dia.ToDateTime(new TimeOnly(10, 0)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        await agenda.ConfirmarPresencaAsync(atendido.Id);
        await FluentActions.Awaiting(() => agenda.LancarAvulsoAsync(outro, Dia.ToDateTime(new TimeOnly(10, 12)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof))
            .Should().ThrowAsync<AtendimentoRepetidoException>();
        // E o lançamento sem horário nenhum (a porta do faturamento) também.
        await FluentActions.Awaiting(() => Servico.LancarAsync(outro, Dia, ModalidadeAtendimento.AcupunturaSimples))
            .Should().ThrowAsync<AtendimentoRepetidoException>();
    }

    /// <summary>A sessão que SUBSTITUIU um horário marcado é a sessão dele: o outro horário do dia não é repetição.</summary>
    [Fact]
    public async Task Sessao_que_substituiu_um_horario_marcado_nao_barra_o_outro_horario_do_dia()
    {
        var agenda = new AgendaService(_repo, Servico);
        var prof = await ProfissionalAsync();
        var paciente = await PacienteAsync();
        var avulso = await agenda.LancarAvulsoAsync(paciente, Dia.ToDateTime(new TimeOnly(9, 12)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        var manha = await agenda.AgendarAsync(paciente, Dia.ToDateTime(new TimeOnly(9, 0)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        var tarde = await agenda.AgendarAsync(paciente, Dia.ToDateTime(new TimeOnly(15, 0)), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof);
        // Antes da substituição, o horário da tarde ainda é barrado: a sessão do dia é só o avulso.
        await FluentActions.Awaiting(() => agenda.ConfirmarPresencaAsync(tarde.Id)).Should().ThrowAsync<AtendimentoRepetidoException>();
        _db.ChangeTracker.Clear();
        await agenda.SubstituirPorSessaoAsync(manha.Id, avulso.Lancamento.Atendimento.Id, "recepcao");

        await agenda.ConfirmarPresencaAsync(tarde.Id);

        _db.ChangeTracker.Clear();
        (await _db.Atendimentos.CountAsync()).Should().Be(2);
    }

    private async Task<int> ProfissionalAsync()
    {
        var p = new Profissional { Nome = "Dra. Exemplo", Ativo = true };
        _db.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<int> PacienteAsync(string nome = "Paciente Exemplo")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino };
        _db.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
