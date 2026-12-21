using Clinica.Application.Abstracoes;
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

/// <summary>A ocupação por sala (Indicadores): a conta pura e a leitura real contra o SQLite.</summary>
public class OcupacaoDasSalasTests : IDisposable
{
    private const int Jornada = 480;
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;

    public OcupacaoDasSalasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private static Sala Sala(int id, string nome, int capacidade = 1) => new() { Id = id, Nome = nome, Capacidade = capacidade };

    private static int _proximoId;

    private static Agendamento Horario(int? salaId, DateOnly dia, int hora = 9, StatusAgendamento status = StatusAgendamento.Realizado, int pacienteId = 1) =>
        new()
        {
            Id = ++_proximoId, SalaId = salaId, DataHora = dia.ToDateTime(new TimeOnly(hora, 0)), Status = status,
            DuracaoMinutos = 30, PacienteId = pacienteId, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
            ModalidadeCodigo = "Acupuntura"
        };

    [Fact]
    public void A_base_e_dias_com_agenda_vezes_jornada_vezes_capacidade()
    {
        var dia1 = new DateOnly(2026, 12, 1);
        var dia2 = new DateOnly(2026, 12, 2);
        var horarios = new List<Agendamento>
        {
            Horario(1, dia1, 9), Horario(1, dia1, 10), Horario(1, dia2, 9)
        };

        var o = OcupacaoDasSalasNaTela.Montar(horarios, [Sala(1, "Sala 1")], Jornada);

        var linha = o.Salas.Should().ContainSingle().Subject;
        linha.DiasComAgenda.Should().Be(2);
        linha.MinutosOcupados.Should().Be(90);
        linha.MinutosDisponiveis.Should().Be(2 * Jornada);
        linha.Ocupacao.Should().BeApproximately(90.0 / (2 * Jornada), 1e-9);
    }

    [Fact]
    public void Sala_com_capacidade_dupla_tem_o_dobro_da_base()
    {
        var horarios = new List<Agendamento> { Horario(1, new DateOnly(2026, 12, 1)) };

        var linha = OcupacaoDasSalasNaTela.Montar(horarios, [Sala(1, "Sala 1", capacidade: 2)], Jornada).Salas.Single();

        linha.Capacidade.Should().Be(2);
        linha.MinutosDisponiveis.Should().Be(2 * Jornada);
    }

    [Fact]
    public void Horario_sem_sala_fica_de_fora_e_e_contado_a_parte()
    {
        var horarios = new List<Agendamento>
        {
            Horario(1, new DateOnly(2026, 12, 1)),
            Horario(null, new DateOnly(2026, 12, 1), 11)
        };

        var o = OcupacaoDasSalasNaTela.Montar(horarios, [Sala(1, "Sala 1")], Jornada);

        o.Salas.Should().ContainSingle();
        o.HorariosSemSala.Should().Be(1);
        OcupacaoDasSalasNaTela.SemSala(o).Should().Contain("1 horário");
    }

    [Fact]
    public void Cancelado_nao_ocupa_e_sala_sem_base_nao_aparece()
    {
        var horarios = new List<Agendamento>
        {
            Horario(2, new DateOnly(2026, 12, 1), status: StatusAgendamento.Cancelado)
        };

        var o = OcupacaoDasSalasNaTela.Montar(horarios, [Sala(2, "Sala 2")], Jornada);

        o.Salas.Should().BeEmpty();
        o.HorariosSemSala.Should().Be(0);
        OcupacaoDasSalasNaTela.SemSala(o).Should().BeNull();
    }

    [Fact]
    public void A_mais_ocupada_vem_primeiro_e_o_percentual_sem_base_e_traco()
    {
        var dia = new DateOnly(2026, 12, 1);
        var horarios = new List<Agendamento>
        {
            Horario(1, dia, 9), Horario(1, dia, 10), Horario(1, dia, 11), Horario(1, dia, 12),
            Horario(2, dia, 9)
        };

        var o = OcupacaoDasSalasNaTela.Montar(horarios, [Sala(1, "Sala Norte"), Sala(2, "Sala Sul")], Jornada);

        o.Salas.Select(s => s.Nome).Should().Equal("Sala Norte", "Sala Sul");
        OcupacaoDasSalasNaTela.Percentual(null).Should().Be("—");
    }

    [Fact]
    public async Task A_leitura_real_separa_as_salas_pelo_banco()
    {
        var repo = new ClinicaRepositorio(_db);
        var paciente = new Paciente { Nome = "Paciente Teste", Convenio = Convenio.UnimedIntercambio, ConvenioCodigo = "UnimedIntercambio" };
        var sala = new Sala { Nome = "Sala Teste", Capacidade = 1 };
        _db.AddRange(paciente, sala);
        _db.SaveChanges();
        var dia = new DateOnly(2026, 12, 1);
        _db.Agendamentos.Add(Horario(sala.Id, dia, pacienteId: paciente.Id));
        _db.Agendamentos.Add(Horario(null, dia, 10, pacienteId: paciente.Id));
        _db.SaveChanges();

        var servico = new IndicadoresService(repo, new ParametrosService(repo));
        var o = await servico.OcupacaoDasSalasAsync(dia, dia);

        o.Salas.Should().ContainSingle(s => s.Nome == "Sala Teste" && s.MinutosOcupados == 30);
        o.HorariosSemSala.Should().Be(1);
    }
}
