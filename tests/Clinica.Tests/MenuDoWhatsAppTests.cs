using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O BOTÃO DIREITO da aba WhatsApp (out/2026): qual item aparece, em que ordem, e por que um deles está desabilitado —
/// a regra do <see cref="MenuDoWhatsApp"/>. A tela só liga cada item ao handler que já existe
/// (<c>RegrasDoWhatsAppNaTelaTests</c> clica dois deles).
/// </summary>
public sealed class MenuDoWhatsAppTests
{
    private static readonly AcessoNoMenu Tudo = new(PodeEscrever: true, PodeVerFicha: true, PodeGuardarNaFicha: true, SemDor: true);
    private static readonly DateTimeOffset Agora = new(2026, 10, 25, 10, 0, 0, TimeSpan.FromHours(-3));

    private static AppConversationSummary Linha(bool encerrada = false, int naoLidas = 0, int? ficha = null,
        string contato = "5522998999334", bool recebeu = true)
        => new("c1", "Jamili", contato, "whatsapp", "5522333300000", "Recepção", null, encerrada, 3, Agora,
            recebeu ? Agora.AddMinutes(-5) : default, ficha, ficha is null ? "" : "Jamile Leandro Barcelos", naoLidas, "oi", false, false,
            null, null);

    private static IEnumerable<AcaoNaConversa> Acoes(IReadOnlyList<ItemDeMenu<AcaoNaConversa>> itens) => itens.Select(i => i.Acao);

    private static ItemDeMenu<T> Item<T>(IReadOnlyList<ItemDeMenu<T>> itens, T acao) => itens.Single(i => EqualityComparer<T>.Default.Equals(i.Acao, acao));

    [Fact]
    public void A_conversa_abre_anota_marca_fixa_e_copia_e_nao_tem_mais_dono_nem_fila()
    {
        // Caixa única (dez/2026): quem atende o WhatsApp é a secretaria, então assumir, transferir e devolver saíram inteiros.
        Acoes(MenuDoWhatsApp.DaConversa(Linha(), Tudo)).Should().Equal(AcaoNaConversa.Abrir, AcaoNaConversa.NotaInterna,
            AcaoNaConversa.MarcarNaoLida, AcaoNaConversa.Fixar, AcaoNaConversa.CopiarTelefone, AcaoNaConversa.ConferirFicha, AcaoNaConversa.Resumir);
        Enum.GetNames<AcaoNaConversa>().Should().NotContain(["Assumir", "Transferir", "Devolver", "Encerrar", "Reabrir"]);
    }

    [Fact]
    public void A_conversa_que_o_CRM_separou_tem_o_mesmo_menu()
    {
        // Pedido do dono (24/11): encerrar e reabrir somem da tela; escrever já reabre no CRM.
        Acoes(MenuDoWhatsApp.DaConversa(Linha(encerrada: true), Tudo)).Should().Equal(Acoes(MenuDoWhatsApp.DaConversa(Linha(), Tudo)));
    }

    [Fact]
    public void A_leitura_alterna_entre_lida_e_nao_lida_e_nao_pede_o_bit_de_escrever()
    {
        var semEscrever = Tudo with { PodeEscrever = false };
        Item(MenuDoWhatsApp.DaConversa(Linha(naoLidas: 2), semEscrever), AcaoNaConversa.MarcarLida).Habilitado.Should().BeTrue();
        Item(MenuDoWhatsApp.DaConversa(Linha(), semEscrever), AcaoNaConversa.MarcarNaoLida).Habilitado.Should().BeTrue();
        Item(MenuDoWhatsApp.DaConversa(Linha(recebeu: false), Tudo), AcaoNaConversa.MarcarNaoLida).Motivo
            .Should().Be("Ainda não há mensagem recebida");
        // O que grava pede o bit, com o motivo.
        Item(MenuDoWhatsApp.DaConversa(Linha(), semEscrever), AcaoNaConversa.NotaInterna).Motivo.Should().Contain("Seu acesso");
    }

    [Fact]
    public void Com_ficha_abre_a_ficha_sem_ficha_liga_e_sem_SemDor_nao_ha_resumo()
    {
        var comFicha = MenuDoWhatsApp.DaConversa(Linha(ficha: 7), Tudo with { SemDor = false });
        Acoes(comFicha).Should().Contain(AcaoNaConversa.AbrirFicha).And.NotContain([AcaoNaConversa.ConferirFicha, AcaoNaConversa.Resumir]);
        Item(MenuDoWhatsApp.DaConversa(Linha(ficha: 7), Tudo with { PodeVerFicha = false }), AcaoNaConversa.AbrirFicha).Habilitado
            .Should().BeFalse();
        Item(MenuDoWhatsApp.DaConversa(Linha(contato: "abc"), Tudo), AcaoNaConversa.CopiarTelefone).Motivo.Should().Be("Sem telefone");
    }

    // ------------------------------------------------------------ a mensagem

    private static ItemDaConversa Recebida(string texto = "Serve sim", MidiaDaMensagem? midia = null)
        => new(TipoNaLinhaDoTempo.Recebida, texto, "17:02", Id: "wamid.1", At: Agora, Midia: midia);

    private static ItemDaConversa Enviada(EstadoDaEntrega estado, string texto = "Fica combinado", string? modelo = null)
        => new(TipoNaLinhaDoTempo.Enviada, texto, "17:03", "Ana Paula", Tick: new(estado, estado.ToString(), "neutro"), Modelo: modelo,
            Id: "m2", At: Agora, Erro: estado == EstadoDaEntrega.Falhou ? "A Meta recusou." : null);

    [Fact]
    public void Recebida_com_a_janela_aberta_responde_citando_e_copia()
    {
        var menu = MenuDoWhatsApp.DaMensagem(Recebida(), "", janelaLivre: true, sms: false, fichaConferida: true, Tudo, Agora);
        menu.Select(i => i.Acao).Should().Equal(AcaoNaMensagem.Responder, AcaoNaMensagem.CopiarTexto, AcaoNaMensagem.NotaSobre,
            AcaoNaMensagem.PerguntarAoProfissional, AcaoNaMensagem.Reagir, AcaoNaMensagem.Estrelar, AcaoNaMensagem.CopiarComHora);
        menu.Should().OnlyContain(i => i.Habilitado);
    }

    [Fact]
    public void Citar_nao_cabe_no_SMS_nem_com_a_janela_fechada_e_a_selecao_aparece_so_quando_existe()
    {
        Item(MenuDoWhatsApp.DaMensagem(Recebida(), "", true, sms: true, true, Tudo), AcaoNaMensagem.Responder).Motivo.Should().Be("O SMS não cita mensagens");
        Item(MenuDoWhatsApp.DaMensagem(Recebida(), "", janelaLivre: false, false, true, Tudo), AcaoNaMensagem.Responder).Motivo.Should().Contain("Janela de 24 h fechada");
        MenuDoWhatsApp.DaMensagem(Recebida(), "Serve", true, false, true, Tudo).Select(i => i.Acao).Should().Contain(AcaoNaMensagem.CopiarSelecao);
    }

    [Fact]
    public void Enviada_que_nao_saiu_reenvia_e_a_entregue_nao()
    {
        var naoSaiu = MenuDoWhatsApp.DaMensagem(Enviada(EstadoDaEntrega.Falhou), "", true, false, true, Tudo);
        Item(naoSaiu, AcaoNaMensagem.Reenviar).Habilitado.Should().BeTrue();
        naoSaiu.Select(i => i.Acao).Should().Contain([AcaoNaMensagem.UsarComoRascunho, AcaoNaMensagem.DetalhesDaEntrega]);

        MenuDoWhatsApp.DaMensagem(Enviada(EstadoDaEntrega.Entregue), "", true, false, true, Tudo).Select(i => i.Acao)
            .Should().NotContain(AcaoNaMensagem.Reenviar);
        // Dez/2026: aguardando confirmação (o relógio) não é falha — o CRM confere sozinho e só pede ação se não confirmar.
        MenuDoWhatsApp.DaMensagem(Enviada(EstadoDaEntrega.Enviando), "", true, false, true, Tudo).Select(i => i.Acao)
            .Should().NotContain(AcaoNaMensagem.Reenviar);
        // Modelo não se reenvia por aqui (escolhe-se em Modelos), nem com a janela fechada.
        MenuDoWhatsApp.MotivoParaNaoReenviar(Enviada(EstadoDaEntrega.Falhou, modelo: "semdor_lembrete"), true).Should().Contain("Modelos");
        MenuDoWhatsApp.MotivoParaNaoReenviar(Enviada(EstadoDaEntrega.Falhou), janelaLivre: false).Should().Contain("Janela");
        MenuDoWhatsApp.MotivoParaNaoReenviar(Enviada(EstadoDaEntrega.Falhou), true).Should().BeNull();
    }

    [Fact]
    public void Midia_recebida_salva_e_guarda_na_ficha_so_com_ficha_ligada_e_o_acesso()
    {
        var foto = new MidiaDaMensagem(TipoDeMidia.Imagem, "Foto", "foto.jpg", "c1", new AppMessage("wamid.1", "in", "", "IMAGE", null, Agora, "received", AttachmentId: "a1"));
        var menu = MenuDoWhatsApp.DaMensagem(Recebida("", foto), "", true, false, fichaConferida: false, Tudo);
        Item(menu, AcaoNaMensagem.SalvarArquivo).Habilitado.Should().BeTrue();
        Item(menu, AcaoNaMensagem.GuardarNaFicha).Motivo.Should().Be(GuardarNaFichaService.SemFicha);
        Item(menu, AcaoNaMensagem.CopiarTexto).Habilitado.Should().BeFalse("a foto sem legenda não tem texto");
        Item(MenuDoWhatsApp.DaMensagem(Recebida("", foto), "", true, false, true, Tudo with { PodeGuardarNaFicha = false }),
            AcaoNaMensagem.GuardarNaFicha).Motivo.Should().Be(GuardarNaFichaService.SemPermissao);
        // Áudio não se guarda na ficha (a regra do botão do balão): o item nem aparece.
        var audio = foto with { Tipo = TipoDeMidia.Audio, Rotulo = "Áudio" };
        MenuDoWhatsApp.DaMensagem(Recebida("", audio), "", true, false, true, Tudo).Select(i => i.Acao).Should().NotContain(AcaoNaMensagem.GuardarNaFicha);
    }

    [Fact]
    public void Copiar_com_hora_nota_e_detalhes_dizem_quem_quando_e_o_que_fazer()
    {
        MenuDoWhatsApp.ComDataEHora(Recebida(), "Roberto Lima", Agora).Should().Be("[25/10 10:00] Roberto: Serve sim");
        MenuDoWhatsApp.ComecoDaNota(Recebida()).Should().Be("Sobre a mensagem das 17:02 (\"Serve sim\"): ");
        MenuDoWhatsApp.DetalhesDaEntrega(Enviada(EstadoDaEntrega.Falhou)).Select(l => l.Rotulo).Should().Equal("Situação", "Enviada", "Por", "O que fazer");
    }

    [Fact]
    public void A_citacao_mostra_quem_escreveu_e_o_comeco_e_o_balao_a_carrega()
    {
        var original = new AppMessage("wamid.1", "in", "Boa tarde, preciso trocar a sessão da semana que vem, dá pra ser de manhã? Obrigado, até mais, um abraço",
            "TEXT", null, Agora.AddMinutes(-10), "received");
        var cit = ConversasNaTela.Citacao(original, "Roberto Lima");
        cit.Autor.Should().Be("Roberto");
        cit.Trecho.Length.Should().BeLessThanOrEqualTo(ConversasNaTela.LetrasDaCitacao);
        cit.Trecho.Should().EndWith("…");

        var resposta = new AppMessage("m2", "out", "Tenho às 9h", "TEXT", "ana", Agora, "seen", ReplyToId: "wamid.1");
        var conversa = new AppConversation("c1", "Roberto", "5522992403344", "whatsapp", "5522333300000", "Recepção", "ana", false, 3, Agora,
            Agora.AddMinutes(-10), null, "Roberto Lima", [original, resposta], [], [], [], null);
        var item = ConversasNaTela.LinhaDoTempo(conversa, 1, Agora).Single(i => i.Id == "m2");
        item.Citacao!.Id.Should().Be("wamid.1");
        ConversasNaTela.LinhaDoTempo(conversa with { Messages = [resposta] }, 0, Agora).Single(i => i.Id == "m2").Citacao
            .Should().BeNull("a citada não está na conversa");
    }
}
