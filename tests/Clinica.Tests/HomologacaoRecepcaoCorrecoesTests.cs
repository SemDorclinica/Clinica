using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Application.Modelos;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A homologação da Recepção de 11/12/2026, achado por achado: cada teste refaz o passo a passo
/// do relatório (<c>homologacao-noite-20261211/recepcao.md</c> e, para R8-B2/R9-A8/R6-A10/R8-A1,
/// <c>clinico.md</c>) contra o SERVIÇO — a porta que todas as telas usam.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public class HomologacaoRecepcaoCorrecoesTests : IDisposable
{
    private readonly bool _semLogin = SessaoSemLogin.Zerar();

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _prof;
    private readonly int _outroProf;

    /// <summary>Hoje, no relógio da clínica — as regras do "no local" e da falta olham o dia de HOJE.</summary>
    private static DateTime Hoje(int hora, int minuto = 0) => HoraDaClinica.Agora().Date.AddHours(hora).AddMinutes(minuto);

    public HomologacaoRecepcaoCorrecoesTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var a = new Profissional { Nome = "Dra. Teste" };
        var b = new Profissional { Nome = "Dr. Outro" };
        _db.Profissionais.AddRange(a, b);
        _db.SaveChanges();
        _prof = a.Id;
        _outroProf = b.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<int> PacienteAsync(string nome = "Fictício Um")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Agendamento> MarcarAsync(DateTime quando, int? paciente = null, int? prof = null)
        => await _agenda.AgendarAsync(paciente ?? await PacienteAsync(), quando, ModalidadeAtendimento.AcupunturaSimples,
            null, profissionalId: prof ?? _prof, duracaoMinutos: 30, particular: true);

    // ───────────── Falta ─────────────

    [Fact]
    public async Task R1_B1_falta_em_quem_esta_no_local_e_recusada_e_a_chegada_fica()
    {
        var ag = await MarcarAsync(Hoje(7));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", Hoje(6, 50));

        var falta = () => _agenda.MarcarFaltaAsync(ag.Id, "recepcao");

        (await falta.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("está no local");
        var depois = await _agenda.ObterAsync(ag.Id);
        depois!.Status.Should().Be(StatusAgendamento.Agendado);
        depois.ChegadaEm.Should().NotBeNull();
    }

    [Fact]
    public async Task R20_B2_falta_em_horario_ja_cancelado_por_outra_tela_e_recusada()
    {
        var ag = await MarcarAsync(Hoje(7, 30));
        await _agenda.CancelarAsync(ag.Id, "outra aba");

        var falta = () => _agenda.MarcarFaltaAsync(ag.Id, "aba antiga");

        (await falta.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("Cancelado");
        (await _agenda.ObterAsync(ag.Id))!.Status.Should().Be(StatusAgendamento.Cancelado);
    }

    [Fact]
    public async Task R15_B1_falta_num_dia_que_ainda_nao_chegou_e_recusada()
    {
        var ag = await MarcarAsync(Hoje(10).AddDays(7));

        var falta = () => _agenda.MarcarFaltaAsync(ag.Id, "recepcao");

        (await falta.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("ainda não aconteceu");
        (await _agenda.ObterAsync(ag.Id))!.Status.Should().Be(StatusAgendamento.Agendado);
    }

    // ───────────── A aba antiga (R20-B1) ─────────────

    [Fact]
    public async Task R20_B1_remarcar_numa_aba_aberta_antes_do_cancelamento_nao_ressuscita_o_horario()
    {
        var ag = await MarcarAsync(Hoje(9).AddDays(3));
        var comoEstavaAoAbrir = EstadoDoHorario.De(ag);   // a aba A abre o horário…
        await _agenda.CancelarAsync(ag.Id, "aba B");      // …a aba B cancela…

        var remarcar = () => _agenda.RemarcarAsync(ag.Id, Hoje(11).AddDays(3), null, operador: "aba A",
            estadoAoAbrir: comoEstavaAoAbrir);           // …e a aba A grava por cima.

        (await remarcar.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("mudou em outra tela");
        var depois = await _agenda.ObterAsync(ag.Id);
        depois!.Status.Should().Be(StatusAgendamento.Cancelado);
        depois.DataHora.Should().Be(Hoje(9).AddDays(3));
    }

    [Fact]
    public async Task R20_B1_sem_mudanca_no_meio_a_remarcacao_continua_valendo()
    {
        var ag = await MarcarAsync(Hoje(9).AddDays(3));
        await _agenda.RemarcarAsync(ag.Id, Hoje(11).AddDays(3), null, estadoAoAbrir: EstadoDoHorario.De(ag));
        (await _agenda.ObterAsync(ag.Id))!.DataHora.Should().Be(Hoje(11).AddDays(3));
    }

    // ───────────── O mesmo paciente duas vezes na mesma hora (R14-A1/A2, R24-A1) ─────────────

    [Fact]
    public async Task R14_R24_o_mesmo_paciente_nao_fica_duas_vezes_no_mesmo_horario_do_mesmo_profissional()
    {
        var paciente = await PacienteAsync("Fictício Dois");
        await MarcarAsync(Hoje(14).AddDays(4), paciente, _prof);

        var repetido = () => MarcarAsync(Hoje(14).AddDays(4), paciente, _prof);
        (await repetido.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("já tem horário");

        // Sessões multiprofissionais (outro profissional na mesma janela) continuam valendo:
        // é o que a clínica faz de propósito (AgendaMultiprofissionalTests).
        await MarcarAsync(Hoje(14, 15).AddDays(4), paciente, _outroProf);
    }

    // ───────────── Limites da marcação (R1-A7, R2-A3, R8-A1 da Recepção, R6-A1, R9-A1) ─────────────

    [Fact]
    public async Task Duracao_absurda_e_ano_absurdo_sao_recusados_no_servico()
    {
        var paciente = await PacienteAsync();
        var longa = () => _agenda.AgendarAsync(paciente, Hoje(9).AddDays(5), ModalidadeAtendimento.AcupunturaSimples,
            null, profissionalId: _prof, duracaoMinutos: 6000, particular: true);
        var em2099 = () => _agenda.AgendarAsync(paciente, new DateTime(2099, 12, 31, 9, 0, 0),
            ModalidadeAtendimento.AcupunturaSimples, null, profissionalId: _prof, duracaoMinutos: 30, particular: true);

        await longa.Should().ThrowAsync<InvalidOperationException>();
        await em2099.Should().ThrowAsync<InvalidOperationException>();
        LimitesDaMarcacao.RecusaDaDuracao(30).Should().BeNull();
    }

    // ───────────── Quem já está na clínica (R8-B2, R9-A8, R6-A10, R8-A1 do Clínico; R15-A4) ─────────────

    [Fact]
    public async Task R8_B2_remarcar_para_outro_dia_quem_esta_no_local_e_recusado_e_a_chegada_fica()
    {
        var ag = await MarcarAsync(Hoje(8));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", Hoje(7, 44));

        var remarcar = () => _agenda.RemarcarAsync(ag.Id, Hoje(9).AddDays(1), null, operador: "recepcao");

        (await remarcar.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("está no local");
        var depois = await _agenda.ObterAsync(ag.Id);
        depois!.DataHora.Should().Be(Hoje(8));
        depois.ChegadaEm.Should().Be(Hoje(7, 44));
    }

    [Fact]
    public async Task R8_B2_ajustar_a_hora_no_mesmo_dia_continua_valendo_e_guarda_a_chegada()
    {
        var ag = await MarcarAsync(Hoje(8));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", Hoje(7, 44));

        await _agenda.RemarcarAsync(ag.Id, Hoje(8, 30), null, operador: "recepcao");

        var depois = await _agenda.ObterAsync(ag.Id);
        depois!.DataHora.Should().Be(Hoje(8, 30));
        depois.ChegadaEm.Should().Be(Hoje(7, 44));
    }

    [Fact]
    public async Task R15_A4_desfazer_a_chegada_libera_a_remarcacao_e_fica_na_trilha()
    {
        var ag = await MarcarAsync(Hoje(8));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", Hoje(7, 44));

        await _agenda.VoltarEtapaAsync(ag.Id, "recepcao");
        await _agenda.RemarcarAsync(ag.Id, Hoje(9).AddDays(1), null, operador: "recepcao");

        var depois = await _agenda.ObterAsync(ag.Id);
        depois!.DataHora.Should().Be(Hoje(9).AddDays(1));
        depois.ChegadaEm.Should().BeNull();
        (await _db.Set<EventoAuditoria>().AnyAsync(e => e.Acao == "FilaEtapaVoltada")).Should().BeTrue();
    }

    [Fact]
    public async Task R9_A8_em_atendimento_nao_remarca_para_outro_dia_nem_cancela_e_o_inicio_fica()
    {
        var ag = await MarcarAsync(Hoje(8));
        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", Hoje(7, 44));
        await _agenda.IniciarAtendimentoAsync(ag.Id, "medica", Hoje(8, 2));

        var remarcar = () => _agenda.RemarcarAsync(ag.Id, Hoje(9).AddDays(1), null, operador: "recepcao");
        var cancelar = () => _agenda.CancelarAsync(ag.Id, "recepcao");
        var falta = () => _agenda.MarcarFaltaAsync(ag.Id, "recepcao");

        (await remarcar.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("em atendimento");
        (await cancelar.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("em atendimento");
        await falta.Should().ThrowAsync<InvalidOperationException>();
        var depois = await _agenda.ObterAsync(ag.Id);
        depois!.Status.Should().Be(StatusAgendamento.Agendado);
        depois.InicioAtendimentoEm.Should().Be(Hoje(8, 2));
    }

    [Fact]
    public async Task R6_A10_R8_A1_a_pergunta_do_cancelamento_avisa_registro_de_enfermagem_e_evolucao_em_escrita()
    {
        var ag = await MarcarAsync(Hoje(8));
        var rascunhos = new RascunhosDaSessao(_db);
        (await _agenda.AvisoAntesDeCancelarAsync(ag.Id, rascunhos)).Should().BeNull("sessão sem registro não pede aviso");

        _db.EvolucoesEnfermagem.Add(new EvolucaoEnfermagem
        {
            PacienteId = ag.PacienteId, AgendamentoId = ag.Id, Data = DateOnly.FromDateTime(Hoje(8)),
            Hora = new TimeOnly(7, 44), Texto = "Chegada — PA 130x85 (fictício)", AutorNome = "Enfermagem Teste"
        });
        await _db.SaveChangesAsync();
        (await _agenda.AvisoAntesDeCancelarAsync(ag.Id, rascunhos)).Should().Contain("registro de enfermagem");

        await rascunhos.GuardarAsync(new ChaveDoRascunho(ag.PacienteId, _prof, ag.Id, DateOnly.FromDateTime(Hoje(8))),
            "Evolução em escrita (fictícia)", null, "medica");
        (await _agenda.AvisoAntesDeCancelarAsync(ag.Id, rascunhos)).Should()
            .Contain("registro de enfermagem").And.Contain("evolução sendo escrita");
    }

    // ───────────── A conta em aberto no "Antes de marcar" (R2-A4, R18-A2) ─────────────

    [Fact]
    public async Task R2_A4_o_atraso_da_conta_e_contado_ate_hoje_e_nao_ate_a_data_do_horario()
    {
        var financeiro = new FinanceiroService(_repo);
        var contas = new ContasService(_repo);
        var elegibilidade = new ElegibilidadeService(_repo, new AutorizacaoService(_repo), new ConsentimentoService(_repo),
            new ConsultaService(_repo), new InadimplenciaService(_repo, financeiro), new PacoteService(_repo));
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());

        var emDia = await PacienteAsync("Fictício Três");
        await contas.LancarContaAsync(TipoLancamento.Entrada, "Parcela fictícia", 100m, vencimento: hoje.AddDays(30), pacienteId: emDia);
        (await elegibilidade.ConferirAsync(emDia, new DateOnly(2099, 12, 31))).Alertas
            .Should().NotContain(a => a.Motivo == ImpedimentoElegibilidade.PacienteEmDebito, "a conta ainda não venceu hoje");

        var devedor = await PacienteAsync("Fictício Cinco");
        await contas.LancarContaAsync(TipoLancamento.Entrada, "Sessão fictícia", 100m, vencimento: hoje.AddDays(-20), pacienteId: devedor);
        (await elegibilidade.ConferirAsync(devedor, hoje.AddDays(100))).Alertas
            .Should().ContainSingle(a => a.Motivo == ImpedimentoElegibilidade.PacienteEmDebito)
            .Which.Descricao.Should().Contain("vencida há 20 dia(s)").And.NotContain("O paciente está aqui");
    }

    // ───────────── O comprovante vai para a mão do paciente (R15-A2) ─────────────

    [Fact]
    public async Task R15_A2_a_observacao_interna_nao_vai_no_comprovante()
    {
        var pdf = new AgendaPdfService(_repo, _agenda);
        var semNota = await MarcarAsync(Hoje(10).AddDays(3));
        var comNota = await MarcarAsync(Hoje(11).AddDays(3));
        // Texto que não se comprime (o PDF é compactado): cada trecho é diferente.
        comNota.Observacoes = "Nota interna fictícia: " + string.Join(" ", Enumerable.Range(0, 14).Select(_ => Guid.NewGuid().ToString("N")));
        await _db.SaveChangesAsync();

        var tamanhoSem = (await pdf.ComprovanteAsync(semNota.Id)).Length;
        var tamanhoCom = (await pdf.ComprovanteAsync(comNota.Id)).Length;

        // A coluna tem teto de 500 (o Postgres recusa mais). ~480 caracteres aleatórios impressos
        // aumentariam o PDF em bem mais de 150 bytes; sem a nota, os dois comprovantes só diferem
        // no que muda de um horário para o outro (a hora).
        comNota.Observacoes.Length.Should().BeLessThanOrEqualTo(500);
        Math.Abs(tamanhoCom - tamanhoSem).Should().BeLessThan(150);
    }

    // ───────────── Maquininha em lista, não em texto livre (R34-A2) ─────────────

    [Fact]
    public void R34_A2_maquininha_e_bandeira_saem_do_catalogo_do_Financeiro()
    {
        var hoje = new DateOnly(2026, 12, 11);
        TaxaCartao Taxa(string adq, string? band = null, bool ativa = true, DateOnly? ate = null) =>
            new() { Adquirente = adq, Bandeira = band, Ativa = ativa, VigenteAte = ate, Percentual = 2m };
        var catalogo = new[]
        {
            Taxa("Stone"), Taxa("stone ", "Visa"), Taxa("Stone", "Master"),
            Taxa("Cielo"), Taxa("Rede", ativa: false), Taxa("GetNet", ate: hoje.AddDays(-1)),
        };

        // Sem repetir "Stone"/"stone ", sem a inativa e sem a vencida: o que a clínica tem hoje.
        MaquininhasNaTela.Adquirentes(catalogo, hoje).Should().Equal("Cielo", "Stone");
        MaquininhasNaTela.Bandeiras(catalogo, "STONE", hoje).Should().Equal("Master", "Visa");
        MaquininhasNaTela.Bandeiras(catalogo, "Cielo", hoje).Should().BeEmpty();
        MaquininhasNaTela.Bandeiras(catalogo, null, hoje).Should().BeEmpty();

        // Quem não edita preserva: o valor já gravado continua na lista mesmo fora do catálogo.
        MaquininhasNaTela.Adquirentes(catalogo, hoje, "Rede").Should().Equal("Cielo", "Rede", "Stone");
        MaquininhasNaTela.Escolha("").Should().BeNull();
        MaquininhasNaTela.Escolha(" Stone ").Should().Be("Stone");
    }

    // ───────────── Busca de paciente: telefone e acento (R1-A1/R1-A10, R1-A2/R7-A1) ─────────────

    [Fact]
    public async Task R1_A1_R7_A1_busca_por_telefone_e_sem_acento()
    {
        Paciente Ficha(string nome, string cpf, string tel) =>
            new() { Nome = nome, Documento = cpf, Telefone = tel, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.AddRange(
            Ficha("HOMOLOGAÇÃO Fictício 5", "11111111111", "(22) 90000-0005"),
            Ficha("Ana Fictícia", "55555555555", "(22) 90000-0001"),
            Ficha("Beto Ficticio", "22222222222", "(21) 98888-7777"));
        await _db.SaveChangesAsync();

        async Task<IEnumerable<string>> Busca(string termo) => (await _repo.BuscarPacientesAsync(termo)).Select(p => p.Nome);

        // O dígito do nome não casa mais com o CPF dos outros, e o acento não separa.
        (await Busca("ficticio 5")).Should().Equal("HOMOLOGAÇÃO Fictício 5");
        (await Busca("homologacao")).Should().Equal("HOMOLOGAÇÃO Fictício 5");
        (await Busca("fictic")).Should().HaveCount(3);
        (await Busca("FICTÍCIA")).Should().Equal("Ana Fictícia");

        // O telefone acha, em qualquer formato.
        foreach (var t in new[] { "90000-0005", "(22) 90000-0005", "22900000005", "022 90000-0005" })
            (await Busca(t)).Should().Equal(new[] { "HOMOLOGAÇÃO Fictício 5" }, t);

        // O CPF continua achando, com ou sem pontos.
        (await Busca("555.555.555-55")).Should().Equal("Ana Fictícia");
    }

    [Fact]
    public void R1_A6_R2_A1_R31_A1_dia_que_ja_passou_pede_confirmacao()
    {
        var agora = new DateTime(2026, 12, 11, 10, 0, 0);
        LimitesDaMarcacao.PerguntaDataPassada(new DateTime(2026, 12, 10, 15, 0, 0), agora)
            .Should().Contain("10/12/2026").And.Contain("já passou");
        LimitesDaMarcacao.PerguntaDataPassada(new DateTime(2025, 12, 11, 9, 0, 0), agora).Should().NotBeNull();
        // Hoje, mesmo num horário que já passou (encaixe de quem chegou), não pergunta.
        LimitesDaMarcacao.PerguntaDataPassada(new DateTime(2026, 12, 11, 8, 0, 0), agora).Should().BeNull();
        LimitesDaMarcacao.PerguntaDataPassada(new DateTime(2026, 12, 12, 8, 0, 0), agora).Should().BeNull();
    }
    [Fact]
    public void R6_A1_R9_A1_data_extrema_na_agenda_nao_estoura()
    {
        var fim = new DateOnly(9999, 12, 31);
        DataDaAgenda.Valida(fim).Should().BeFalse();
        DataDaAgenda.Valida(new DateOnly(2026, 12, 11)).Should().BeTrue();
        DataDaAgenda.Andar(DataDaAgenda.Maxima, 1).Should().Be(DataDaAgenda.Maxima);
        DataDaAgenda.Andar(DataDaAgenda.Minima, -7).Should().Be(DataDaAgenda.Minima);
        DataDaAgenda.Andar(fim, 1).Should().Be(DataDaAgenda.Maxima);
        DataDaAgenda.Andar(DateOnly.MinValue, -1).Should().Be(DataDaAgenda.Minima);
        DataDaAgenda.Andar(new DateOnly(2026, 12, 31), 1).Should().Be(new DateOnly(2027, 1, 1));
    }

    [Fact]
    public void R19_A1_duracao_com_letras_nao_promete_30_min_no_resumo()
    {
        foreach (var ruim in new[] { "HML", "abc", "-5", "0" })
        {
            AtendimentoDoBalcaoNaTela.DuracaoInvalida(ruim).Should().BeTrue(ruim);
            AtendimentoDoBalcaoNaTela.ResumoDaDuracao(ruim, null).Should().Be("duração inválida");
        }
        AtendimentoDoBalcaoNaTela.DuracaoInvalida(null).Should().BeFalse();
        AtendimentoDoBalcaoNaTela.DuracaoInvalida("  ").Should().BeFalse();
        AtendimentoDoBalcaoNaTela.ResumoDaDuracao("45", null).Should().Be("45 min");
        AtendimentoDoBalcaoNaTela.ResumoDaDuracao("", null).Should().Be($"{Agendamento.DuracaoPadraoMinutos} min");
    }
    [Fact]
    public void R22_A1_salvar_cadastro_aberto_antes_da_mudanca_de_outra_aba_e_recusado()
    {
        var p = new Paciente { Id = 5, Nome = "HOMOLOGAÇÃO Fictício 5", Telefone = "(22) 90000-0005", Observacoes = "x" };
        var abaA = RetratoDoCadastro.De(p);

        RetratoDoCadastro.RecusaPorMudancaDeOutro(abaA, p).Should().BeNull();

        // A aba B corrigiu o telefone e gravou.
        p.Telefone = "(22) 90000-0055";
        RetratoDoCadastro.RecusaPorMudancaDeOutro(abaA, p)
            .Should().Contain("Outra pessoa mudou este cadastro").And.Contain("(telefone)");

        p.Observacoes = "y";
        RetratoDoCadastro.CamposMudados(abaA, RetratoDoCadastro.De(p)).Should().Equal("telefone", "observações");
        RetratoDoCadastro.RecusaPorMudancaDeOutro(null, p).Should().BeNull(); // cadastro novo
    }
    // ───────────── Lista de espera (R1-A11, R23-A1) ─────────────

    [Fact]
    public async Task R1_A11_janela_da_lista_de_espera_toda_no_passado_e_recusada()
    {
        var paciente = await PacienteAsync("Fictício 5");
        var lista = new ListaEsperaService(_repo, _agenda);
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());

        var vencida = () => lista.AdicionarAsync(paciente, _prof, disponivelDe: hoje.AddDays(-40), disponivelAte: hoje.AddDays(-36));
        (await vencida.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("já passou");

        (await lista.AdicionarAsync(paciente, _prof, disponivelDe: hoje, disponivelAte: hoje.AddDays(20))).Id.Should().BePositive();
    }

    [Fact]
    public async Task R23_A1_chamar_o_mesmo_pedido_em_duas_abas_marca_um_horario_so()
    {
        var paciente = await PacienteAsync("Fictício 5");
        var listaA = new ListaEsperaService(_repo, _agenda);
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());
        var pedido = await listaA.AdicionarAsync(paciente, _prof, disponivelDe: hoje, disponivelAte: hoje.AddDays(20));

        // A aba B: outro contexto (outra sessão), que já leu o pedido como "Aguardando".
        using var dbB = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        var repoB = new ClinicaRepositorio(dbB);
        var listaB = new ListaEsperaService(repoB, new AgendaService(repoB, new AtendimentoService(repoB)));
        (await repoB.ObterListaEsperaAsync(pedido.Id))!.Status.Should().Be(StatusListaEspera.Aguardando);

        await listaA.ChamarAsync(pedido.Id, Hoje(9).AddDays(3), ModalidadeAtendimento.AcupunturaSimples, _prof,
            duracaoMinutos: 30, particular: true);
        var abaB = () => listaB.ChamarAsync(pedido.Id, Hoje(9).AddDays(4), ModalidadeAtendimento.AcupunturaSimples, _prof,
            duracaoMinutos: 30, particular: true);

        (await abaB.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("já foi chamado");
        (await _db.Agendamentos.CountAsync(a => a.PacienteId == paciente)).Should().Be(1);
    }

    [Fact]
    public async Task R23_A1_marcacao_recusada_devolve_o_pedido_a_lista()
    {
        var paciente = await PacienteAsync("Fictício 5");
        var lista = new ListaEsperaService(_repo, _agenda);
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());
        var pedido = await lista.AdicionarAsync(paciente, _prof, disponivelDe: hoje, disponivelAte: hoje.AddDays(20));

        var longa = () => lista.ChamarAsync(pedido.Id, Hoje(9).AddDays(3), ModalidadeAtendimento.AcupunturaSimples, _prof,
            duracaoMinutos: 6000, particular: true);
        await longa.Should().ThrowAsync<InvalidOperationException>();

        _db.ChangeTracker.Clear();
        (await _db.ListaEspera.SingleAsync(l => l.Id == pedido.Id)).Status.Should().Be(StatusListaEspera.Aguardando);
    }
    [Fact]
    public void R15_A3_chamar_da_lista_de_espera_nao_vem_com_pagamento_marcado()
    {
        AgendamentoNaTela.ReceberAgoraDePartida(edicao: false, podeReceber: true, daListaDeEspera: true).Should().BeFalse();
        AgendamentoNaTela.ReceberAgoraDePartida(edicao: false, podeReceber: true, daListaDeEspera: false).Should().BeTrue();
        AgendamentoNaTela.ReceberAgoraDePartida(edicao: true, podeReceber: true, daListaDeEspera: false).Should().BeFalse();
        AgendamentoNaTela.ReceberAgoraDePartida(edicao: false, podeReceber: false, daListaDeEspera: false).Should().BeFalse();
    }

    [Fact]
    public void R15_A1_venda_de_pacote_que_ja_nasce_vencido_pergunta_antes()
    {
        var hoje = new DateOnly(2026, 12, 11);
        var umDia = new OpcaoDePacote(1, "2 sessões", 100m, ValidadeDias: 1);

        // O passo a passo do achado: vale 1 dia, compra em 01/12 → venceu em 02/12.
        PacotesNaTela.PerguntaPacoteJaVencido(umDia, new DateOnly(2026, 12, 1), hoje)
            .Should().Contain("02/12/2026").And.Contain("Expirado");
        PacotesNaTela.PerguntaPacoteJaVencido(umDia, new DateOnly(2026, 12, 10), hoje).Should().BeNull("vence hoje, ainda vale");
        PacotesNaTela.PerguntaPacoteJaVencido(umDia, hoje, hoje).Should().BeNull();
        PacotesNaTela.PerguntaPacoteJaVencido(umDia with { ValidadeDias = null }, new DateOnly(2020, 1, 1), hoje)
            .Should().BeNull("pacote sem prazo não vence");
        PacotesNaTela.PerguntaPacoteJaVencido(null, new DateOnly(2020, 1, 1), hoje).Should().BeNull();
    }

    [Theory]
    [InlineData(StatusPacote.Expirado, true)]
    [InlineData(StatusPacote.Esgotado, true)]
    [InlineData(StatusPacote.Ativo, true)]
    [InlineData(StatusPacote.Cancelado, false)]
    public void R16_A2_venda_expirada_ou_esgotada_pode_ser_cancelada(StatusPacote situacao, bool cancelavel)
    {
        var saldo = new SaldoPacote(5, 7, "Fictício 5", "2 sessões", TipoPacote.Sessoes, situacao,
            2, 0, 2, 100m, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2));
        var linha = PacotesNaTela.LinhaDe(saldo);

        linha.Cancelavel.Should().Be(cancelavel);
        var dica = PacotesNaTela.DicaDeCancelar(linha, podeCancelar: true);
        if (situacao == StatusPacote.Cancelado) dica.Should().Contain("já foi cancelada");
        else if (situacao != StatusPacote.Ativo) dica.Should().Contain("parcelas ainda a receber caem junto");
        PacotesNaTela.DicaDeCancelar(linha, podeCancelar: false).Should().Contain("Financeiro");
    }

    [Fact]
    public async Task R16_A2_cancelar_pacote_vencido_derruba_a_cobranca()
    {
        var paciente = await PacienteAsync("Fictício 5");
        var pacotes = new PacoteService(_repo);
        var vencido = await pacotes.RegistrarVendaAsync(new PacotePaciente
        {
            PacienteId = paciente, Nome = "2 sessões", Tipo = TipoPacote.Sessoes, SessoesContratadas = 2,
            Valor = 100m, DataCompra = new DateOnly(2026, 12, 1), ValidoAte = new DateOnly(2026, 12, 2)
        });

        await pacotes.CancelarAsync(vencido.Id, "vendido com a data errada", "hml.gerente");

        _db.ChangeTracker.Clear();
        (await _db.PacotesPaciente.SingleAsync(p => p.Id == vencido.Id)).CanceladoEm.Should().NotBeNull();
        // R2-A6: a lista relida depois do cancelamento já mostra "Cancelado", e a cobrança some.
        var linha = (await pacotes.VendidosAsync(new DateOnly(2026, 12, 11))).Single(v => v.PacoteId == vencido.Id);
        linha.Situacao.Should().Be(StatusPacote.Cancelado);
        PacotesNaTela.LinhaDe(linha).Cancelavel.Should().BeFalse();
    }

    [Fact]
    public async Task R1_A12_catalogo_de_pacote_com_numero_absurdo_e_recusado()
    {
        var pacotes = new PacoteService(_repo);
        PacoteCatalogo Absurdo(int? sessoes = 2, decimal valor = 100m, int? validade = 30) => new()
        {
            Nome = "HML absurdo", Tipo = TipoPacote.Sessoes, SessoesIncluidas = sessoes, Valor = valor,
            ValidadeDias = validade, Ativo = true
        };

        (await FluentActions.Awaiting(() => pacotes.SalvarCatalogoAsync(Absurdo(sessoes: 99999)))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(TetosDoParticular.RecusaSessoes);
        (await FluentActions.Awaiting(() => pacotes.SalvarCatalogoAsync(Absurdo(valor: 99_999_999_999m)))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(TetosDoParticular.RecusaValor);
        (await FluentActions.Awaiting(() => pacotes.SalvarCatalogoAsync(Absurdo(validade: 999999)))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(TetosDoParticular.RecusaValidade);

        var normal = await pacotes.SalvarCatalogoAsync(Absurdo(sessoes: 10, valor: 1500m, validade: 180));
        normal.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task R1_A13_preco_bilionario_ou_vigencia_em_2099_e_recusado()
    {
        var precos = new PrecoParticularService(_repo);
        PrecoParticular Preco(decimal valor, DateOnly? de = null) => new()
        {
            ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples), Valor = valor, VigenteDe = de, Ativo = true
        };

        (await FluentActions.Awaiting(() => precos.SalvarAsync(Preco(999_999_999m)))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(TetosDoParticular.RecusaValor);
        (await FluentActions.Awaiting(() => precos.SalvarAsync(Preco(200m, new DateOnly(2099, 1, 1))))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("2 anos à frente");

        (await precos.SalvarAsync(Preco(200m, DateOnly.FromDateTime(DateTime.Today).AddMonths(1)))).Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public void R16_A1_declaracao_para_quem_faltou_ou_sem_horario_pergunta_antes()
    {
        var dia = new DateOnly(2026, 12, 11);
        Agendamento H(StatusAgendamento status, DateTime? chegada = null) => new() { Status = status, ChegadaEm = chegada };

        RegraDoComparecimento.PerguntaAntesDeEmitir([H(StatusAgendamento.Faltou)], dia).Should().Contain("FALTOU");
        RegraDoComparecimento.PerguntaAntesDeEmitir([H(StatusAgendamento.Cancelado)], dia).Should().Contain("CANCELADO");
        RegraDoComparecimento.PerguntaAntesDeEmitir([], dia).Should().Contain("não tem horário");
        RegraDoComparecimento.PerguntaAntesDeEmitir([H(StatusAgendamento.Agendado)], dia).Should().Contain("chegada");

        RegraDoComparecimento.PerguntaAntesDeEmitir([H(StatusAgendamento.Agendado, new DateTime(2026, 12, 11, 9, 0, 0))], dia).Should().BeNull();
        RegraDoComparecimento.PerguntaAntesDeEmitir([H(StatusAgendamento.Realizado)], dia).Should().BeNull();
        RegraDoComparecimento.PerguntaAntesDeEmitir([H(StatusAgendamento.Faltou), H(StatusAgendamento.Realizado)], dia).Should().BeNull();
    }

    [Fact]
    public async Task R1_A9_declaracao_de_comparecimento_em_dia_futuro_e_recusada()
    {
        var paciente = await PacienteAsync("Fictício 3");
        var documentos = new DocumentoClinicoService(_repo, new ProntuarioService(_repo), new ConsentimentoService(_repo));
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());

        var em2099 = () => documentos.EmitirAsync(new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.Comparecimento, PacienteId = paciente, ProfissionalId = _prof, Data = hoje,
            PeriodoInicio = new DateOnly(2099, 12, 31), HoraChegada = new TimeOnly(18, 0), HoraSaida = new TimeOnly(19, 0)
        });
        (await em2099.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(RegraDoComparecimento.RecusaDiaFuturo);

        // Sem horário naquele dia, a tela pergunta (R4-A1: o fictício 4 nunca veio).
        (await documentos.PerguntaDoComparecimentoAsync(paciente, hoje)).Should().Contain("não tem horário");
    }
}
