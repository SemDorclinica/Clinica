using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Crm.Bridge;
using Clinica.Crm.Contracts;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O CASAL nas confirmações (dez/2026, fatia 3 do desenho v2.3). As regras:
/// 1. UMA mensagem por casal, no telefone da titular, "de vocês dois" — a linha da rodada é uma só;
/// 2. a resposta de qualquer um vale para os dois horários (balcão, CRM e o sino);
/// 3. o sino avisa uma vez por casal, com "Titular + Parceiro";
/// 4. pelo CRM, "cancelar" e "remarcar" do casal viram PEDIDO, mesmo com o cancelamento automático ligado.
/// Nomes e telefones fictícios.
/// </summary>
public sealed class CasalConfirmacaoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public CasalConfirmacaoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private static DateTime AmanhaEmSaoPaulo()
        => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).DateTime.AddHours(23);

    private async Task<(Agendamento Titular, Agendamento Parceiro)> CasalAsync()
    {
        var quando = AmanhaEmSaoPaulo();
        var t = new Paciente { Nome = "Talita dos Santos Ficticia", Telefone = "(11) 99999-0101" };
        var p = new Paciente { Nome = "Marcos Ficticio", Telefone = "(11) 99999-0202" };
        _db.Pacientes.AddRange(t, p);
        var casal = Guid.NewGuid().ToString("N");
        var a = new Agendamento { Paciente = t, DataHora = quando, CasalId = casal, CasalTitular = true };
        var b = new Agendamento { Paciente = p, DataHora = quando, CasalId = casal, CasalTitular = false };
        _db.Agendamentos.AddRange(a, b);
        await _db.SaveChangesAsync();
        return (a, b);
    }

    private ClinicAgendaBridge Ponte(bool cancelamentoAutomatico = false)
        => new(_db, new AgendaService(_repo, new AtendimentoService(_repo)), new BridgeOptions(CancelEnabled: cancelamentoAutomatico));

    private static ClinicDecision Comando(Agendamento a, string decisao)
        => new(Guid.NewGuid().ToString("N"), a.Id, ClinicAgendaBridge.Revision(a), ClinicAgendaBridge.Phone(a.Paciente!.Telefone), decisao, "teste-casal");

    // D253: o par recebe a mesma resposta pelo mesmo caminho — o segundo clique também não vira "WhatsApp enviado" nele.
    [Fact]
    public async Task D253_responder_duas_vezes_sem_aviso_deixa_os_dois_do_casal_sem_aviso()
    {
        var (t, p) = await CasalAsync();
        var campanhas = new CampanhaService(_repo);
        await campanhas.RegistrarRespostaDoHorarioAsync(t.Id, "confirmou");
        await Task.Delay(20);
        await campanhas.RegistrarRespostaDoHorarioAsync(t.Id, RodadaDeConfirmacao.RespostaRemarcar);

        foreach (var id in new[] { t.Id, p.Id })
        {
            var contato = (await _repo.ContatoDeConfirmacaoDoAgendamentoAsync(id))!;
            contato.Comentario.Should().Be(RodadaDeConfirmacao.RespostaRemarcar);
            ConfirmacoesNaTela.RespondeuSemAviso(contato).Should().BeTrue();
        }
    }

    // ==================== A ponte do CRM ====================

    [Fact]
    public async Task O_snapshot_leva_o_casal_com_o_papel_e_os_dois_nomes()
    {
        var (t, p) = await CasalAsync();
        var lista = (await Ponte().Snapshot(default)).Appointments;
        var dela = lista.Single(x => x.Id == t.Id);
        var dele = lista.Single(x => x.Id == p.Id);
        dela.CoupleId.Should().Be(t.CasalId);
        dela.CoupleRole.Should().Be("holder");
        dele.CoupleRole.Should().Be("partner");
        dela.CoupleNames.Should().Be("Talita dos Santos Ficticia + Marcos");
        dele.CoupleNames.Should().Be(dela.CoupleNames);
    }

    [Fact]
    public async Task Fora_de_casal_a_revisao_nao_muda_e_o_casal_entra_nela()
    {
        var (t, _) = await CasalAsync();
        var antes = ClinicAgendaBridge.Revision(t);
        t.CasalTitular = false;
        ClinicAgendaBridge.Revision(t).Should().NotBe(antes, "trocar a titular invalida um lembrete em voo");

        var sozinho = new Agendamento { Id = 9, PacienteId = 1, DataHora = new DateTime(2026, 12, 9, 9, 0, 0) };
        var revisao = ClinicAgendaBridge.Revision(sozinho);
        ClinicAgendaBridge.CoupleRole(sozinho).Should().BeNull();
        sozinho.CasalTitular = null;
        ClinicAgendaBridge.Revision(sozinho).Should().Be(revisao);
    }

    [Fact]
    public async Task Confirmar_pelo_CRM_confirma_os_dois_horarios()
    {
        var (t, p) = await CasalAsync();
        (await Ponte().Decide(Comando(t, "confirm"), default)).Status.Should().Be("confirmed");
        var contatos = await _db.Contatos.ToListAsync();
        contatos.Should().HaveCount(2);
        contatos.Should().OnlyContain(c => c.Status == StatusContato.Respondido
            && c.Comentario == RodadaDeConfirmacao.RespostaConfirmouPeloWhatsApp);
        contatos.Select(c => c.AgendamentoId).Should().BeEquivalentTo(new int?[] { t.Id, p.Id });
        t.Status.Should().Be(StatusAgendamento.Agendado);
        p.Status.Should().Be(StatusAgendamento.Agendado);
    }

    [Fact]
    public async Task O_lembrete_enviado_marca_os_dois_horarios()
    {
        var (t, _) = await CasalAsync();
        await Ponte().Decide(Comando(t, "notified"), default);
        (await _db.Contatos.ToListAsync()).Should().HaveCount(2)
            .And.OnlyContain(c => c.Status == StatusContato.Enviado && c.EnviadoPor == RodadaDeConfirmacao.LembreteAutomatico);
    }

    [Fact]
    public async Task Cancelar_do_casal_vira_pedido_mesmo_com_o_cancelamento_automatico()
    {
        var (t, p) = await CasalAsync();
        await Ponte(cancelamentoAutomatico: true).Decide(Comando(p, "cancel"), default);
        t.Status.Should().Be(StatusAgendamento.Agendado);
        p.Status.Should().Be(StatusAgendamento.Agendado);
        (await _db.Contatos.ToListAsync()).Should().HaveCount(2)
            .And.OnlyContain(c => c.Comentario == RodadaDeConfirmacao.RespostaCancelar);
    }

    // ==================== O balcão ====================

    [Fact]
    public async Task A_resposta_registrada_no_balcao_vale_para_os_dois()
    {
        var (t, p) = await CasalAsync();
        var campanhas = new CampanhaService(_repo);
        await campanhas.RegistrarRespostaDoHorarioAsync(t.Id, RodadaDeConfirmacao.RespostaRemarcar);
        var doOutro = await _repo.ContatoDeConfirmacaoDoAgendamentoAsync(p.Id);
        doOutro.Should().NotBeNull();
        doOutro!.Status.Should().Be(StatusContato.Respondido);
        doOutro.Comentario.Should().Be(RodadaDeConfirmacao.RespostaRemarcar);
    }

    [Fact]
    public async Task Fora_de_casal_a_resposta_nao_cria_contato_em_outro_horario()
    {
        var p = new Paciente { Nome = "Pessoa Ficticia", Telefone = "(11) 99999-0303" };
        _db.Pacientes.Add(p);
        var a = new Agendamento { Paciente = p, DataHora = AmanhaEmSaoPaulo() };
        _db.Agendamentos.Add(a);
        await _db.SaveChangesAsync();
        await new CampanhaService(_repo).RegistrarRespostaDoHorarioAsync(a.Id, RodadaDeConfirmacao.RespostaRemarcar);
        (await _db.Contatos.CountAsync()).Should().Be(1);
    }

    // ==================== A rodada e a mensagem ====================

    [Fact]
    public void A_rodada_mostra_o_casal_numa_linha_so_no_nome_da_titular()
    {
        var dia = new DateOnly(2026, 12, 9);
        ContatoCampanha Contato(int id, string nome, bool titular) => new()
        {
            Id = id, PacienteId = id, Status = StatusContato.Pendente, Canal = CanalContato.WhatsApp,
            Paciente = new Paciente { Id = id, Nome = nome, Telefone = "(11) 99999-0" + id.ToString("000") },
            AgendamentoId = 100 + id,
            Agendamento = new Agendamento { Id = 100 + id, DataHora = dia.ToDateTime(new TimeOnly(9, 0)), CasalId = "c1", CasalTitular = titular }
        };
        var linhas = ConfirmacoesNaTela.Montar(new[] { Contato(2, "Marcos Ficticio", false), Contato(1, "Talita dos Santos Ficticia", true) }, dia);
        linhas.Should().ContainSingle();
        linhas[0].Paciente.Should().Be("Talita dos Santos Ficticia + Marcos");
        linhas[0].DoCasal.Should().BeTrue();
        linhas[0].Parceiro.Should().Be("Marcos Ficticio");
        ConfirmacoesNaTela.PerguntaDeDispensar(linhas[0])
            .Should().StartWith("Por que Talita dos Santos Ficticia + Marcos (09:00) não serão avisados?");
        ConfirmacoesNaTela.PerguntaDeDispensar(linhas[0] with { Parceiro = null })
            .Should().Contain("não será avisado?");
    }

    [Fact]
    public void A_mensagem_do_casal_fala_com_os_dois()
    {
        var hoje = new DateOnly(2026, 12, 8);
        var texto = MensagensDeContato.ConfirmacaoDoCasal("Talita dos Santos", "Marcos Ficticio", new DateTime(2026, 12, 9, 15, 0, 0), hoje);
        texto.Should().StartWith("Olá, Talita! Estamos confirmando a consulta de vocês dois (Talita e Marcos) amanhã");
        texto.Should().Contain("é só responder por aqui");
    }

    // ==================== O modelo do WhatsApp da clínica ====================

    [Fact]
    public void O_modelo_de_confirmacao_do_casal_chama_os_dois_pelo_nome()
    {
        // A 1ª mensagem pelo WhatsApp da clínica é um modelo aprovado pela Meta: "Olá, {{1}}! … agendada para {{2}}".
        var confirmacao = new AppTemplate("semdor_confirmacao_24h", "pt_BR", "APPROVED",
            "Olá, {{1}}! Sua consulta na Clínica SemDor está agendada para {{2}}.", 2, true, "", [], "UTILITY");
        var documento = new AppTemplate("documento_pronto", "pt_BR", "APPROVED",
            "Olá, {{1}}! O seu {{2}} está pronto.", 2, true, "", [], "UTILITY");
        var hoje = new DateOnly(2026, 12, 8);
        var casal = new ContextoDoModelo("Talita dos Santos Prado", hoje, ModalidadeAtendimento.Consulta,
            new DateTime(2026, 12, 9, 16, 0, 0), Parceiro: "Marcos Prado Lima");

        ModeloDoWhatsApp.Sugestoes(confirmacao, casal).Select(v => v.Valor)
            .Should().Equal("Talita e Marcos", "amanhã às 16:00");
        ModeloDoWhatsApp.Sugestoes(documento, casal)[0].Valor.Should().Be("Talita", "o documento é de uma pessoa só");
        ModeloDoWhatsApp.Sugestoes(confirmacao, casal with { Parceiro = null })[0].Valor.Should().Be("Talita");
    }

    [Fact]
    public async Task O_proximo_horario_da_conversa_sabe_quem_e_o_parceiro()
    {
        var (t, p) = await CasalAsync();
        var marcados = await _repo.AgendamentosDoCasalAsync(t.CasalId!);
        var agora = new DateTimeOffset(DateTime.Now);
        var horarios = WhatsAppDaRecepcaoService.Horarios(marcados.Where(a => a.Id == t.Id), [], agora,
            new Dictionary<string, string> { [t.CasalId!] = p.Paciente!.Nome });
        horarios.Single().Parceiro.Should().Be("Marcos Ficticio");
        WhatsAppDaRecepcaoService.Horarios(marcados.Where(a => a.Id == t.Id), [], agora).Single().Parceiro.Should().BeNull();
    }

    // ==================== O sino ====================

    [Fact]
    public void O_sino_avisa_uma_vez_por_casal_com_os_dois_nomes()
    {
        var agora = new DateTime(2026, 10, 15, 10, 0, 0);
        var sessao = new DateTime(2026, 10, 16, 9, 0, 0);
        ContatoParaAvisoDeConfirmacao C(int id, string nome, bool titular) => new(id, nome, sessao, null, StatusContato.Respondido, true,
            agora.AddHours(-5), agora.AddMinutes(-10), RodadaDeConfirmacao.RespostaCancelar, "c1", titular);
        var avisos = AvisosDeConfirmacao.Decidir(new[] { C(2, "Marcos Ficticio", false), C(1, "Talita dos Santos", true) }, agora, agora.Date);
        avisos.Should().ContainSingle();
        avisos[0].AgendamentoId.Should().Be(1);
        avisos[0].Paciente.Should().Be("Talita dos Santos + Marcos");
    }
}
