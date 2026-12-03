using System.Globalization;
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
/// O relatório de EXCEÇÕES da agenda (dez/2026): o que saiu do padrão, com quem e em que semana.
/// A conta é pura (<see cref="ExcecoesDaAgendaService.Montar"/>); o último teste EXECUTA as quatro
/// leituras do repositório. Dados fictícios.
/// </summary>
public class ExcecoesDaAgendaTests
{
    private static readonly DateOnly Inicio = new(2026, 11, 1);
    private static readonly DateOnly Fim = new(2026, 11, 30);
    private static readonly DateTime Agora = new(2026, 12, 3, 10, 0, 0);
    private static readonly DateTime Dia = new(2026, 11, 10, 9, 0, 0); // terça-feira

    private static HorarioParaExcecoes Horario(int id, StatusAgendamento status, DateTime? quando = null,
        DateTime? chegada = null, DateTime? inicio = null, bool particular = false, int paciente = 1, string? profissional = "Dra. Exemplo")
        => new(id, paciente, "Paciente Exemplo", quando ?? Dia, status, chegada, inicio, profissional,
            particular, Convenio.Petrobras, "Petrobras", AtendimentoId: null);

    private static EventoDaAgenda Evento(string acao, string operador, DateTime quando, DateTime? doHorario = null, int paciente = 1)
        => new(acao, operador, quando, $"{ExcecoesDaAgendaService.ChaveDaHora(doHorario ?? Dia)} — detalhe", paciente);

    private static RelatorioDeExcecoes Montar(IReadOnlyList<HorarioParaExcecoes> horarios,
        IReadOnlyList<EventoDaAgenda>? eventos = null, IReadOnlyList<EvolucaoDoDia>? evolucoes = null, IReadOnlySet<int>? pagos = null)
        => ExcecoesDaAgendaService.Montar(Inicio, Fim, Agora, horarios, eventos ?? [], evolucoes ?? [], pagos ?? new HashSet<int>());

    private static readonly EvolucaoDoDia[] ComEvolucao = [new(1, DateOnly.FromDateTime(Dia), null)];

    [Fact]
    public void Chegou_e_terminou_cancelado_ou_falta_leva_o_nome_de_quem_cancelou()
    {
        var r = Montar(
            [Horario(1, StatusAgendamento.Cancelado, chegada: Dia.AddMinutes(-5)), Horario(2, StatusAgendamento.Faltou, Dia.AddHours(1), chegada: Dia.AddMinutes(50))],
            [Evento(ExcecoesDaAgendaService.AcaoCancelado, "recepcao.a", Dia.AddHours(2)),
             Evento(ExcecoesDaAgendaService.AcaoFalta, "recepcao.b", Dia.AddHours(3), Dia.AddHours(1))]);

        r.PorTipo[TipoDeExcecao.ChegouENaoFoiAtendido].Should().Be(2);
        var cancelado = r.Ocorrencias.Single(o => o.AgendamentoId == 1);
        cancelado.Pessoa.Should().Be("recepcao.a");
        cancelado.Quando.Should().Be(Dia.AddHours(2));
        cancelado.Detalhe.Should().Contain("08:55").And.Contain("cancelado");
        r.Ocorrencias.Single(o => o.AgendamentoId == 2).Pessoa.Should().Be("recepcao.b");
    }

    [Fact]
    public void Cancelado_ou_falta_sem_chegada_nao_e_excecao()
        => Montar([Horario(1, StatusAgendamento.Cancelado), Horario(2, StatusAgendamento.Faltou), Horario(3, StatusAgendamento.Agendado)])
            .Vazio.Should().BeTrue();

    [Fact]
    public void Realizado_sem_chegada_diz_se_o_profissional_iniciou_e_quem_confirmou()
    {
        var r = Montar(
            [Horario(1, StatusAgendamento.Realizado, inicio: Dia.AddMinutes(4)), Horario(2, StatusAgendamento.Realizado, Dia.AddHours(1)),
             Horario(3, StatusAgendamento.Realizado, Dia.AddHours(2), chegada: Dia.AddHours(2))],
            [Evento(ExcecoesDaAgendaService.AcaoPresenca, "medica", Dia.AddMinutes(40))],
            ComEvolucao);

        r.PorTipo[TipoDeExcecao.RealizadoSemChegada].Should().Be(2);
        var iniciou = r.Ocorrencias.Single(o => o.AgendamentoId == 1);
        iniciou.Pessoa.Should().Be("medica");
        iniciou.Detalhe.Should().Contain("iniciou o atendimento às 09:04");
        var semNada = r.Ocorrencias.Single(o => o.AgendamentoId == 2);
        semNada.Pessoa.Should().Be(ExcecoesDaAgendaService.SemAutor, "a trilha não tem a linha da presença deste horário");
        semNada.Detalhe.Should().Contain("sem chegada e sem início");
    }

    [Fact]
    public void Chegada_carimbada_pelo_sistema_continua_sendo_realizado_sem_chegada()
    {
        // O profissional iniciou sem o "Chegou" do balcão: o sistema carimba a chegada para a fila andar
        // (RegraDaChegada), e este relatório NÃO pode deixar de ver que a recepção não registrou.
        var carimbado = Horario(1, StatusAgendamento.Realizado, chegada: Dia.AddMinutes(6), inicio: Dia.AddMinutes(6))
            with { ChegadaSemRecepcao = true };
        var r = Montar([carimbado, Horario(2, StatusAgendamento.Realizado, Dia.AddHours(1), chegada: Dia.AddMinutes(55))], null, ComEvolucao);

        r.PorTipo[TipoDeExcecao.RealizadoSemChegada].Should().Be(1);
        r.Ocorrencias.Single(o => o.Tipo == TipoDeExcecao.RealizadoSemChegada).Detalhe
            .Should().Be("O profissional iniciou o atendimento às 09:06; a recepção não registrou a chegada.");
    }

    [Fact]
    public void Realizado_sem_evolucao_conta_para_o_profissional_e_so_de_dia_anterior()
    {
        var hoje = Agora.Date.AddHours(8);
        var r = Montar(
            [Horario(1, StatusAgendamento.Realizado, chegada: Dia),                              // sem evolução
             Horario(2, StatusAgendamento.Realizado, Dia.AddDays(1), chegada: Dia, paciente: 2), // evolução ligada ao horário
             Horario(3, StatusAgendamento.Realizado, Dia.AddDays(2), chegada: Dia, paciente: 3), // evolução avulsa do dia
             Horario(4, StatusAgendamento.Realizado, hoje, chegada: hoje, paciente: 4),          // de hoje: ainda no prazo
             Horario(5, StatusAgendamento.Realizado, Dia.AddDays(3), chegada: Dia, paciente: 5, profissional: null)],
            evolucoes: [new(2, DateOnly.FromDateTime(Dia).AddDays(9), 2), new(3, DateOnly.FromDateTime(Dia).AddDays(2), null)]);

        r.Ocorrencias.Where(o => o.Tipo == TipoDeExcecao.RealizadoSemEvolucao).Select(o => (o.AgendamentoId, o.Pessoa))
            .Should().BeEquivalentTo([(1, "Dra. Exemplo"), (5, "Sem profissional no horário")]);
    }

    [Fact]
    public void Desfecho_trocado_depois_do_dia_aponta_quem_trocou_e_o_que_era()
    {
        var r = Montar(
            [Horario(1, StatusAgendamento.Faltou), Horario(2, StatusAgendamento.Cancelado, Dia.AddHours(1), paciente: 2),
             Horario(3, StatusAgendamento.Faltou, Dia.AddHours(2), paciente: 3)],
            [Evento(ExcecoesDaAgendaService.AcaoPresenca, "recepcao.a", Dia.AddHours(1)),
             Evento(ExcecoesDaAgendaService.AcaoFalta, "gerente", Dia.AddDays(6)),
             // Trocado no MESMO dia: é correção de balcão, não exceção.
             Evento(ExcecoesDaAgendaService.AcaoFalta, "recepcao.a", Dia.AddHours(2), Dia.AddHours(1), 2),
             Evento(ExcecoesDaAgendaService.AcaoCancelado, "recepcao.a", Dia.AddHours(3), Dia.AddHours(1), 2),
             // Um desfecho só, dado dias depois: é desfecho tardio, não TROCA.
             Evento(ExcecoesDaAgendaService.AcaoFalta, "recepcao.b", Dia.AddDays(4), Dia.AddHours(2), 3)]);

        var trocado = r.Ocorrencias.Should().ContainSingle(o => o.Tipo == TipoDeExcecao.DesfechoMudadoDepois).Subject;
        trocado.AgendamentoId.Should().Be(1);
        trocado.Pessoa.Should().Be("gerente");
        trocado.Detalhe.Should().Contain("\"realizado\" (por recepcao.a)").And.Contain("\"falta\" em 16/11/2026");
    }

    [Fact]
    public void Particular_realizado_sem_entrada_nem_pacote_e_excecao_e_o_pago_nao()
    {
        var r = Montar(
            [Horario(1, StatusAgendamento.Realizado, chegada: Dia, particular: true),
             Horario(2, StatusAgendamento.Realizado, Dia.AddHours(1), chegada: Dia, particular: true),
             Horario(3, StatusAgendamento.Realizado, Dia.AddHours(2), chegada: Dia)], // convênio: não se cobra no caixa
            evolucoes: ComEvolucao, pagos: new HashSet<int> { 2 });

        r.Ocorrencias.Should().ContainSingle(o => o.Tipo == TipoDeExcecao.ParticularSemEntrada).Which.AgendamentoId.Should().Be(1);
    }

    [Fact]
    public void Soma_por_pessoa_e_por_semana_a_partir_da_segunda_feira()
    {
        var segunda = new DateTime(2026, 11, 16, 9, 0, 0);
        var r = Montar(
            [Horario(1, StatusAgendamento.Cancelado, chegada: Dia), Horario(2, StatusAgendamento.Cancelado, segunda, chegada: segunda, paciente: 2),
             Horario(3, StatusAgendamento.Faltou, segunda.AddDays(6), chegada: segunda, paciente: 3)],
            [Evento(ExcecoesDaAgendaService.AcaoCancelado, "recepcao.a", Dia.AddHours(1)),
             Evento(ExcecoesDaAgendaService.AcaoCancelado, "recepcao.a", segunda.AddHours(1), segunda, 2),
             Evento(ExcecoesDaAgendaService.AcaoFalta, "recepcao.b", segunda.AddDays(6).AddHours(1), segunda.AddDays(6), 3)]);

        r.PorPessoa.Select(p => (p.Pessoa, p.Total)).Should().Equal(("recepcao.a", 2), ("recepcao.b", 1));
        r.PorPessoa[0].PorTipo[TipoDeExcecao.ChegouENaoFoiAtendido].Should().Be(2);
        r.PorSemana.Select(s => (s.Segunda, s.Total)).Should().Equal((new DateOnly(2026, 11, 9), 1), (new DateOnly(2026, 11, 16), 2));
        ExcecoesDaAgendaService.Segunda(new DateOnly(2026, 11, 22)).Should().Be(new DateOnly(2026, 11, 16), "domingo fecha a semana");
    }

    [Fact]
    public void As_frases_da_tela_sao_em_pt_BR_fixo()
    {
        var antes = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            LeituraDasExcecoes.Semana(new DateOnly(2026, 11, 9)).Should().Be("09/11 a 15/11");
            LeituraDasExcecoes.Quando(new DateTime(2026, 11, 9, 14, 5, 0)).Should().Be("09/11/2026 14:05");
            LeituraDasExcecoes.Quando(null).Should().Be("—");
            LeituraDasExcecoes.Quantas(0).Should().Be("Nenhuma exceção no período");
            LeituraDasExcecoes.Quantas(1).Should().Be("1 exceção no período");
            LeituraDasExcecoes.Quantas(1234).Should().Be("1.234 exceções no período");
            foreach (var tipo in Enum.GetValues<TipoDeExcecao>())
            {
                LeituraDasExcecoes.Titulo(tipo).Should().NotBeNullOrWhiteSpace();
                LeituraDasExcecoes.Explicacao(tipo).Should().NotBeNullOrWhiteSpace();
                LeituraDasExcecoes.Tom(tipo).Should().BeOneOf("perigo", "aviso");
            }
        }
        finally { CultureInfo.CurrentCulture = antes; }
    }

    /// <summary>
    /// As quatro leituras EXECUTADAS (a tradução é em runtime), com a trilha gravada pelo MESMO
    /// <c>AgendaService</c> da clínica — se ele mudar o começo do detalhe, este teste é quem avisa.
    /// </summary>
    [Fact]
    public async Task O_servico_le_o_banco_e_casa_a_trilha_que_a_agenda_grava()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(db);
        var agenda = new AgendaService(repo, new AtendimentoService(repo));
        var prof = new Profissional { Nome = "Dra. Exemplo", Ativo = true };
        var p1 = new Paciente { Nome = "Paciente Um", Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino };
        var p2 = new Paciente { Nome = "Paciente Dois", Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Masculino };
        db.AddRange(prof, p1, p2);
        await db.SaveChangesAsync();
        var ontem = HoraDaClinica.Agora().Date.AddDays(-1);

        // 1) Chegou e foi cancelado.
        var cancelado = await agenda.AgendarAsync(p1.Id, ontem.AddHours(9), ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: prof.Id);
        await agenda.RegistrarChegadaAsync(cancelado.Id, "recepcao.a");
        await agenda.CancelarAsync(cancelado.Id, "recepcao.a");
        // 2) Realizado sem chegada, particular e sem entrada no caixa; sem evolução.
        var semChegada = await agenda.AgendarAsync(p2.Id, ontem.AddHours(10), ModalidadeAtendimento.AcupunturaSimples, null,
            profissionalId: prof.Id, particular: true);
        await agenda.ConfirmarPresencaAsync(semChegada.Id, operador: "recepcao.b");
        // 3) Realizado com chegada, particular COM entrada e com evolução: nada a apontar.
        var certo = await agenda.AgendarAsync(p1.Id, ontem.AddHours(11), ModalidadeAtendimento.BsvApenas, null,
            profissionalId: prof.Id, particular: true);
        await agenda.RegistrarChegadaAsync(certo.Id, "recepcao.a");
        await agenda.ConfirmarPresencaAsync(certo.Id, operador: "recepcao.a");
        db.ChangeTracker.Clear();
        db.Add(new LancamentoFinanceiro
        {
            Data = DateOnly.FromDateTime(ontem), Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado,
            Descricao = "Sessão particular", Valor = 180m, AgendamentoId = certo.Id
        });
        db.Add(new Evolucao { PacienteId = p1.Id, Data = DateOnly.FromDateTime(ontem), AgendamentoId = certo.Id, TextoEvolucao = "Texto fictício." });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var dia = DateOnly.FromDateTime(ontem);
        var r = await new ExcecoesDaAgendaService(repo).GerarAsync(dia, dia, HoraDaClinica.Agora());

        r.Ocorrencias.Select(o => (o.Tipo, o.AgendamentoId, o.Pessoa)).Should().BeEquivalentTo(
        [
            (TipoDeExcecao.ChegouENaoFoiAtendido, cancelado.Id, "recepcao.a"),
            (TipoDeExcecao.RealizadoSemChegada, semChegada.Id, "recepcao.b"),
            (TipoDeExcecao.RealizadoSemEvolucao, semChegada.Id, "Dra. Exemplo"),
            (TipoDeExcecao.ParticularSemEntrada, semChegada.Id, "recepcao.b")
        ]);
        r.Ocorrencias.Should().OnlyContain(o => o.Paciente.StartsWith("Paciente"));

        await FluentActions.Awaiting(() => new ExcecoesDaAgendaService(repo).GerarAsync(dia, dia.AddDays(-1), HoraDaClinica.Agora()))
            .Should().ThrowAsync<InvalidOperationException>();
    }
}
