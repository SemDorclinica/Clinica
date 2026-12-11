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
/// enxergando"). O que estes testes fixam é a REGRA — guia pendente há MAIS que o prazo de
/// Parâmetros (padrão 10), consulta vencida ou para vencer —, onde ela acende (horário vivo, de hoje
/// em diante), que o selo neon fica fora do teto de três e tira o vermelho antigo da mesma
/// cobrança, e que a falha de leitura DIZ que não conferiu em vez de sumir com o aviso.
/// Dados todos fictícios.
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

    private static PendenciaCodigo Guia(int pacienteId, DateOnly prevista, int codigoId = 1)
        => new(codigoId, pacienteId, "Paciente Fictício", Convenio.UnimedIntercambio, default, OrdemCodigo.Segundo,
            prevista, default, Hoje.DayNumber - prevista.DayNumber, NivelUrgencia.Vermelho, null);

    private static StatusConsultaPaciente Consulta(int pacienteId, bool vencida, int diasParaVencer, DateOnly vencimento)
        => new(pacienteId, "Paciente Fictício", Convenio.UnimedIntercambio, UsaConsulta: true,
            UltimaEmissao: vencimento.AddDays(-22), Vencimento: vencimento, DiasParaVencer: diasParaVencer,
            Vencida: vencida, PrecisaRenovar: true, Urgencia: vencida ? NivelUrgencia.Vermelho : NivelUrgencia.Amarelo);

    [Theory]
    [InlineData(10, false)] // no 10º dia ainda está dentro do prazo
    [InlineData(11, true)]  // o 11º é o primeiro vencido
    [InlineData(0, false)]
    public void Guia_vence_com_MAIS_que_o_prazo(int diasEmAtraso, bool vencida)
        => AvisosDeVencido.GuiaVencida(diasEmAtraso, AvisosDeVencido.DiasGuiaVencidaPadrao).Should().Be(vencida);

    [Fact]
    public void O_padrao_e_10_dias_o_numero_que_o_dono_confirmou()
        => AvisosDeVencido.DiasGuiaVencidaPadrao.Should().Be(10);

    [Fact]
    public void Conta_as_guias_vencidas_do_paciente_e_o_maior_atraso_ate_HOJE()
    {
        var horario = Horario(1, 7, Hoje);
        // A referência da pendência pode ser outro dia: o atraso é recontado até hoje pela data prevista.
        var pendencias = new[]
        {
            Guia(7, Hoje.AddDays(-23), 1),
            Guia(7, Hoje.AddDays(-12), 2),
            Guia(7, Hoje.AddDays(-5), 3) // pendente, mas dentro do prazo
        };

        var v = AvisosDeVencido.Montar([horario], pendencias, new Dictionary<int, StatusConsultaPaciente>(), 10, Hoje);

        var aviso = v.Do(1)!;
        aviso.GuiasVencidas.Should().Be(2);
        aviso.DiasDaGuiaMaisAtrasada.Should().Be(23);
        AvisosDeVencido.Selos(aviso, 10).Should().ContainSingle()
            .Which.Should().Be(new SeloDeVencido("2 guias vencidas · 23 dias", true,
                "2 guias pendentes de baixa há 23 dias (o prazo é de 10) — peça o documento ao paciente no próximo contato."));
    }

    [Fact]
    public void O_prazo_de_Parametros_muda_quando_a_guia_vence()
    {
        var pendencias = new[] { Guia(7, Hoje.AddDays(-15)) };

        AvisosDeVencido.Montar([Horario(1, 7, Hoje)], pendencias, null, 10, Hoje).Do(1).Should().NotBeNull();
        AvisosDeVencido.Montar([Horario(1, 7, Hoje)], pendencias, null, 20, Hoje).Do(1).Should().BeNull();
    }

    [Theory]
    [InlineData(StatusAgendamento.Cancelado)]
    [InlineData(StatusAgendamento.Faltou)]
    public void Guia_nao_acende_em_horario_fora_da_fila(StatusAgendamento status)
    {
        var v = AvisosDeVencido.Montar([Horario(1, 7, Hoje, status)], [Guia(7, Hoje.AddDays(-30))], null, 10, Hoje);

        v.Do(1).Should().BeNull();
    }

    [Fact]
    public void Guia_nao_acende_em_horario_que_ja_passou_e_acende_nos_proximos()
    {
        var ontem = Horario(1, 7, Hoje.AddDays(-1));
        var amanha = Horario(2, 7, Hoje.AddDays(1));

        var v = AvisosDeVencido.Montar([ontem, amanha], [Guia(7, Hoje.AddDays(-30))], null, 10, Hoje);

        v.Do(1).Should().BeNull();
        v.Do(2)!.GuiaVencida.Should().BeTrue();
        // A guia é do PACIENTE: dois horários dele contam um paciente.
        v.PacientesComGuiaVencida.Should().Be(1);
    }

    [Fact]
    public void Consulta_vencida_e_neon_cheio_e_a_que_vence_em_breve_e_o_suave()
    {
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [1] = Consulta(7, vencida: true, diasParaVencer: -6, vencimento: new DateOnly(2026, 12, 2)),
            [2] = Consulta(8, vencida: false, diasParaVencer: 3, vencimento: new DateOnly(2026, 12, 11))
        };

        var v = AvisosDeVencido.Montar([Horario(1, 7, Hoje), Horario(2, 8, Hoje)], [], consultas, 10, Hoje);

        var vencida = AvisosDeVencido.Selos(v.Do(1), 10).Should().ContainSingle().Subject;
        vencida.Texto.Should().Be("Consulta vencida · venceu 02/12");
        vencida.Tom.Should().Be("vencido");
        var breve = AvisosDeVencido.Selos(v.Do(2), 10).Should().ContainSingle().Subject;
        breve.Texto.Should().Be("Consulta vence em 3 dias");
        breve.Tom.Should().Be("breve");
        v.ConsultasVencidas.Should().Be(1);
        v.VencemEmBreve.Should().Be(1);
        v.HorariosVencidos.Should().Be(1);
    }

    [Fact]
    public void Falha_de_leitura_DIZ_que_nao_conferiu_em_vez_de_sumir()
    {
        var semGuias = AvisosDeVencido.Montar([Horario(1, 7, Hoje)], pendencias: null, new Dictionary<int, StatusConsultaPaciente>(), 10, Hoje);
        var semNada = AvisosDeVencido.Montar([Horario(1, 7, Hoje)], pendencias: null, consultas: null, 10, Hoje);
        var tudoLido = AvisosDeVencido.Montar([Horario(1, 7, Hoje)], [], new Dictionary<int, StatusConsultaPaciente>(), 10, Hoje);

        semGuias.NaoVerificado.Should().Be("Não foi possível conferir as guias vencidas agora — atualize em instantes.");
        semNada.NaoVerificado.Should().Be("Não foi possível conferir guias e consultas vencidas agora — atualize em instantes.");
        tudoLido.NaoVerificado.Should().BeNull();
    }

    [Fact]
    public void Frase_do_resumo_conta_pacientes_com_guia_e_consultas()
    {
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [3] = Consulta(9, vencida: true, diasParaVencer: -1, vencimento: Hoje.AddDays(-1))
        };
        var v = AvisosDeVencido.Montar(
            [Horario(1, 7, Hoje), Horario(2, 8, Hoje), Horario(3, 9, Hoje)],
            [Guia(7, Hoje.AddDays(-11), 1), Guia(8, Hoje.AddDays(-40), 2)], consultas, 10, Hoje);

        AvisosDeVencido.FraseDoResumo(v, "hoje")
            .Should().Be("3 horários com vencido hoje — 2 pacientes com guia vencida · 1 consulta vencida");
        AvisosDeVencido.FraseDoResumo(VencidosDosHorarios.Nenhum, "hoje").Should().BeNull();
    }

    [Fact]
    public void Frase_conta_a_consulta_que_vence_tambem_de_quem_ja_tem_guia_vencida()
    {
        // Achado da bateria de uso (dez/2026): a tela mostrava 3 "Consulta vence em…" e a frase dizia 2, porque
        // contava só os horários SEM outro vencido (o número do chip, não o das consultas).
        var consultas = new Dictionary<int, StatusConsultaPaciente>
        {
            [1] = Consulta(7, vencida: false, diasParaVencer: 2, vencimento: Hoje.AddDays(2)),
            [2] = Consulta(8, vencida: false, diasParaVencer: 3, vencimento: Hoje.AddDays(3)),
            [3] = Consulta(8, vencida: false, diasParaVencer: 3, vencimento: Hoje.AddDays(3))   // o mesmo paciente, 2º horário
        };
        var v = AvisosDeVencido.Montar(
            [Horario(1, 7, Hoje), Horario(2, 8, Hoje), Horario(3, 8, Hoje)], [Guia(7, Hoje.AddDays(-20))], consultas, 10, Hoje);

        v.VencemEmBreve.Should().Be(2);            // o chip: horários 2 e 3 (o 1 já conta em "Vencidos")
        v.HorariosVencidos.Should().Be(1);
        v.ConsultasVencemEmBreve.Should().Be(2);   // a frase: pacientes 7 e 8
        AvisosDeVencido.FraseDoResumo(v, "hoje")
            .Should().Be("1 horário com vencido hoje — 1 paciente com guia vencida · 2 consultas vencem em breve");
    }

    [Theory]
    [InlineData("10", 10)]
    [InlineData(" 1 ", 1)]
    [InlineData("365", 365)]
    [InlineData("0", null)]
    [InlineData("366", null)]
    [InlineData("dez", null)]
    [InlineData(null, null)]
    public void Prazo_de_Parametros_vai_de_1_a_365(string? texto, int? esperado)
    {
        AvisosDeVencido.LerPrazo(texto, out var erro).Should().Be(esperado);
        (erro is null).Should().Be(esperado is not null);
    }

    // ===================== a Agenda do dia =====================

    [Fact]
    public void Na_agenda_do_dia_o_neon_fica_fora_do_teto_e_tira_o_selo_vermelho_da_mesma_guia()
    {
        var paciente = new Paciente { Id = 7, Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio };
        var horario = Horario(1, 7, Hoje);
        horario.Paciente = paciente;
        var vencidos = AvisosDeVencido.Montar([horario], [Guia(7, Hoje.AddDays(-30))], null, 10, Hoje);
        var dados = DadosDaAgendaDoDia.Vazio(Hoje) with
        {
            Horarios = [horario],
            ComPendencia = new HashSet<int> { 7 },
            Vencidos = vencidos
        };

        var linha = AgendaDoDiaNaTela.Montar(dados, Hoje.ToDateTime(new TimeOnly(8, 0))).Should().ContainSingle().Subject;

        linha.Vencido.Should().BeTrue();
        linha.SelosDeVencido.Should().ContainSingle().Which.Texto.Should().Be("Guia vencida · 30 dias");
        // O "Guia pendente" vermelho sairia em duplicata — ele deixa a fila.
        linha.Selos.Should().NotContain(s => s.Texto == "Guia pendente");
        linha.TemGuiaPendente.Should().BeTrue();
        linha.Detalhe.Should().Contain("Guia pendente de baixa há 30 dias");
    }

    [Fact]
    public void Guia_pendente_dentro_do_prazo_continua_o_selo_de_sempre()
    {
        var paciente = new Paciente { Id = 7, Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio };
        var horario = Horario(1, 7, Hoje);
        horario.Paciente = paciente;
        var dados = DadosDaAgendaDoDia.Vazio(Hoje) with
        {
            Horarios = [horario],
            ComPendencia = new HashSet<int> { 7 },
            Vencidos = AvisosDeVencido.Montar([horario], [Guia(7, Hoje.AddDays(-3))], null, 10, Hoje)
        };

        var linha = AgendaDoDiaNaTela.Montar(dados, Hoje.ToDateTime(new TimeOnly(8, 0))).Single();

        linha.Vencido.Should().BeFalse();
        linha.Selos.Should().Contain(s => s.Texto == "Guia pendente");
    }

    [Fact]
    public void So_vencidos_recorta_a_lista_e_o_chip_conta_antes_do_clique()
    {
        var p1 = new Paciente { Id = 7, Nome = "Ana Fictícia", Convenio = Convenio.UnimedIntercambio };
        var p2 = new Paciente { Id = 8, Nome = "Bruno Fictício", Convenio = Convenio.UnimedIntercambio };
        var h1 = Horario(1, 7, Hoje); h1.Paciente = p1;
        var h2 = Horario(2, 8, Hoje); h2.Paciente = p2;
        var dados = DadosDaAgendaDoDia.Vazio(Hoje) with
        {
            Horarios = [h1, h2],
            Vencidos = AvisosDeVencido.Montar([h1, h2], [Guia(7, Hoje.AddDays(-30))], null, 10, Hoje)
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

    private async Task<Paciente> PacienteComGuiaAsync(DateOnly prevista)
    {
        var p = new Paciente { Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var at = new Atendimento { PacienteId = p.Id, Data = prevista.AddDays(-1), Modalidade = ModalidadeAtendimento.AcupunturaSimples };
        at.Codigos.Add(new CodigoFaturamento { Ordem = OrdemCodigo.Segundo, DataPrevistaFaturamento = prevista });
        _db.Atendimentos.Add(at);
        await _db.SaveChangesAsync();
        return p;
    }

    private async Task<Agendamento> HorarioNoBancoAsync(Paciente p, DateOnly dia)
    {
        var a = new Agendamento
        {
            PacienteId = p.Id, Paciente = p, DataHora = dia.ToDateTime(new TimeOnly(10, 0)), DuracaoMinutos = 30,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = StatusAgendamento.Agendado
        };
        _db.Agendamentos.Add(a);
        await _db.SaveChangesAsync();
        return a;
    }

    private LeituraDeVencidos Leitura(ParametrosService? parametros = null)
        => new(new PendenciaService(_repo, parametros), new ConsultaService(_repo, parametros), parametros);

    [Fact]
    public async Task A_leitura_acende_a_guia_pendente_alem_do_prazo_de_Parametros()
    {
        var atrasado = await PacienteComGuiaAsync(Hoje.AddDays(-15));
        var emDia = await PacienteComGuiaAsync(Hoje.AddDays(-4));
        var h1 = await HorarioNoBancoAsync(atrasado, Hoje);
        var h2 = await HorarioNoBancoAsync(emDia, Hoje);

        var v = await Leitura(new ParametrosService(_repo)).NosHorariosAsync([h1, h2], Hoje);

        v.Do(h1.Id)!.DiasDaGuiaMaisAtrasada.Should().Be(15);
        v.Do(h2.Id).Should().BeNull();
        v.NaoVerificado.Should().BeNull();
        v.PrazoGuiaDias.Should().Be(10);
    }

    [Fact]
    public async Task O_prazo_salvo_em_Parametros_vale_para_a_leitura()
    {
        var parametros = new ParametrosService(_repo);
        await parametros.SalvarDiasGuiaVencidaAsync(20);
        var p = await PacienteComGuiaAsync(Hoje.AddDays(-15));
        var h = await HorarioNoBancoAsync(p, Hoje);

        (await parametros.ObterDiasGuiaVencidaAsync()).Should().Be(20);
        (await Leitura(parametros).NosHorariosAsync([h], Hoje)).Do(h.Id).Should().BeNull();
    }

    [Fact]
    public async Task Sem_nada_salvo_o_prazo_e_10()
        => (await new ParametrosService(_repo).ObterDiasGuiaVencidaAsync()).Should().Be(10);
}
