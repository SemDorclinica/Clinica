using Clinica.Application.Servicos;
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

    // ── D4: horário particular não promete guia no aviso final ───────────────────────────────────

    [Fact]
    public void D4_marcacao_particular_nao_promete_guia()
    {
        var quando = new DateTime(2026, 12, 10, 10, 0, 0);
        AtendimentoDoBalcaoNaTela.DesfechoDaMarcacao(quando, atendimentoRegistrado: false, particular: true)
            .Should().Contain("Atendimento particular").And.NotContain("guia");
        AtendimentoDoBalcaoNaTela.DesfechoDaMarcacao(quando, atendimentoRegistrado: false).Should().NotContain("guia");
    }

    // ── D8: comprovante do casal — nomes no mesmo formato e PDF sem espaço nem acento ─────────────

    [Fact]
    public void D8_comprovante_do_casal_e_nome_do_pdf()
    {
        CasalNaTela.CasalDoComprovante("Ana Fictícia Lima", "Beto Exemplo").Should().Be("o casal Ana e Beto");
        AtendimentoDoBalcaoNaTela.NomeDoComprovante("o casal Ana e Beto", new DateTime(2026, 12, 10, 9, 0, 0))
            .Should().Be("comprovante-o-casal-ana-e-beto-2026-12-10.pdf");
        AtendimentoDoBalcaoNaTela.NomeDoComprovante("Joana Conceição", new DateTime(2026, 12, 10, 9, 0, 0))
            .Should().Be("comprovante-joana-conceicao-2026-12-10.pdf");
        AtendimentoDoBalcaoNaTela.NomeDoComprovante("—", new DateTime(2026, 12, 10, 9, 0, 0))
            .Should().Be("comprovante-paciente-2026-12-10.pdf");
    }

    // ── D12: a recepção não vê na régua o tipo que ela não pode emitir ───────────────────────────

    [Fact]
    public void D12_a_receita_fica_fora_da_lista_de_quem_nao_prescreve()
    {
        var recepcao = PerfisAcesso.Padrao(PerfilAcesso.Recepcao);
        recepcao.HasFlag(CentralDocumentosService.AcessoParaEmitir(TipoDocumentoClinico.Receita)).Should().BeFalse();
        Func<Permissao, bool> Pode = x => (recepcao & x) != Permissao.Nenhuma;

        var tipos = EmissaoDeDocumentoNaTela.TiposQuePodeEmitir(Pode, TipoDocumentoClinico.Comparecimento);
        tipos.Should().NotContain(TipoDocumentoClinico.Receita).And.Contain(TipoDocumentoClinico.Comparecimento);
        tipos.Where(t => t != TipoDocumentoClinico.Comparecimento).Select(CentralDocumentosService.AcessoParaEmitir).Should().NotContain(x => !Pode(x));

        // O tipo atual fica, para o combo não ficar sem a opção escolhida.
        EmissaoDeDocumentoNaTela.TiposQuePodeEmitir(Pode, TipoDocumentoClinico.Receita).Should().Contain(TipoDocumentoClinico.Receita);
        // Quem pode tudo vê a lista inteira.
        EmissaoDeDocumentoNaTela.TiposQuePodeEmitir(_ => true, TipoDocumentoClinico.Receita).Should().Equal(EmissaoDeDocumentoNaTela.Tipos);
    }

    // ── D13: fechar a folha com texto escrito pergunta antes ─────────────────────────────────────

    [Fact]
    public void D13_fechar_so_pergunta_quando_ha_texto_a_perder()
    {
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Comparecimento).FecharPerdeTexto.Should().BeFalse();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Comparecimento) { Corpo = "   " }.FecharPerdeTexto.Should().BeFalse();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Comparecimento) { Corpo = "Compareceu às 9h." }.FecharPerdeTexto.Should().BeTrue();
    }

    [Fact]
    public void Clinico_R2_D5_atestado_com_dias_ou_cid_digitado_pergunta_antes_de_fechar()
    {
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Atestado) { DiasAfastamentoTexto = "2" }.FecharPerdeTexto.Should().BeTrue();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Atestado) { Cid = "M54.5" }.FecharPerdeTexto.Should().BeTrue();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Atestado) { CidAutorizado = true }.FecharPerdeTexto.Should().BeTrue();
        new RascunhoDeDocumento(10, TipoDocumentoClinico.Atestado) { DiasAfastamentoTexto = "  " }.FecharPerdeTexto.Should().BeFalse();
    }

    // ── D17: rodada vazia não diz "Todos avisados" ──────────────────────────────────────────────

    [Fact]
    public void D17_rotulo_do_avisar_com_rodada_vazia()
    {
        ConfirmacoesNaTela.RotuloDoAvisar(new PlacarDaRodada(0, 0, 0, 0, 0, 0, 0, 0)).Should().Be("Nada a avisar");
        ConfirmacoesNaTela.RotuloDoAvisar(new PlacarDaRodada(3, 0, 0, 0, 3, 100, 0, 0)).Should().Be("Todos avisados");
        ConfirmacoesNaTela.RotuloDoAvisar(new PlacarDaRodada(1, 0, 2, 0, 3, 33, 0, 0)).Should().Be("Avisar os que faltam · 2");
    }
}
