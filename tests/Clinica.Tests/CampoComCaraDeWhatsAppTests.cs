using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A TELA COM CARA DE WHATSAPP (nov/2026, F1 — propostas v2 a v4 aprovadas pelo dono): as regras que a tela nova
/// AFIRMA e que moram na Application — o ⋮ do cabeçalho, o menu do balão com "Perguntar ao profissional", o "/" do
/// campo, o 😊 e os botões da faixa fixada. Os filtros da lista (a caixa única de dez/2026) estão em
/// <see cref="CaixaUnicaDoWhatsAppTests"/>. Dados fictícios.
/// </summary>
public sealed class CampoComCaraDeWhatsAppTests
{
    private static readonly DateTimeOffset Agora = new(2026, 11, 24, 10, 0, 0, TimeSpan.FromHours(-3));
    private static readonly AcessoNoMenu Tudo = new(PodeEscrever: true, PodeVerFicha: true, PodeGuardarNaFicha: true, SemDor: true);

    private static AppConversation Conversa(bool encerrada = false, int mensagens = 1)
        => new("c1", "Helena Costa", "5522990000000", "whatsapp", "5522333300000", "Recepção", null, encerrada, 1, Agora, Agora,
            null, "", Enumerable.Range(0, mensagens).Select(i => new AppMessage($"m{i}", "in", "oi", "TEXT", null, Agora, "received")).ToArray(),
            [], [], [], null);

    // ---------------------------------------------------------------- o ⋮ do cabeçalho

    [Fact]
    public void O_menu_do_cabecalho_tem_nota_busca_dados_etiquetas_e_resumo_e_quem_nao_pode_ve_o_motivo()
    {
        // Caixa única (dez/2026): sem dono da conversa, Assumir, Devolver e Transferir saíram; Resolver e Agendar são botões.
        var menu = MenuDoWhatsApp.DoCabecalho(Conversa(), 3, Tudo);
        menu.Select(i => i.Acao).Should().Equal(AcaoNaConversa.NotaInterna, AcaoNaConversa.Buscar, AcaoNaConversa.DadosDoContato,
            AcaoNaConversa.Etiquetas, AcaoNaConversa.Resumir);
        menu.Should().OnlyContain(i => i.Habilitado);

        var semEscrever = MenuDoWhatsApp.DoCabecalho(Conversa(), 3, Tudo with { PodeEscrever = false });
        semEscrever.Single(i => i.Acao == AcaoNaConversa.Buscar).Habilitado.Should().BeTrue("buscar só lê");
        semEscrever.Single(i => i.Acao == AcaoNaConversa.DadosDoContato).Habilitado.Should().BeTrue();
        semEscrever.Single(i => i.Acao == AcaoNaConversa.NotaInterna).Motivo.Should().Contain("Seu acesso");
        semEscrever.Single(i => i.Acao == AcaoNaConversa.Etiquetas).Motivo.Should().Contain("Seu acesso");
    }

    [Fact]
    public void A_conversa_que_o_CRM_separou_tem_o_mesmo_menu_e_o_caso_sem_conversa_so_tem_os_dados()
    {
        // Pedido do dono (24/11): encerrar some da tela. A conversa que o CRM separou por inatividade tem o mesmo menu de todas.
        var encerrada = MenuDoWhatsApp.DoCabecalho(Conversa(encerrada: true, mensagens: 0), 0, Tudo);
        encerrada.Select(i => i.Acao).Should().Equal(AcaoNaConversa.NotaInterna, AcaoNaConversa.Buscar, AcaoNaConversa.DadosDoContato,
            AcaoNaConversa.Etiquetas, AcaoNaConversa.Resumir);
        encerrada.Single(i => i.Acao == AcaoNaConversa.Resumir).Motivo.Should().Be("Ainda não há mensagem para resumir");

        MenuDoWhatsApp.DoCabecalho(Conversa(), 3, Tudo with { SemDor = false }).Select(i => i.Acao)
            .Should().NotContain(AcaoNaConversa.Resumir);
        MenuDoWhatsApp.DoCabecalho(null, 0, Tudo).Select(i => i.Acao).Should().Equal(AcaoNaConversa.DadosDoContato);
    }

    [Fact]
    public void O_clipe_junta_arquivo_modelos_e_respostas_e_o_SMS_so_tem_as_respostas()
    {
        MenuDoWhatsApp.DoClipe(sms: false, anexosLigados: true, Tudo).Select(i => i.Acao)
            .Should().Equal(AcaoDoClipe.Arquivo, AcaoDoClipe.Modelos, AcaoDoClipe.Rapidas);
        MenuDoWhatsApp.DoClipe(sms: true, anexosLigados: true, Tudo).Select(i => i.Acao).Should().Equal(AcaoDoClipe.Rapidas);
        MenuDoWhatsApp.DoClipe(false, anexosLigados: false, Tudo).Single(i => i.Acao == AcaoDoClipe.Arquivo).Motivo.Should().Contain("desligado");
        MenuDoWhatsApp.DoClipe(false, true, Tudo with { PodeEscrever = false }).Single(i => i.Acao == AcaoDoClipe.Rapidas).Habilitado
            .Should().BeTrue("a resposta rápida só vai para o campo");
    }

    // ---------------------------------------------------------------- o menu do balão

    [Fact]
    public void O_balao_do_paciente_abre_com_os_quatro_do_WhatsApp_e_pergunta_ao_profissional()
    {
        var recebida = new ItemDaConversa(TipoNaLinhaDoTempo.Recebida, "Posso levar o exame?", "09:02", Id: "wamid.1", At: Agora);
        var menu = MenuDoWhatsApp.DaMensagem(recebida, "", janelaLivre: true, sms: false, fichaConferida: true, Tudo, Agora);
        menu.Take(4).Select(i => i.Rotulo).Should().Equal("Responder", "Copiar", "Nota para a equipe", "Perguntar ao profissional");
        menu.Should().OnlyContain(i => i.Habilitado);

        var enviada = new ItemDaConversa(TipoNaLinhaDoTempo.Enviada, "Pode sim", "09:03", "Bia", Id: "m2", At: Agora);
        MenuDoWhatsApp.DaMensagem(enviada, "", true, false, true, Tudo).Select(i => i.Acao)
            .Should().NotContain(AcaoNaMensagem.PerguntarAoProfissional, "só a mensagem do paciente vai ao profissional");
        MenuDoWhatsApp.DaMensagem(recebida, "", true, false, true, Tudo with { PodeEscrever = false })
            .Single(i => i.Acao == AcaoNaMensagem.PerguntarAoProfissional).Motivo.Should().Contain("Seu acesso");
    }

    // ---------------------------------------------------------------- o "/" do campo

    private static readonly AppQuickReply[] Rapidas =
    [
        new("q1", "Endereço", "Rua Exemplo, 100 · Centro"),
        new("q2", "Remarcação", "Podemos remarcar para outro dia?"),
        new("q3", "Antiga", "não usar", Archived: true)
    ];

    private static AppTemplate Modelo(string nome, bool liberado = true, string motivo = "")
        => new(nome, "pt_BR", "APPROVED", "Olá {{1}}, sua consulta foi remarcada.", 1, liberado, motivo, [], "UTILITY");

    [Fact]
    public void O_termo_da_barra_so_existe_com_a_barra_no_comeco_e_numa_linha_so()
    {
        ConversasNaTela.TermoDaBarra("/rem").Should().Be("rem");
        ConversasNaTela.TermoDaBarra("/").Should().Be("");
        ConversasNaTela.TermoDaBarra("Volte dia 15/12").Should().BeNull();
        ConversasNaTela.TermoDaBarra("/rem\nmais").Should().BeNull();
        ConversasNaTela.TermoDaBarra(null).Should().BeNull();
    }

    [Fact]
    public void A_barra_junta_respostas_e_modelos_sem_acento_e_respeita_o_SMS()
    {
        var modelos = new[] { Modelo("remarcacao_consulta"), Modelo("lembrete", liberado: false, motivo: "Tem cabeçalho de mídia") };

        var achou = ConversasNaTela.OpcoesDaBarra("remarcacao", Rapidas, modelos, sms: false);
        achou.Select(o => o.Tipo).Should().Equal(TipoNaBarra.Rapida, TipoNaBarra.Modelo);
        achou[0].Rapida!.Id.Should().Be("q2", "sem acento: \"remarcacao\" acha \"Remarcação\"");

        var tudo = ConversasNaTela.OpcoesDaBarra("", Rapidas, modelos, sms: false);
        tudo.Select(o => o.Titulo).Should().NotContain("Antiga", "resposta arquivada não aparece");
        tudo.Last().Motivo.Should().Be("Tem cabeçalho de mídia");
        tudo.Last().Habilitada.Should().BeFalse();

        ConversasNaTela.OpcoesDaBarra("", Rapidas, modelos, sms: true).Should().OnlyContain(o => o.Tipo == TipoNaBarra.Rapida, "SMS não tem modelo");
        ConversasNaTela.VazioDaBarra("xyz", true, false).Should().Contain("\"xyz\"");
    }

    [Fact]
    public void A_barra_mostra_no_maximo_oito()
    {
        var muitas = Enumerable.Range(1, 12).Select(i => new AppQuickReply($"q{i}", $"Resposta {i}", "texto")).ToArray();
        ConversasNaTela.OpcoesDaBarra("", muitas, null, sms: false).Should().HaveCount(ConversasNaTela.OpcoesNaBarra).And.HaveCount(8);
    }

    [Fact]
    public void O_emoji_entra_no_fim_com_um_espaco_so()
    {
        ConversasNaTela.ComEmoji("", "😊").Should().Be("😊");
        ConversasNaTela.ComEmoji("Até quarta", "😊").Should().Be("Até quarta 😊");
        ConversasNaTela.ComEmoji("Até quarta ", "😊").Should().Be("Até quarta 😊");
        ConversasNaTela.EmojisDoCampo.Should().HaveCount(16).And.OnlyHaveUniqueItems();
    }

    // ---------------------------------------------------------------- a faixa fixada

    [Fact]
    public void A_faixa_mostra_dois_botoes_o_primario_primeiro_e_o_resto_fica_no_mais()
    {
        BotaoPedido B(BotaoDaAcao a, bool primario = false) => new(a, a.ToString(), Primario: primario);
        var dois = new AcaoPedida(TipoDaAcaoPedida.NaoVem, "atencao", "Avisou que não vem", "", [B(BotaoDaAcao.Remarcar, true), B(BotaoDaAcao.ManterHorario)]);
        ConversasNaTela.DividirBotoes(dois).NoMais.Should().BeEmpty();

        var cinco = new AcaoPedida(TipoDaAcaoPedida.RetencaoRespondeu, "info", "Como foi?", "",
            [B(BotaoDaAcao.Desfecho), B(BotaoDaAcao.JaLiguei), B(BotaoDaAcao.Remarcar, true), B(BotaoDaAcao.Desfecho), B(BotaoDaAcao.NotaInterna)]);
        var faixa = ConversasNaTela.DividirBotoes(cinco);
        faixa.AVista.Select(b => b.Acao).Should().Equal(BotaoDaAcao.Desfecho, BotaoDaAcao.Remarcar);
        faixa.AVista.Should().Contain(b => b.Primario);
        faixa.NoMais.Select(b => b.Acao).Should().Equal(BotaoDaAcao.JaLiguei, BotaoDaAcao.Desfecho, BotaoDaAcao.NotaInterna);
        (faixa.AVista.Count + faixa.NoMais.Count).Should().Be(5, "nenhum botão do aviso some");
    }
}
