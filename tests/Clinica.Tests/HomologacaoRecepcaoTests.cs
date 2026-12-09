using Clinica.Application.Modelos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Os achados de "Atrapalha" e "Detalhe" da homologação da Recepção no portal (dez/2026). Cada teste
/// cita o código do item no relatório (homologacao-portal/recepcao.md). Só dados fictícios.
/// </summary>
public class HomologacaoRecepcaoTests
{
    // ── A1: cancelar a linha de um casal cancela os dois, e a pergunta tem de dizer isso ──────────

    [Fact]
    public void A1_a_pergunta_do_cancelar_na_linha_do_casal_cita_os_dois()
    {
        var p = CasalNaTela.PerguntaCancelarNaLinha("Ana Teste", "Beto Exemplo", "09:00–10:00");
        p.Should().Contain("Ana").And.Contain("Beto").And.Contain("Os dois saem da agenda");
    }

    [Fact]
    public void A1_sem_o_nome_do_parceiro_a_pergunta_ainda_diz_que_e_casal()
    {
        var p = CasalNaTela.PerguntaCancelarNaLinha("Ana Teste", null, "09:00–10:00");
        p.Should().Contain("casal de Ana Teste").And.Contain("Os dois saem da agenda");
        CasalNaTela.FeitoCancelarCasal("Ana Teste", null).Should().Contain("Os dois saíram da agenda");
        CasalNaTela.FeitoCancelarCasal("Ana Teste", "Beto Exemplo").Should().Contain("Beto");
    }

    // ── A3: a porta "Meu dia" só aparece para quem o portal deixa entrar no Meu dia ────────────────

    private static UsuarioSistema U(PerfilAcesso p, int? profissional = null) => new()
    {
        Id = 1, Login = "teste", Perfil = p, Ativo = true, DeveTrocarSenha = false,
        ProfissionalId = profissional,
    };

    [Fact]
    public void A3_a_recepcao_colhe_assinatura_mas_nao_ve_a_porta_Meu_dia()
    {
        var recepcao = U(PerfilAcesso.Recepcao);
        AcessoAoPortal.PodePosto(recepcao, atendimentoHabilitado: true).Should().BeTrue("ela colhe assinatura no posto");
        AcessoAoPortal.PodeMeuDia(recepcao, atendimentoHabilitado: true).Should().BeFalse(
            "o Meu dia do portal recusa quem não atende, e a porta levava à tela de entrada");
    }

    [Fact]
    public void A3_quem_atende_ve_a_porta_so_com_o_atendimento_ligado()
    {
        var medico = U(PerfilAcesso.Gerente, profissional: 7);
        AcessoAoPortal.PodeMeuDia(medico, atendimentoHabilitado: true)
            .Should().Be(PoliticaAtendimentoTablet.PodeUsarPosto(medico));
        AcessoAoPortal.PodeMeuDia(medico, atendimentoHabilitado: false).Should().BeFalse();
    }

    // ── D7: "Marcar falta" num horário que ainda não chegou ───────────────────────────────────────

    private static CartaoDaGrade Cartao(DateTime quando) => new()
    {
        AgendamentoId = 1, PacienteId = 1, ProfissionalId = 1, SerieId = null,
        Faixa = "09:00–10:00", Paciente = "Ana Teste", DataHora = quando, Fim = quando.AddHours(1),
        Modalidade = "Acupuntura", ModalidadeFamilia = ModalidadeAtendimento.AcupunturaSimples, Sala = "",
        Profissional = "Dra. Exemplo", StatusRotulo = "Agendado", Situacao = StatusAgendamento.Agendado,
        Etapa = default, EhEncaixe = false, EhRetornoDoSegundoCodigo = false, VeioDaListaEspera = false,
        Lancamento = "", EmAberto = true, ForaDoDia = false,
    };

    [Fact]
    public void D7_falta_so_no_dia_ou_depois()
    {
        var hoje = new DateOnly(2026, 12, 9);
        Cartao(new DateTime(2026, 12, 9, 9, 0, 0)).PodeFaltar(hoje).Should().BeTrue();
        Cartao(new DateTime(2026, 12, 8, 9, 0, 0)).PodeFaltar(hoje).Should().BeTrue();
        Cartao(new DateTime(2026, 12, 10, 9, 0, 0)).PodeFaltar(hoje).Should().BeFalse();
        CartaoDaGrade.DicaFaltaFutura.Should().Contain("Cancelar horário");
    }

    // ── A4: a nota do Documentos só promete a 2ª via a quem "O que já saiu" mostra ────────────────

    [Fact]
    public void A4_sem_prontuario_a_nota_nao_manda_procurar_em_O_que_ja_saiu()
    {
        CentralDeDocumentosNaTela.NotaDosPapeisDeQuemAssina(veProntuario: false).Should().NotContain("O que já saiu");
        CentralDeDocumentosNaTela.NotaDosPapeisDeQuemAssina(veProntuario: true).Should().Contain("O que já saiu");
        // A regra que a nota descreve: esses papéis pedem o prontuário para aparecer na lista.
        PerfisAcesso.Padrao(PerfilAcesso.Recepcao).HasFlag(Permissao.VerProntuario).Should().BeFalse();
    }
}
