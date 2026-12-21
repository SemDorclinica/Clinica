using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A EVOLUÇÃO PENDENTE (dez/2026, pedido do dono): "o médico teve uma consulta dia 21, o paciente chegou, mas o médico
/// não evoluiu. No dia 22, quando ele entrar no sistema, o sistema pede para ele evoluir". A regra é uma só
/// (<see cref="PoliticaRegistroPendente.Pendente"/>), a lista é a do <see cref="ConsultorioService.RegistrosPendentesAsync"/>,
/// e salvar a evolução de um horário com chegada conclui o atendimento, com o carimbo do dia do horário. Dados fictícios.
/// </summary>
public sealed class EvolucaoPendenteTests : IDisposable
{
    private static readonly DateOnly Dia21 = new(2026, 12, 21);
    private static readonly DateOnly Dia22 = new(2026, 12, 22);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public EvolucaoPendenteTests()
    {
        _conexao.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);
        _db.Database.EnsureCreated();
        _repo = new(_db);
    }

    public void Dispose() { _db.Dispose(); _conexao.Dispose(); }

    // ---------------------------------------------------------------- a regra

    [Fact]
    public void Chegou_e_ficou_agendado_vira_pendencia_so_depois_que_o_dia_passa()
    {
        var as9 = Dia21.ToDateTime(new TimeOnly(9, 0));
        var chegada = as9.AddMinutes(-5);

        Assert.True(PoliticaRegistroPendente.Pendente(StatusAgendamento.Agendado, as9, chegada, false, Dia22));
        Assert.False(PoliticaRegistroPendente.Pendente(StatusAgendamento.Agendado, as9, chegada, false, Dia21),
            "no dia, chegou e sem evolução é o paciente na sala");
        Assert.False(PoliticaRegistroPendente.Pendente(StatusAgendamento.Agendado, as9, null, false, Dia22),
            "sem chegada não houve sessão para descrever");
        Assert.False(PoliticaRegistroPendente.Pendente(StatusAgendamento.Agendado, as9, chegada, true, Dia22));
    }

    [Fact]
    public void Realizada_sem_evolucao_e_pendencia_e_cancelado_falta_e_substituido_nao()
    {
        var as9 = Dia21.ToDateTime(new TimeOnly(9, 0));
        Assert.True(PoliticaRegistroPendente.Pendente(StatusAgendamento.Realizado, as9, null, false, Dia22));
        Assert.True(PoliticaRegistroPendente.Pendente(StatusAgendamento.Realizado, as9, null, false, Dia21),
            "a contagem do dia conta a realizada de hoje que ainda não tem evolução");
        foreach (var fora in new[] { StatusAgendamento.Cancelado, StatusAgendamento.Faltou, StatusAgendamento.Substituido })
            Assert.False(PoliticaRegistroPendente.Pendente(fora, as9, as9, false, Dia22));
        var antesDoCorte = PoliticaRegistroPendente.DataInicio.AddDays(-1).ToDateTime(new TimeOnly(9, 0));
        Assert.False(PoliticaRegistroPendente.Pendente(StatusAgendamento.Realizado, antesDoCorte, null, false, Dia22));
    }

    [Fact]
    public void A_sessao_do_dia_usa_a_mesma_regra_inclusive_a_concluida_pelo_sistema()
    {
        var as9 = Dia21.ToDateTime(new TimeOnly(9, 0));
        var sessao = new SessaoDoDia(1, as9, 1, "Paciente Exemplo", "Consulta", null, StatusAgendamento.Realizado,
            EtapaFila.Finalizado, false, 10, null) { Hoje = Dia22, ConcluidoAutomaticamenteEm = as9.AddHours(10) };
        Assert.True(sessao.RegistroPendente);

        var chegou = sessao with { Status = StatusAgendamento.Agendado, Etapa = EtapaFila.Chegou, ChegadaEm = as9, ConcluidoAutomaticamenteEm = null };
        Assert.True(chegou.RegistroPendente);
        Assert.False((chegou with { Hoje = Dia21 }).RegistroPendente);
    }

    // ---------------------------------------------------------------- o carimbo do realizado

    [Fact]
    public void Concluida_no_dia_seguinte_carimba_o_dia_do_horario()
    {
        var as9 = Dia21.ToDateTime(new TimeOnly(9, 0));
        var ag = new Agendamento { DataHora = as9 };
        var agora = Dia22.ToDateTime(new TimeOnly(8, 30));

        Assert.Equal(as9, RegraDoDiaDaSessao.MomentoDoRealizado(ag, agora));
        ag.ChegadaEm = as9.AddMinutes(-10);
        Assert.Equal(as9.AddMinutes(-10), RegraDoDiaDaSessao.MomentoDoRealizado(ag, agora));
        ag.InicioAtendimentoEm = as9.AddMinutes(5);
        Assert.Equal(as9.AddMinutes(5), RegraDoDiaDaSessao.MomentoDoRealizado(ag, agora));
        ag.FimAtendimentoEm = agora; // o encerramento de agora não é fato do dia 21
        Assert.Equal(as9.AddMinutes(5), RegraDoDiaDaSessao.MomentoDoRealizado(ag, agora));

        var noDia = Dia21.ToDateTime(new TimeOnly(18, 0));
        Assert.Equal(noDia, RegraDoDiaDaSessao.MomentoDoRealizado(ag, noDia));
    }

    /// <summary>
    /// D189 (homologação do PR 112): a sessão de dia anterior concluída hoje termina no dia dela, no início
    /// mais a duração do horário, e não 47 h depois. No dia da sessão, o fim continua sendo o agora.
    /// </summary>
    [Fact]
    public void D189_o_fim_da_sessao_de_dia_anterior_fica_no_dia_do_horario()
    {
        var as10 = Dia21.ToDateTime(new TimeOnly(10, 0));
        var agora = Dia22.ToDateTime(new TimeOnly(9, 30));
        var ag = new Agendamento { DataHora = as10, DuracaoMinutos = 50 };

        Assert.Equal(as10.AddMinutes(50), RegraDoDiaDaSessao.MomentoDoFim(ag, agora));
        ag.InicioAtendimentoEm = as10.AddMinutes(5);
        Assert.Equal(as10.AddMinutes(55), RegraDoDiaDaSessao.MomentoDoFim(ag, agora));
        ag.InicioAtendimentoEm = agora; // entrada carimbada fora do dia não é fato do dia 21
        Assert.Equal(as10.AddMinutes(50), RegraDoDiaDaSessao.MomentoDoFim(ag, agora));

        var tarde = new Agendamento { DataHora = Dia21.ToDateTime(new TimeOnly(23, 40)), DuracaoMinutos = 50 };
        Assert.Equal(Dia21.ToDateTime(new TimeOnly(23, 59)), RegraDoDiaDaSessao.MomentoDoFim(tarde, agora));

        var noDia = Dia21.ToDateTime(new TimeOnly(18, 0));
        Assert.Equal(noDia, RegraDoDiaDaSessao.MomentoDoFim(ag, noDia));
    }

    [Fact]
    public void O_31_concluido_em_01_nao_vai_para_o_mes_seguinte()
    {
        var dia31 = new DateTime(2026, 12, 31, 19, 0, 0);
        var ag = new Agendamento { DataHora = dia31, ChegadaEm = dia31.AddMinutes(-3) };
        var realizado = RegraDoDiaDaSessao.MomentoDoRealizado(ag, new DateTime(2027, 1, 1, 9, 0, 0));
        Assert.Equal(12, realizado.Month);
        Assert.Equal(2026, realizado.Year);
    }

    // ---------------------------------------------------------------- quem conclui ao salvar

    [Fact]
    public void Salvar_conclui_no_servidor_o_dia_anterior_com_chegada_e_respeita_as_excecoes()
    {
        const Permissao clinico = Permissao.EditarProntuario | Permissao.LancarAtendimento;
        var as9 = Dia21.ToDateTime(new TimeOnly(9, 0));
        var chegada = as9.AddMinutes(-5);
        bool Conclui(PerfilAcesso perfil = PerfilAcesso.Profissional, Permissao permissoes = clinico, int? eu = 2,
            StatusAgendamento status = StatusAgendamento.Agendado, DateTime? chegou = null, bool semChegada = false,
            DateTime? fim = null, bool convenioADefinir = false, DateOnly? hoje = null)
            => FinalizacaoDaSessao.SalvarConcluiNoServidor(perfil, permissoes, eu, 2, status, as9,
                semChegada ? null : chegou ?? chegada, fim, convenioADefinir, hoje ?? Dia22);

        Assert.True(Conclui());
        Assert.False(Conclui(hoje: Dia21), "no dia do horário quem decide é o cliente");
        Assert.False(Conclui(semChegada: true), "sem chegada não houve sessão");
        Assert.False(Conclui(status: StatusAgendamento.Realizado, fim: as9.AddHours(1)), "horário já concluído não muda");
        Assert.False(Conclui(PerfilAcesso.Gerente, eu: 3), "o gerente no horário de outro só grava");
        Assert.True(Conclui(PerfilAcesso.Gerente), "no próprio horário o gerente é o médico");
        Assert.False(Conclui(permissoes: Permissao.EditarProntuario), "sem a conclusão clínica no acesso, só grava");
        Assert.False(Conclui(convenioADefinir: true), "convênio a definir recusaria a conclusão");
    }

    // ---------------------------------------------------------------- a lista e a conclusão de verdade

    private async Task<(int Medica, int Paciente)> CadastroAsync()
    {
        var medica = new Profissional { Nome = "Dra. Fictícia da Silva", Ativo = true };
        var paciente = new Paciente { Nome = "Paciente Exemplo", Convenio = Convenio.UnimedPadrao };
        _db.Profissionais.Add(medica);
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        return (medica.Id, paciente.Id);
    }

    private async Task<Agendamento> HorarioAsync(int medica, int paciente, DateTime quando, bool chegou,
        StatusAgendamento status = StatusAgendamento.Agendado, DateTime? concluidoPeloSistema = null)
    {
        var h = new Agendamento
        {
            PacienteId = paciente, ProfissionalId = medica, DataHora = quando, Status = status,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaComEletro,
            ChegadaEm = chegou ? quando.AddMinutes(-10) : null,
            ConcluidoAutomaticamenteEm = concluidoPeloSistema
        };
        _db.Agendamentos.Add(h);
        await _db.SaveChangesAsync();
        return h;
    }

    [Fact]
    public async Task A_lista_traz_o_chegou_sem_conclusao_e_o_concluido_pelo_sistema_sem_evolucao()
    {
        var (medica, paciente) = await CadastroAsync();
        var chegou = await HorarioAsync(medica, paciente, Dia21.ToDateTime(new TimeOnly(9, 0)), chegou: true);
        await HorarioAsync(medica, paciente, Dia21.ToDateTime(new TimeOnly(10, 0)), chegou: false);
        var peloSistema = await HorarioAsync(medica, paciente, Dia21.ToDateTime(new TimeOnly(11, 0)), chegou: true,
            StatusAgendamento.Realizado, concluidoPeloSistema: Dia21.ToDateTime(new TimeOnly(21, 0)));
        await HorarioAsync(medica, paciente, Dia21.ToDateTime(new TimeOnly(12, 0)), chegou: true, StatusAgendamento.Cancelado);
        await HorarioAsync(medica, paciente, Dia22.ToDateTime(new TimeOnly(9, 0)), chegou: true);

        var pendentes = await new ConsultorioService(_repo).RegistrosPendentesAsync(Dia22, medica);

        Assert.Equal([chegou.Id, peloSistema.Id], pendentes.Select(p => p.AgendamentoId).ToArray());
        Assert.True(pendentes[0].SemConclusao);
        Assert.False(pendentes[0].ConcluidaPeloSistema);
        Assert.False(pendentes[1].SemConclusao);
        Assert.True(pendentes[1].ConcluidaPeloSistema);
    }

    [Fact]
    public async Task Evoluir_no_dia_seguinte_conclui_com_o_carimbo_e_o_mes_do_dia_do_atendimento_e_sai_da_lista()
    {
        var (medica, paciente) = await CadastroAsync();
        // Um dia passado de verdade: a conclusão roda com o relógio da máquina.
        var ontem = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        var h = await HorarioAsync(medica, paciente, ontem.ToDateTime(new TimeOnly(9, 0)), chegou: true);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        Assert.Single(await new ConsultorioService(_repo).RegistrosPendentesAsync(hoje, medica));

        await new ProntuarioService(_repo).SalvarAsync(new Evolucao
        {
            PacienteId = paciente, ProfissionalId = medica, AgendamentoId = h.Id, Data = ontem,
            TextoEvolucao = "Sessão de acupuntura sem intercorrências."
        }, "dra.ficticia");
        var fim = await new AgendaService(_repo, new(_repo)).ConcluirAtendimentoClinicoAsync(h.Id, "dra.ficticia");
        _db.ChangeTracker.Clear();

        var atendimento = await _db.Atendimentos.AsNoTracking().SingleAsync(a => a.Id == fim.Atendimento.Id);
        Assert.Equal(ontem, atendimento.Data);
        Assert.Equal(h.ChegadaEm, atendimento.RealizadoEm);
        Assert.True(ProducaoPeloAtendimento.ContaComoSessao(await _db.Atendimentos.AsNoTracking()
            .Include(a => a.Codigos).Include(a => a.Paciente).SingleAsync(a => a.Id == atendimento.Id)));
        Assert.Empty(await new ConsultorioService(_repo).RegistrosPendentesAsync(hoje, medica));
    }

    /// <summary>
    /// D189 (homologação do PR 112): o paciente entrou na sala ontem às 10:35 e ninguém encerrou. Concluída
    /// hoje, a sessão grava o fim ontem, às 10:35 + 50 min, e o "aconteceu" continua sendo a entrada na sala.
    /// Antes, o fim era a hora da conclusão e a sessão "durava" 47 h.
    /// </summary>
    [Fact]
    public async Task D189_concluir_hoje_a_sessao_de_ontem_grava_o_fim_no_dia_dela()
    {
        var (medica, paciente) = await CadastroAsync();
        var ontem = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        var h = await HorarioAsync(medica, paciente, ontem.ToDateTime(new TimeOnly(10, 30)), chegou: true);
        var entrou = ontem.ToDateTime(new TimeOnly(10, 35));
        h.InicioAtendimentoEm = entrou;
        h.DuracaoMinutos = 50;
        await _db.SaveChangesAsync();

        await new ProntuarioService(_repo).SalvarAsync(new Evolucao
        {
            PacienteId = paciente, ProfissionalId = medica, AgendamentoId = h.Id, Data = ontem,
            TextoEvolucao = "Sessão de acupuntura sem intercorrências."
        }, "dra.ficticia");
        var fim = await new AgendaService(_repo, new(_repo)).ConcluirAtendimentoClinicoAsync(h.Id, "dra.ficticia");
        _db.ChangeTracker.Clear();

        var gravado = await _db.Agendamentos.AsNoTracking().SingleAsync(a => a.Id == h.Id);
        Assert.Equal(StatusAgendamento.Realizado, gravado.Status);
        Assert.Equal(entrou.AddMinutes(50), gravado.FimAtendimentoEm);
        Assert.Equal(50, gravado.DuracaoDoAtendimento(DateTime.Now));
        var atendimento = await _db.Atendimentos.AsNoTracking().SingleAsync(a => a.Id == fim.Atendimento.Id);
        Assert.Equal(entrou, atendimento.RealizadoEm);
    }
}
