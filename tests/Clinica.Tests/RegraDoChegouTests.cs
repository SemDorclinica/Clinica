using Clinica.Application.Modelos;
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
/// A regra do "Chegou" (dez/2026): com a chave ligada o balcão não pula de Agendado para Realizado; o
/// profissional nunca é barrado e a chegada que ele carimba fica marcada (e não mede espera); chegada de
/// outro dia e falta/cancelamento de quem já chegou pedem motivo. Com a chave desligada, nada é recusado.
/// Dados fictícios.
/// </summary>
public class RegraDoChegouTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;
    private readonly AgendaService _agenda;
    private readonly FechamentoSessaoService _fechamento;
    private readonly int _prof;

    public RegraDoChegouTests()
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
        _parametros = new ParametrosService(_repo);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo), _parametros);
        _fechamento = new FechamentoSessaoService(_repo, _agenda, new PacoteService(_repo), new EstoqueService(_repo),
            new FinanceiroService(_repo));
    }

    private async Task<Agendamento> MarcarAsync(DateTime quando)
    {
        var p = new Paciente { Nome = "Paciente Exemplo", Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return await _agenda.AgendarAsync(p.Id, quando, ModalidadeAtendimento.AcupunturaSimples, null,
            profissionalId: _prof, operador: "recepcao");
    }

    private static DateTime Hoje(int hora) => DateTime.Now.Date.AddHours(hora);
    private static DateTime Ontem(int hora) => DateTime.Now.Date.AddDays(-1).AddHours(hora);

    private Task<List<EventoAuditoria>> TrilhaAsync(string acao)
        => _db.Auditoria.AsNoTracking().Where(e => e.Acao == acao).ToListAsync();

    // ------------------------------------------------------------ o balcão

    [Fact]
    public async Task Com_a_chave_desligada_o_balcao_conclui_como_sempre()
    {
        var ag = await MarcarAsync(Hoje(9));

        (await _agenda.ChegadaQueFaltaAsync(ag.Id)).Should().Be(RegraDaChegada.Falta.Nada);
        await _fechamento.RegistrarAtendimentoAsync(ag.Id, "recepcao");

        (await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id)).Status.Should().Be(StatusAgendamento.Realizado);
    }

    [Fact]
    public async Task Com_a_chave_ligada_o_balcao_nao_pula_de_agendado_para_realizado()
    {
        await _parametros.DefinirChegadaObrigatoriaAsync(true);
        var ag = await MarcarAsync(Hoje(9));

        (await _agenda.ChegadaQueFaltaAsync(ag.Id)).Should().Be(RegraDaChegada.Falta.ChegadaDeHoje);
        var recusa = await FluentActions.Awaiting(() => _fechamento.RegistrarAtendimentoAsync(ag.Id, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>();
        recusa.Which.Message.Should().Contain("Chegou");
        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id)).Status.Should().Be(StatusAgendamento.Agendado);
        (await _db.Atendimentos.CountAsync()).Should().Be(0, "a recusa vem antes de qualquer guia");

        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao");
        await _fechamento.RegistrarAtendimentoAsync(ag.Id, "recepcao");

        var depois = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id);
        depois.Status.Should().Be(StatusAgendamento.Realizado);
        depois.ChegadaSemRecepcao.Should().BeFalse("foi o balcão quem registrou");
    }

    [Fact]
    public async Task Chegada_de_outro_dia_pede_motivo_e_ele_vai_para_a_trilha()
    {
        await _parametros.DefinirChegadaObrigatoriaAsync(true);
        var ag = await MarcarAsync(Ontem(14));

        (await _agenda.ChegadaQueFaltaAsync(ag.Id)).Should().Be(RegraDaChegada.Falta.ChegadaDeOutroDia);
        await FluentActions.Awaiting(() => _agenda.RegistrarChegadaAsync(ag.Id, "recepcao"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*motivo*");

        var antes = DateTime.Now;
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", motivo: "  Balcão sem internet ontem à tarde  ");

        var depois = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id);
        depois.ChegadaEm.Should().BeOnOrAfter(antes, "a hora é a do relógio, nunca a do horário marcado");
        var linha = (await TrilhaAsync("FilaChegada")).Should().ContainSingle().Subject;
        linha.Operador.Should().Be("recepcao");
        linha.Detalhe.Should().Contain("motivo: Balcão sem internet ontem à tarde").And.Contain("registrada em");
        (await _agenda.ChegadaQueFaltaAsync(ag.Id)).Should().Be(RegraDaChegada.Falta.Nada);
    }

    // ------------------------------------------------------------ o profissional

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task O_profissional_nunca_e_barrado_e_a_chegada_que_ele_carimba_fica_marcada(bool chave)
    {
        await _parametros.DefinirChegadaObrigatoriaAsync(chave);
        var ag = await MarcarAsync(Hoje(10));

        await _agenda.IniciarAtendimentoAsync(ag.Id, "dra.exemplo");

        var depois = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id);
        depois.ChegadaEm.Should().NotBeNull();
        depois.ChegadaSemRecepcao.Should().BeTrue();
        depois.EsperaMinutos(DateTime.Now.AddMinutes(30)).Should().BeNull("chegada carimbada na entrada não mede espera");
        var linha = (await TrilhaAsync(RegraDaChegada.AcaoSemRecepcao)).Should().ContainSingle().Subject;
        linha.Operador.Should().Be("dra.exemplo");
        linha.Detalhe.Should().StartWith(ag.DataHora.ToString("dd/MM/yyyy HH:mm"), "é por aí que as Exceções da agenda casam o ato com o horário");
        (await TrilhaAsync("FilaChegada")).Should().BeEmpty("não é a chegada do balcão");
        // E o balcão conclui em seguida: quem entrou na sala não precisa de um segundo clique.
        await _fechamento.RegistrarAtendimentoAsync(ag.Id, "recepcao");
    }

    [Fact]
    public async Task Quem_ja_tinha_a_chegada_do_balcao_nao_ganha_a_marca_ao_entrar_na_sala()
    {
        var ag = await MarcarAsync(Hoje(11));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", DateTime.Now.AddMinutes(-12));

        await _agenda.IniciarAtendimentoAsync(ag.Id, "dra.exemplo");

        var depois = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id);
        depois.ChegadaSemRecepcao.Should().BeFalse();
        depois.EsperaMinutos(DateTime.Now).Should().BeGreaterThanOrEqualTo(11);
        (await TrilhaAsync(RegraDaChegada.AcaoSemRecepcao)).Should().BeEmpty();
    }

    // ------------------------------------------------------------ depois do Chegou

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Quem_ja_chegou_nao_vira_falta_nem_cancelado_sem_motivo(bool falta)
    {
        await _parametros.DefinirChegadaObrigatoriaAsync(true);
        var ag = await MarcarAsync(Hoje(15));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao");
        (await _agenda.MotivoObrigatorioAoDesmarcarAsync(ag.Id)).Should().BeTrue();

        Func<string?, Task> desmarcar = motivo => falta
            ? _agenda.MarcarFaltaAsync(ag.Id, "recepcao", motivo: motivo)
            : _agenda.CancelarAsync(ag.Id, "recepcao", motivo: motivo);

        await FluentActions.Awaiting(() => desmarcar(" ")).Should().ThrowAsync<InvalidOperationException>().WithMessage("*motivo*");
        _db.ChangeTracker.Clear();
        (await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id)).Status.Should().Be(StatusAgendamento.Agendado);

        await desmarcar("Desistiu na sala de espera");

        var depois = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == ag.Id);
        depois.Status.Should().Be(falta ? StatusAgendamento.Faltou : StatusAgendamento.Cancelado);
        depois.ChegadaEm.Should().NotBeNull("a chegada é fato: o desfecho não a apaga");
        (await TrilhaAsync(falta ? "AgendamentoFalta" : "AgendamentoCancelado")).Should().ContainSingle()
            .Which.Detalhe.Should().Contain("motivo: Desistiu na sala de espera");
    }

    [Fact]
    public async Task Sem_chegada_ou_com_a_chave_desligada_falta_e_cancelamento_nao_pedem_motivo()
    {
        var chegou = await MarcarAsync(Hoje(16));
        await _agenda.RegistrarChegadaAsync(chegou.Id, "recepcao");
        (await _agenda.MotivoObrigatorioAoDesmarcarAsync(chegou.Id)).Should().BeFalse("chave desligada");
        await _agenda.MarcarFaltaAsync(chegou.Id, "recepcao");

        await _parametros.DefinirChegadaObrigatoriaAsync(true);
        var naoVeio = await MarcarAsync(Hoje(17));
        (await _agenda.MotivoObrigatorioAoDesmarcarAsync(naoVeio.Id)).Should().BeFalse("quem não chegou falta sem explicação");
        await _agenda.MarcarFaltaAsync(naoVeio.Id, "recepcao");
        await _agenda.CancelarAsync((await MarcarAsync(Hoje(18))).Id, "recepcao");
    }

    // ------------------------------------------------------------ a regra pura

    [Fact]
    public void A_regra_diz_o_que_falta_e_escreve_as_recusas()
    {
        var agora = new DateTime(2026, 12, 3, 18, 0, 0);
        RegraDaChegada.OQueFalta(true, StatusAgendamento.Agendado, null, null, agora.AddHours(-9), agora).Should().Be(RegraDaChegada.Falta.ChegadaDeHoje);
        RegraDaChegada.OQueFalta(true, StatusAgendamento.Agendado, null, null, agora.AddDays(-2), agora).Should().Be(RegraDaChegada.Falta.ChegadaDeOutroDia);
        RegraDaChegada.OQueFalta(true, StatusAgendamento.Agendado, null, agora, agora, agora).Should().Be(RegraDaChegada.Falta.Nada, "entrou na sala");
        RegraDaChegada.OQueFalta(true, StatusAgendamento.Realizado, null, null, agora, agora).Should().Be(RegraDaChegada.Falta.Nada);
        RegraDaChegada.OQueFalta(false, StatusAgendamento.Agendado, null, null, agora, agora).Should().Be(RegraDaChegada.Falta.Nada);

        RegraDaChegada.RecusaDeConcluirSemChegada(agora.AddDays(-2), agora).Should().Contain("01/12/2026").And.Contain("motivo");
        RegraDaChegada.RecusaSemMotivo(StatusAgendamento.Faltou, agora.AddHours(-4)).Should().Contain("14:00").And.Contain("da falta");
        RegraDaChegada.Motivo("   ").Should().BeNull();
        RegraDaChegada.Motivo(" veio ").Should().Be("veio");
        FluentActions.Invoking(() => RegraDaChegada.Motivo(new string('x', 501))).Should().Throw<InvalidOperationException>();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
