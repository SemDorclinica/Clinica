using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O aviso de VENCIDO na agenda (dez/2026 — o dono: "a secretária está falando que não está
/// enxergando"). O que estes testes fixam é a REGRA — consulta vencida ou para vencer —, que o
/// selo neon fica fora do teto de três e tira o vermelho antigo da mesma cobrança, que a falha de
/// leitura DIZ que não conferiu em vez de sumir com o aviso, e que a guia não acende mais nada
/// (21/12/2026, o dono: "Guia não é baseamento para nada"). Dados todos fictícios.
/// </summary>
public class AvisosDeVencidoTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 8);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public AvisosDeVencidoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    // ===================== a regra, sem banco =====================

    private static Agendamento Horario(int id, int pacienteId, DateOnly dia,
        StatusAgendamento status = StatusAgendamento.Agendado)
        => new()
        {
            Id = id, PacienteId = pacienteId, DataHora = dia.ToDateTime(new TimeOnly(9, 0)), DuracaoMinutos = 30,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = status
        };

    private static StatusConsultaPaciente Consulta(int pacienteId, bool vencida, int diasParaVencer, DateOnly vencimento)
        => new(pacienteId, "Paciente Fictício", Convenio.UnimedIntercambio, UsaConsulta: true,
            UltimaEmissao: vencimento.AddDays(-22), Vencimento: vencimento, DiasParaVencer: diasParaVencer,
            Vencida: vencida, PrecisaRenovar: true, Urgencia: vencida ? NivelUrgencia.Vermelho : NivelUrgencia.Amarelo);

    [Fact]
    public void Consulta_vencida_e_neon_cheio_e_a_que_vence_em_breve_e_o_suave()
    {
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [1] = Consulta(7, vencida: true, diasParaVencer: -6, vencimento: new DateOnly(2026, 12, 2)),
            [2] = Consulta(8, vencida: false, diasParaVencer: 3, vencimento: new DateOnly(2026, 12, 11))
        };

        var v = AvisosDeVencido.Montar([Horario(1, 7, Hoje), Horario(2, 8, Hoje)], consultas);

        var vencida = AvisosDeVencido.Selos(v.Do(1)).Should().ContainSingle().Subject;
        vencida.Texto.Should().Be("Consulta vencida · venceu 02/12");
        vencida.Tom.Should().Be("vencido");
        var breve = AvisosDeVencido.Selos(v.Do(2)).Should().ContainSingle().Subject;
        breve.Texto.Should().Be("Consulta vence em 3 dias");
        breve.Tom.Should().Be("breve");
        v.ConsultasVencidas.Should().Be(1);
        v.VencemEmBreve.Should().Be(1);
        v.HorariosVencidos.Should().Be(1);
    }

    [Fact]
    public void Falha_de_leitura_DIZ_que_nao_conferiu_em_vez_de_sumir()
    {
        var semNada = AvisosDeVencido.Montar([Horario(1, 7, Hoje)], consultas: null);
        var tudoLido = AvisosDeVencido.Montar([Horario(1, 7, Hoje)], new Dictionary<int, StatusConsultaPaciente>());

        semNada.NaoVerificado.Should().Be("Não foi possível conferir as consultas vencidas agora. Atualize em instantes.");
        tudoLido.NaoVerificado.Should().BeNull();
    }

    [Fact]
    public void Frase_do_resumo_conta_as_consultas_vencidas_e_as_que_vencem()
    {
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [1] = Consulta(7, vencida: false, diasParaVencer: 2, vencimento: Hoje.AddDays(2)),
            [2] = Consulta(8, vencida: false, diasParaVencer: 3, vencimento: Hoje.AddDays(3)),
            [3] = Consulta(8, vencida: false, diasParaVencer: 3, vencimento: Hoje.AddDays(3)),   // o mesmo paciente, 2º horário
            [4] = Consulta(9, vencida: true, diasParaVencer: -1, vencimento: Hoje.AddDays(-1))
        };
        var v = AvisosDeVencido.Montar(
            [Horario(1, 7, Hoje), Horario(2, 8, Hoje), Horario(3, 8, Hoje), Horario(4, 9, Hoje)], consultas);

        v.VencemEmBreve.Should().Be(3);            // o chip: horários 1, 2 e 3
        v.HorariosVencidos.Should().Be(1);
        v.ConsultasVencemEmBreve.Should().Be(2);   // a frase: pacientes 7 e 8
        AvisosDeVencido.FraseDoResumo(v, "hoje")
            .Should().Be("1 horário com vencido hoje: 1 consulta vencida · 2 consultas vencem em breve");
        AvisosDeVencido.FraseDoResumo(VencidosDosHorarios.Nenhum, "hoje").Should().BeNull();
    }

    [Theory]
    [InlineData("10", 10)]
    [InlineData(" 1 ", 1)]
    [InlineData("365", 365)]
    [InlineData("0", null)]
    [InlineData("366", null)]
    [InlineData("dez", null)]
    [InlineData(null, null)]
    public void Prazo_antigo_da_tela_do_Faturamento_vai_de_1_a_365(string? texto, int? esperado)
    {
        AvisosDeVencido.LerPrazo(texto, out var erro).Should().Be(esperado);
        (erro is null).Should().Be(esperado is not null);
    }

    // ===================== a Agenda do dia =====================

    [Fact]
    public void Na_agenda_do_dia_o_neon_fica_fora_do_teto_e_tira_o_selo_vermelho_da_mesma_consulta()
    {
        var paciente = new Paciente { Id = 7, Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio };
        var horario = Horario(1, 7, Hoje);
        horario.Paciente = paciente;
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [1] = Consulta(7, vencida: true, diasParaVencer: -6, vencimento: new DateOnly(2026, 12, 2))
        };
        var dados = DadosDaAgendaDoDia.Vazio(Hoje) with
        {
            Horarios = [horario],
            Consultas = consultas,
            Vencidos = AvisosDeVencido.Montar([horario], consultas)
        };

        var linha = AgendaDoDiaNaTela.Montar(dados, Hoje.ToDateTime(new TimeOnly(8, 0))).Should().ContainSingle().Subject;

        linha.Vencido.Should().BeTrue();
        linha.SelosDeVencido.Should().ContainSingle().Which.Texto.Should().Be("Consulta vencida · venceu 02/12");
        // O selo vermelho da fila sairia em duplicata — ele deixa a fila.
        linha.Selos.Should().NotContain(s => s.Texto.StartsWith("Consulta"));
    }

    [Fact]
    public void So_vencidos_recorta_a_lista_e_o_chip_conta_antes_do_clique()
    {
        var p1 = new Paciente { Id = 7, Nome = "Ana Fictícia", Convenio = Convenio.UnimedIntercambio };
        var p2 = new Paciente { Id = 8, Nome = "Bruno Fictício", Convenio = Convenio.UnimedIntercambio };
        var h1 = Horario(1, 7, Hoje); h1.Paciente = p1;
        var h2 = Horario(2, 8, Hoje); h2.Paciente = p2;
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [1] = Consulta(7, vencida: true, diasParaVencer: -6, vencimento: new DateOnly(2026, 12, 2))
        };
        var dados = DadosDaAgendaDoDia.Vazio(Hoje) with
        {
            Horarios = [h1, h2],
            Vencidos = AvisosDeVencido.Montar([h1, h2], consultas)
        };
        var linhas = AgendaDoDiaNaTela.Montar(dados, Hoje.ToDateTime(new TimeOnly(8, 0)));

        var todos = AgendaDoDiaNaTela.Recortar(linhas, new FiltroAgendaDoDia());
        var soVencidos = AgendaDoDiaNaTela.Recortar(linhas, new FiltroAgendaDoDia(SoVencidos: true));

        todos.Vencidos.Should().Be(1);
        todos.Visiveis.Should().HaveCount(2);
        soVencidos.Visiveis.Should().ContainSingle().Which.Paciente.Should().Be("Ana Fictícia");
        soVencidos.Vencidos.Should().Be(1);
        new FiltroAgendaDoDia(SoVencidos: true).TemFiltros.Should().BeTrue();
    }

    // ===================== a leitura, contra o banco =====================

    [Fact]
    public async Task A_leitura_nao_acende_aviso_por_guia_pendente()
    {
        // Um 2º código pendente há 30 dias: até 21/12/2026 era o neon "Guia vencida". Agora não é nada.
        var p = new Paciente { Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var at = new Atendimento { PacienteId = p.Id, Data = Hoje.AddDays(-31), Modalidade = ModalidadeAtendimento.AcupunturaSimples };
        at.Codigos.Add(new CodigoFaturamento { Ordem = OrdemCodigo.Segundo, DataPrevistaFaturamento = Hoje.AddDays(-30) });
        _db.Atendimentos.Add(at);
        var h = new Agendamento
        {
            PacienteId = p.Id, Paciente = p, DataHora = Hoje.ToDateTime(new TimeOnly(10, 0)), DuracaoMinutos = 30,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = StatusAgendamento.Agendado
        };
        _db.Agendamentos.Add(h);
        await _db.SaveChangesAsync();

        var v = await new LeituraDeVencidos(new ConsultaService(_repo)).NosHorariosAsync([h]);

        v.Do(h.Id).Should().BeNull();
        v.NaoVerificado.Should().BeNull();
    }
}
