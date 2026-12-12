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
/// A homologação da Recepção, 2ª rodada, lote AGENDA (dez/2026): cada teste refaz o passo a passo do achado contra o
/// SERVIÇO (SQLite, a mesma porta das telas) ou contra a regra pura que a tela desenha. O nome começa pelo achado.
/// </summary>
public class HomologacaoRecepcaoR2AgendaTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _prof;

    private static DateTime Hoje(int hora, int minuto = 0) => HoraDaClinica.Agora().Date.AddHours(hora).AddMinutes(minuto);

    public HomologacaoRecepcaoR2AgendaTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var p = new Profissional { Nome = "Dra. Fictícia" };
        _db.Profissionais.Add(p);
        _db.SaveChanges();
        _prof = p.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<int> PacienteAsync(string nome = "Fictícia Um")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Agendamento> MarcarAsync(DateTime quando, int? paciente = null)
        => await _agenda.AgendarAsync(paciente ?? await PacienteAsync(), quando, ModalidadeAtendimento.AcupunturaSimples,
            null, profissionalId: _prof, duracaoMinutos: 30, particular: true, operador: "hml.recepcao");

    // ───────────── R29-A1 + R21-D1: o rastro do horário ─────────────

    [Fact]
    public async Task R29_A1_o_rastro_guarda_remarcou_cancelou_com_motivo_e_reabriu_so_deste_horario()
    {
        var dia = HoraDaClinica.Agora().Date.AddDays(10);
        var ag = await MarcarAsync(dia.AddHours(10));
        var vizinho = await MarcarAsync(dia.AddHours(11));
        await _agenda.CancelarComMotivoAsync(vizinho.Id, "outro horário", "hml.outra");

        await _agenda.RemarcarAsync(ag.Id, dia.AddDays(1).AddHours(10), null, operador: "hml.recepcao");
        await _agenda.CancelarComMotivoAsync(ag.Id, "Paciente viajou", "hml.recepcao");
        await _agenda.RemarcarAsync(ag.Id, dia.AddDays(2).AddHours(9), null, operador: "hml.gerente");

        // O método novo do repositório: só os eventos DESTE horário, em ordem.
        var eventos = await _repo.RastroDoHorarioAsync(ag.Id);
        eventos.Should().OnlyContain(e => e.AgendamentoId == ag.Id);
        eventos.Select(e => e.Acao).Should().ContainInOrder("AgendamentoRemarcado", "AgendamentoCancelado", "AgendamentoRemarcado");

        var horario = (await _agenda.ObterAsync(ag.Id))!;
        var textos = (await _agenda.RastroAsync(horario)).Select(p => p.Texto).ToList();
        textos[0].Should().Contain("hml.recepcao · marcou o horário");
        textos.Should().Contain(t => t.Contains("hml.recepcao · remarcou de ") && t.Contains($"para {dia.AddDays(1):dd/MM/yyyy} 10:00"));
        textos.Should().Contain(t => t.Contains("cancelou o horário — motivo: Paciente viajou"));
        textos.Should().Contain(t => t.Contains("hml.gerente · reabriu o horário (estava cancelado), de "));
        textos.Should().NotContain(t => t.Contains("outro horário"));
    }

    [Fact]
    public async Task R21_D1_desfazer_a_chegada_e_a_falta_entram_no_rastro()
    {
        var ag = await MarcarAsync(Hoje(7));
        await _agenda.RegistrarChegadaAsync(ag.Id, "hml.recepcao", Hoje(6, 50));
        await _agenda.VoltarEtapaAsync(ag.Id, "hml.recepcao");
        await _agenda.MarcarFaltaAsync(ag.Id, "hml.recepcao");

        var textos = (await _agenda.RastroAsync((await _agenda.ObterAsync(ag.Id))!)).Select(p => p.OQue).ToList();
        textos.Should().Contain(t => t.StartsWith("registrou a chegada"));
        textos.Should().Contain("desfez a chegada (voltou a \"Marcado\")");
        textos.Should().Contain(t => t.StartsWith("marcou falta"));
    }

    [Fact]
    public void R29_A1_horario_sem_mudancas_diz_que_so_houve_a_marcacao()
    {
        var ag = new Agendamento { Id = 1, CriadoPor = "hml.recepcao", CriadoEm = new DateTime(2026, 12, 11, 9, 14, 0) };
        var rastro = RastroDoHorario.Montar(ag, []);
        rastro.Should().ContainSingle().Which.Texto.Should().Be("11/12/2026 09:14 · hml.recepcao · marcou o horário");
    }

    // ───────────── R2-D10 / R29-D1: cancelar pede motivo e diz o dia ─────────────

    [Fact]
    public async Task R2_D10_cancelar_sem_motivo_e_recusado_e_o_horario_fica()
    {
        var ag = await MarcarAsync(HoraDaClinica.Agora().Date.AddDays(3).AddHours(10));
        var sem = () => _agenda.CancelarComMotivoAsync(ag.Id, "  ", "hml.recepcao");
        (await sem.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("Diga o motivo do cancelamento.");
        (await _agenda.ObterAsync(ag.Id))!.Status.Should().Be(StatusAgendamento.Agendado);
    }

    [Fact]
    public void R29_D1_a_pergunta_do_cancelamento_diz_o_dia_da_semana_e_a_data()
    {
        CancelamentoNaAgenda.Pergunta("Ana Fictícia", new DateTime(2027, 1, 4, 10, 0, 0), "10:00–10:30")
            .Should().Be("Cancelar o horário de Ana Fictícia (segunda-feira, 04/01/2027, 10:00–10:30)?");
        CancelamentoNaAgenda.Mensagem("P?", null).Should().EndWith(CancelamentoNaAgenda.PedidoDoMotivo);
    }

    // ───────────── R8-A2: registros da sessão cancelada do mesmo dia ─────────────

    private async Task<EvolucaoEnfermagem> EnfermagemAsync(Agendamento ag, string fase = "Chegada")
    {
        var e = new EvolucaoEnfermagem
        {
            PacienteId = ag.PacienteId, AgendamentoId = ag.Id, Data = DateOnly.FromDateTime(ag.DataHora),
            Hora = new TimeOnly(5, 20), Texto = "Registro fictício", AutorNome = "Enf. Fictícia", FaseAtendimento = fase
        };
        _db.EvolucoesEnfermagem.Add(e);
        await _db.SaveChangesAsync();
        return e;
    }

    [Fact]
    public async Task R8_A2_marcar_de_novo_no_mesmo_dia_avisa_e_traz_os_registros_da_sessao_cancelada()
    {
        var paciente = await PacienteAsync();
        var cancelado = await MarcarAsync(Hoje(5, 15), paciente);
        var registro = await EnfermagemAsync(cancelado);
        await _agenda.CancelarComMotivoAsync(cancelado.Id, "remarcar para 05:30", "hml.recepcao");
        var novo = await MarcarAsync(Hoje(5, 30), paciente);

        var aviso = await _agenda.RegistrosDaCanceladaAsync(novo.Id);
        aviso.Should().NotBeNull();
        aviso!.CanceladoId.Should().Be(cancelado.Id);
        aviso.PodeTrazer.Should().BeTrue();
        aviso.Aviso.Should().StartWith("O horário cancelado das 05:15 deste dia tem registro de enfermagem deste paciente.");

        (await _agenda.TrazerRegistrosDaCanceladaAsync(novo.Id, cancelado.Id, "hml.recepcao")).Should().Be(1);

        _db.ChangeTracker.Clear();
        (await _db.EvolucoesEnfermagem.SingleAsync(e => e.Id == registro.Id)).AgendamentoId.Should().Be(novo.Id);
        (await _repo.TemEvolucaoEnfermagemVigenteNoHorarioAsync(novo.Id)).Should().BeTrue();
        (await _repo.RastroDoHorarioAsync(novo.Id)).Should().Contain(e => e.Acao == "RegistrosDeEnfermagemTrazidos");
        (await _repo.RastroDoHorarioAsync(cancelado.Id)).Should().Contain(e => e.Acao == "RegistrosDeEnfermagemLevados");
        (await _agenda.RegistrosDaCanceladaAsync(novo.Id)).Should().BeNull("o cancelado ficou sem registro vigente");
    }

    [Fact]
    public async Task R8_A2_com_registro_proprio_avisa_mas_nao_junta_e_outro_dia_nao_conta()
    {
        var paciente = await PacienteAsync();
        var cancelado = await MarcarAsync(Hoje(5, 15), paciente);
        await EnfermagemAsync(cancelado);
        await _agenda.CancelarComMotivoAsync(cancelado.Id, "remarcar", "hml.recepcao");
        var novo = await MarcarAsync(Hoje(5, 30), paciente);
        await EnfermagemAsync(novo);
        var amanha = await MarcarAsync(Hoje(9).AddDays(1), paciente);

        (await _agenda.RegistrosDaCanceladaAsync(novo.Id))!.PodeTrazer.Should().BeFalse();
        var trazer = () => _agenda.TrazerRegistrosDaCanceladaAsync(novo.Id, cancelado.Id, "hml.recepcao");
        (await trazer.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(RegistrosDaSessaoCancelada.RecusaJaTemRegistro);

        (await _agenda.RegistrosDaCanceladaAsync(amanha.Id)).Should().BeNull();
        var deOutroDia = () => _agenda.TrazerRegistrosDaCanceladaAsync(amanha.Id, cancelado.Id, "hml.recepcao");
        (await deOutroDia.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(RegistrosDaSessaoCancelada.RecusaNaoEhOMesmoDia);
    }

    [Fact]
    public async Task R8_A2_repositorio_acha_o_cancelado_com_enfermagem_do_dia()
    {
        var paciente = await PacienteAsync();
        var semRegistro = await MarcarAsync(Hoje(5), paciente);
        await _agenda.CancelarComMotivoAsync(semRegistro.Id, "x", "hml.recepcao");
        var comRegistro = await MarcarAsync(Hoje(5, 15), paciente);
        await EnfermagemAsync(comRegistro);
        await _agenda.CancelarComMotivoAsync(comRegistro.Id, "x", "hml.recepcao");

        var achado = await _repo.CanceladoComEnfermagemNoDiaAsync(paciente, DateOnly.FromDateTime(Hoje(0)), excetoAgendamentoId: 0);
        achado!.Id.Should().Be(comRegistro.Id);
        (await _repo.EvolucoesEnfermagemDoHorarioAsync(comRegistro.Id)).Should().ContainSingle();
    }

    [Fact]
    public void R8_A2_a_fila_da_enfermagem_diz_que_o_cancelado_tem_registro()
    {
        var s = new Clinica.Application.Tablet.SessaoEnfermagemItem(2, 7, "Fictícia", Hoje(5, 30), "Dra.", ModalidadeAtendimento.BsvApenas,
            null, false, false, false, false);
        var avisos = Clinica.Application.Tablet.AvisosDaSessaoEnfermagem.Calcular(s,
            [new(1, 7, Hoje(5, 15), StatusAgendamento.Cancelado)],
            [new(7, 1, DateOnly.FromDateTime(Hoje(0)))]);
        avisos[0].Should().Be("Outro BSV no mesmo dia: 05:15 (cancelado)" + RegistrosDaSessaoCancelada.NaFilaDaEnfermagem);
    }

    // ───────────── Casal: R19-D3 e R19-D4 ─────────────

    [Fact]
    public void R19_D3_remarcar_so_um_diz_quanto_cada_um_paga_no_casal_e_separado()
    {
        var valores = CasalNaTela.ValoresAoSeparar("HML Ana", "HML Beto", saiEhTitular: false, 300m, 300m);
        string R(decimal v) => v.ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        valores.Should().Be($"Valor: no casal, HML Ana {R(150m)} e HML Beto {R(150m)}. "
            + $"Separados, cada um paga a consulta individual: HML Ana {R(300m)} na nova data e HML Beto {R(300m)} neste horário.");
        CasalNaTela.PerguntaRemarcarSo("HML Ana", "HML Beto", valores).Should().Contain("\n" + valores + "\nSe desistir, nada muda.");
        CasalNaTela.ValoresAoSeparar("A", "B", true, null, null).Should().BeNull();
        CasalNaTela.ValoresAoSeparar("A", "B", true, null, 300m).Should().Contain("A pelo plano");
    }

    private async Task<Agendamento> InfertilidadeAsync(DateTime quando, string nome)
    {
        var a = new Agendamento
        {
            PacienteId = await PacienteAsync(nome), DataHora = quando, DuracaoMinutos = 30, ProfissionalId = _prof,
            ModalidadePrevista = ModalidadeAtendimento.Consulta, EspecialidadeConsultaCodigo = EspecialidadeCatalogoService.CodigoInfertilidade
        };
        _db.Agendamentos.Add(a);
        await _db.SaveChangesAsync();
        return a;
    }

    [Fact]
    public async Task R19_D4_remarcar_para_a_hora_do_ex_parceiro_oferece_juntar_ao_casal()
    {
        var dia = HoraDaClinica.Agora().Date.AddDays(6);
        var beto = await InfertilidadeAsync(dia.AddHours(11), "HML Beto");
        var ana = await InfertilidadeAsync(dia.AddHours(11), "HML Ana");
        var outraHora = await InfertilidadeAsync(dia.AddHours(14), "HML Carla");
        var casal = new CasalService(_repo, _agenda);

        (await casal.ParaJuntarNoMesmoHorarioAsync(ana.Id))!.Id.Should().Be(beto.Id);
        (await casal.ParaJuntarNoMesmoHorarioAsync(outraHora.Id)).Should().BeNull("na mesma hora não há ninguém sozinho");
        CasalNaTela.PerguntaJuntarNoMesmoHorario("HML Ana", "HML Beto", dia.AddHours(11))
            .Should().StartWith($"HML Beto já está sozinho(a) às 11:00 de {dia:dd/MM} com o mesmo profissional.");
    }

    // ───────────── Lista de espera e janelas ─────────────

    [Fact]
    public void R23_D2_chamar_abre_no_primeiro_dia_da_janela_do_paciente()
    {
        ListaEsperaNaTela.DiaParaChamar(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 14)).Should().Be(new DateOnly(2026, 12, 14));
        ListaEsperaNaTela.DiaParaChamar(new DateOnly(2026, 12, 16), new DateOnly(2026, 12, 14)).Should().Be(new DateOnly(2026, 12, 16));
        ListaEsperaNaTela.DiaParaChamar(new DateOnly(2026, 12, 11), null).Should().Be(new DateOnly(2026, 12, 11));
    }

    [Fact]
    public void R23_D3_a_recusa_da_lista_sobe_como_aviso_flutuante()
    {
        ListaEsperaNaTela.EhRecusaDaLista(ListaEsperaService.RecusaJaChamado).Should().BeTrue();
        ListaEsperaNaTela.EhRecusaDaLista("Este pedido já saiu da lista de espera.").Should().BeTrue();
        ListaEsperaNaTela.EhRecusaDaLista("Horário ocupado.").Should().BeFalse();
    }

    [Fact]
    public void R15_D1_quem_chamar_sem_candidatos_responde_por_escrito()
        => ListaEsperaNaTela.NinguemServe(new DateTime(2026, 12, 14, 9, 0, 0))
            .Should().Be("Ninguém da lista de espera serve para 14/12 09:00 (turno, janela de datas ou profissional pedido).");

    // ───────────── Agenda do dia: data, faixa fechada ─────────────

    [Fact]
    public void R6_D1_o_titulo_mostra_o_ano_fora_do_ano_corrente_e_NOVO_3_o_campo_tem_limite()
    {
        var hoje = new DateOnly(2026, 12, 11);
        DataDaAgenda.Titulo(new DateOnly(2027, 1, 4), hoje).Should().EndWith("/2027");
        DataDaAgenda.Titulo(new DateOnly(2026, 12, 14), hoje).Should().NotContain("2026");
        DataDaAgenda.MaximaNoCampo.Should().NotStartWith("9999");
        DataDaAgenda.ForaDoIntervalo.Should().Be("Data fora do intervalo aceito; mostrando hoje.");
    }

    [Fact]
    public void R18_D1_dia_fechado_mostra_a_faixa_com_o_motivo()
    {
        var dia = new DateOnly(2026, 12, 21);
        var dra = new Profissional { Id = 5, Nome = "Dra. Fictícia" };
        var ferias = new BloqueioAgenda { ProfissionalId = 5, Profissional = dra, Inicio = dia.ToDateTime(TimeOnly.MinValue), Fim = dia.AddDays(10).ToDateTime(TimeOnly.MinValue), Motivo = "Férias" };
        var manha = new BloqueioAgenda { Inicio = dia.ToDateTime(new TimeOnly(9, 0)), Fim = dia.ToDateTime(new TimeOnly(12, 0)), Motivo = "Dedetização" };

        FechamentosDaAgenda.FaixaDoDia([ferias, manha], dia)
            .Should().Be("Agenda fechada: Dra. Fictícia — Férias · a clínica — Dedetização (09:00–12:00)");
        FechamentosDaAgenda.FaixaDoDia([ferias], dia.AddDays(20)).Should().BeNull();
    }

    // ───────────── NOVO-2: data mínima nunca vira "30/06/0001" ─────────────

    [Fact]
    public void NOVO_2_data_minima_aparece_como_sem_data()
    {
        DatasDigitadas.NaTela(DateOnly.MinValue).Should().Be("sem data");
        DatasDigitadas.NaTela(null).Should().Be("sem data");
        DatasDigitadas.NaTela(new DateOnly(2026, 6, 30)).Should().Be("30/06/2026");
        DatasDigitadas.Mostravel(DateOnly.MinValue.AddDays(180)).Should().BeFalse();
    }

    // ───────────── R31-D1: pacote comprado depois do dia ─────────────

    [Fact]
    public void R31_D1_pacote_comprado_depois_do_dia_nao_cobre_o_dia_em_leitor_nenhum()
    {
        var pacote = new PacotePaciente { Id = 1, Nome = "Pacote fictício", SessoesContratadas = 2, DataCompra = new DateOnly(2026, 12, 15) };
        pacote.CobreODia(new DateOnly(2026, 12, 14)).Should().BeFalse();
        pacote.CobreODia(new DateOnly(2026, 12, 15)).Should().BeTrue();
        PacotePaciente.ADebitar([pacote], new DateOnly(2026, 12, 14)).Should().BeNull();
        PacotePaciente.ADebitar([pacote], new DateOnly(2026, 12, 16)).Should().BeSameAs(pacote);
        ElegibilidadeService.PacoteCompradoDepois("Pacote fictício", new DateOnly(2026, 12, 15))
            .Should().Be("Pacote \"Pacote fictício\" comprado em 15/12/2026, depois deste dia. Esta sessão não debita de pacote nenhum.");
    }

    // ───────────── R34-D2: "já foi paga" só quando nada falta ─────────────

    [Fact]
    public void R34_D2_pacote_com_cobrar_depois_nao_diz_que_a_sessao_foi_paga()
    {
        SaldoPacote Saldo(decimal? aReceber) => new(1, 1, "Fictícia", "Pacote", TipoPacote.Sessoes, StatusPacote.Ativo, 10, 1, 9, 1000m,
            new DateOnly(2026, 12, 1), null) { ValorPago = 0m, ValorAReceber = aReceber };

        Clinica.Application.Formatacao.FechamentoSessaoNaTela.LegendaDoPacote(Saldo(1000m))
            .Should().Contain($"A sessão já está no pacote ({1000m.ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} a receber do pacote): não cobre de novo no caixa.")
            .And.NotContain("já foi paga");
        Clinica.Application.Formatacao.FechamentoSessaoNaTela.LegendaDoPacote(Saldo(0m))
            .Should().Be(Clinica.Application.Formatacao.FechamentoSessaoNaTela.TextoPacote);
    }

    // ───────────── R19-D5: telefone com máscara ─────────────

    [Fact]
    public void R19_D5_o_telefone_da_janela_do_horario_sai_formatado()
    {
        var ag = new Agendamento
        {
            Id = 9, PacienteId = 9, DataHora = new DateTime(2026, 12, 14, 9, 0, 0), DuracaoMinutos = 30,
            Paciente = new Paciente { Id = 9, Nome = "Fictícia", Telefone = "22999990002" }
        };
        var cartao = GradeDaAgendaNaTela.Cartao(ag, new Dictionary<int, RespostaDeConfirmacao>());
        cartao.TelefoneNaTela.Should().Be(Telefone.Formatar("22999990002")).And.Contain("(22)");
    }
}
