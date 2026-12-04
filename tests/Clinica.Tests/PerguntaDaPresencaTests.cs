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
/// A PERGUNTA DA PRESENÇA (dez/2026): "o paciente esteve na clínica?" — o que entra na fila, quando o
/// posto consulta e o que cada resposta faz. O cartão da moldura só desenha o que isto decide.
/// </summary>
public sealed class PerguntaDaPresencaTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly ConciliacaoAgendaService _conciliacao;

    // Sábado, 05/12/2026, 16h: o dia seguinte ao início da regra.
    private static readonly DateTime Agora = new(2026, 12, 5, 16, 0, 0);

    public PerguntaDaPresencaTests()
    {
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
        _conciliacao = new ConciliacaoAgendaService(_repo);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private async Task<Agendamento> HorarioAsync(string nome, DateTime quando, Action<Agendamento>? ajuste = null)
    {
        var p = new Paciente { Nome = nome, Telefone = "(22) 90000-0000" };
        _db.Pacientes.Add(p);
        var a = new Agendamento { Paciente = p, DataHora = quando, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples };
        ajuste?.Invoke(a);
        _db.Agendamentos.Add(a);
        await _db.SaveChangesAsync();
        return a;
    }

    [Fact]
    public async Task A_fila_traz_so_o_que_passou_ha_duas_horas_sem_chegada_e_de_hoje_em_diante()
    {
        var ontem = await HorarioAsync("Ontem Exemplo", new DateTime(2026, 12, 4, 9, 0, 0));
        var vencido = await HorarioAsync("Vencido Exemplo", Agora.AddHours(-2).AddMinutes(-1));
        await HorarioAsync("Recente Exemplo", Agora.AddHours(-1));                     // ainda pode estar em sessão
        await HorarioAsync("Futuro Exemplo", Agora.AddHours(3));
        await HorarioAsync("Antigo Exemplo", new DateTime(2026, 12, 3, 9, 0, 0));      // antes do início da regra
        await HorarioAsync("Chegou Exemplo", Agora.AddHours(-5), a => a.ChegadaEm = Agora.AddHours(-5)); // esteve
        await HorarioAsync("Iniciado Exemplo", Agora.AddHours(-4), a => a.InicioAtendimentoEm = Agora.AddHours(-4));
        await HorarioAsync("Faltou Exemplo", Agora.AddHours(-6), a => a.Status = StatusAgendamento.Faltou);
        _db.ChangeTracker.Clear();

        var fila = await _conciliacao.LevantarDaPresencaAsync(Agora);

        fila.Parados.Select(p => p.AgendamentoId).Should().Equal(ontem.Id, vencido.Id);
        fila.Orfaos.Should().BeEmpty("órfão não é pergunta de presença");
    }

    [Fact]
    public async Task Esteve_registra_a_chegada_com_o_motivo_na_trilha_e_Faltou_marca_a_falta_e_os_dois_saem_da_fila()
    {
        var esteve = await HorarioAsync("Esteve Exemplo", new DateTime(2026, 12, 4, 9, 0, 0));
        var faltou = await HorarioAsync("Faltou Exemplo", new DateTime(2026, 12, 4, 10, 0, 0));
        _db.ChangeTracker.Clear();

        // Horário de OUTRO dia: o motivo da pergunta é o que deixa a chegada entrar mesmo com a chave ligada.
        await _agenda.RegistrarChegadaAsync(esteve.Id, "sec", quando: Agora, motivo: PerguntaDaPresenca.MotivoDaChegada);
        await _agenda.MarcarFaltaAsync(faltou.Id, "sec");
        _db.ChangeTracker.Clear();

        (await _conciliacao.LevantarDaPresencaAsync(Agora)).Parados.Should().BeEmpty();
        (await _db.Agendamentos.SingleAsync(a => a.Id == esteve.Id)).ChegadaEm.Should().Be(Agora);
        (await _db.Agendamentos.SingleAsync(a => a.Id == faltou.Id)).Status.Should().Be(StatusAgendamento.Faltou);
        (await _db.Auditoria.Where(l => l.Acao == "FilaChegada").Select(l => l.Detalhe).SingleAsync())
            .Should().Contain(PerguntaDaPresenca.MotivoDaChegada);
    }

    [Fact]
    public void Antes_do_inicio_da_regra_nao_ha_janela()
        => PerguntaDaPresenca.Venceu(new DateTime(2026, 12, 4, 8, 0, 0), new DateTime(2026, 12, 4, 9, 59, 0)).Should().BeFalse();

    [Fact]
    public void O_posto_consulta_de_cinco_em_cinco_minutos_e_fica_quieto_trinta_depois_de_fechado()
    {
        PerguntaDaPresenca.DeveConsultar(null, null, Agora).Should().BeTrue("entrou no sistema: pergunta");
        PerguntaDaPresenca.DeveConsultar(Agora.AddMinutes(-4), null, Agora).Should().BeFalse();
        PerguntaDaPresenca.DeveConsultar(Agora.AddMinutes(-5), null, Agora).Should().BeTrue();

        var fechou = Agora.AddMinutes(-29);
        PerguntaDaPresenca.DeveConsultar(fechou.AddMinutes(-1), fechou, Agora).Should().BeFalse("fechou há 29 minutos");
        PerguntaDaPresenca.DeveConsultar(fechou.AddMinutes(-1), fechou, Agora.AddMinutes(1)).Should().BeTrue("deu 30 minutos: volta já");
        PerguntaDaPresenca.DeveConsultar(Agora, fechou, Agora.AddMinutes(2)).Should().BeFalse("já consultou depois de reabrir");
    }

    [Fact]
    public void O_cartao_so_aparece_com_pendencia_e_diz_quando_foi_o_horario()
    {
        PerguntaDaPresenca.DeveMostrar(0).Should().BeFalse();
        PerguntaDaPresenca.DeveMostrar(1).Should().BeTrue();
        PerguntaDaPresenca.Resumo(1).Should().Be("1 horário sem resposta");
        PerguntaDaPresenca.Resumo(3).Should().Be("3 horários sem resposta");
        PerguntaDaPresenca.Quando(Agora.AddHours(-3), Agora).Should().Be("Hoje, 13:00");
        PerguntaDaPresenca.Quando(new DateTime(2026, 12, 4, 9, 30, 0), Agora).Should().Be("Ontem, 09:30");
        PerguntaDaPresenca.Quando(new DateTime(2026, 12, 2, 16, 0, 0), Agora).Should().Be("02/12, 16:00");
    }
}
