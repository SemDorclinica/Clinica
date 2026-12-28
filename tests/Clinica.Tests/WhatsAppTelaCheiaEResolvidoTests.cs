using Clinica.Crm.Contracts;
using Clinica.Application.Servicos;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// WhatsApp da Recepção (dez/2026, pedido do dono, conversa de 16/12): a tela ocupa a janela inteira, mesmo com o chat
/// flutuante da equipe; e a nota "resolvido" nunca vira falsa marcação — a tela oferece o Resolver de verdade e a
/// resolvida aparece na busca com o selo "Resolvido" sem data (quem e quando vão na dica). O navegador não roda aqui: a rede lê o CSS e a
/// tela, como a de <c>Rodada2RecepcaoPainelTests</c>. Dados fictícios.
/// </summary>
public sealed class WhatsAppTelaCheiaEResolvidoTests
{
    private static string Ler(params string[] partes)
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        return File.ReadAllText(Path.Combine([raiz!.FullName, .. partes]));
    }

    [Fact]
    public void Tela_do_WhatsApp_nao_perde_a_faixa_de_96px_para_o_chat_flutuante()
    {
        var chat = Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "telas", "chat-equipe.css");
        var conversas = Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "telas", "conversas.css");
        // A causa: o respiro de 96px do chat vale para toda .pagina (especificidade 0,2,1), e a .pagina.wa (0,2,0) perdia.
        Assert.Contains("body:has(.chat-flutuante) .pagina{padding-bottom:", chat);
        Assert.Contains("body:has(.chat-flutuante) .pagina.wa{padding-bottom:0}", conversas);
    }

    [Fact]
    public void Com_a_ficha_fechada_o_rodape_da_conversa_deixa_o_lugar_da_bolinha_tambem_em_tela_larga()
    {
        var css = Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "telas", "conversas.css");
        var bloco = css[css.IndexOf("@media (min-width:1181px){\n.pagina.wa:not(.com-dados)", StringComparison.Ordinal)..];
        Assert.Contains(".pagina.wa:not(.com-dados) .wa-escrever-rodape", bloco[..400]);
        Assert.Contains("padding-right:calc(var(--space-12) + var(--space-8))", bloco[..400]);
    }

    [Theory]
    [InlineData("resolvido", true)]
    [InlineData("Resolvido.", true)]
    [InlineData("resovlido", true)]
    [InlineData("  RESOLVIDA com a Maria  ", true)]
    [InlineData("agendado para terça", true)]
    [InlineData("não resolvido", false)]
    [InlineData("nao foi resolvido ainda", false)]
    [InlineData("ligar amanhã", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Nota_que_diz_resolvido_ou_agendado_oferece_o_Resolver(string? nota, bool oferece)
        => Assert.Equal(oferece, ConversasNaTela.NotaDizResolvido(nota));

    [Fact]
    public void Etiqueta_da_busca_nao_leva_data_e_diz_quem_e_quando_na_dica()
    {
        var agora = new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
        var agentes = new Dictionary<string, string> { ["fla"] = "Flavia Souza" };
        AppConversationSummary Conv(string? motivo) => new("c", "Maria", "5522988880000", "whatsapp", "remetente", "Recepção", null, false, 1,
            agora, agora, null, "", 0, "Oi", false, false, null, null, InboxState: "resolved", ResolvedBy: "fla", ResolvedReason: motivo,
            ResolvedAt: new DateTimeOffset(2026, 12, 16, 18, 11, 0, TimeSpan.Zero));
        Assert.Equal(new SeloDoWhatsApp("Resolvido", "sucesso", "check", "Resolvido por Flavia em 16/12 às 18:11"), ConversasNaTela.ForaDaCaixa(Conv(null), agora, agentes));
        Assert.Equal(new SeloDoWhatsApp("Agendado", "sucesso", "calendario", "Agendado por Flavia em 16/12 às 18:11"), ConversasNaTela.ForaDaCaixa(Conv("scheduled"), agora, agentes));
        Assert.Equal("Resolvido em 16/12 às 18:11", ConversasNaTela.ForaDaCaixa(Conv(null), agora)!.Dica);
    }

    [Fact]
    public void A_tela_oferece_o_Resolver_so_depois_de_guardar_a_nota_e_nunca_resolve_sozinha()
    {
        var tela = Ler("src", "Clinica.Ui.Blazor", "Telas", "Recepcao", "ConversasDoWhatsApp.razor");
        Assert.Contains("if (nota && ConversasNaTela.NotaDizResolvido(texto) && !ConversasNaTela.EstaResolvida(nova)) OferecerResolver(nova.Id);", tela);
        Assert.Contains("Marcar esta conversa como resolvida?", tela);
        // O aviso só chama o ResolverAsync por clique: a nota em si nunca grava a situação.
        Assert.Equal(1, tela.Split("OferecerResolver(nova.Id)").Length - 1);
    }
}
