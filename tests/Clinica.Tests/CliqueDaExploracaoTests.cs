using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O clique da exploração de <see cref="TelasBlazorAbremTests"/> (dez/2026, CI do #89). O lote
/// «postgres (2/4)» caiu uma vez em PacientesDoBalcao com «There is no event handler with ID
/// '138110'», e passou ao rodar de novo: a exploração achava os botões com <c>FindAll</c> e
/// clicava depois, e uma renderização de fundo no meio (as visitas da lista, a busca com espera)
/// trocava os IDs dos handlers. A tela estava certa; o teste é que clicava num botão velho.
/// </summary>
public sealed class CliqueDaExploracaoTests : TestContext
{
    [Fact]
    public void O_defeito_botao_achado_antes_de_uma_renderizacao_aponta_para_um_handler_que_nao_existe()
    {
        var tela = RenderComponent<BotaoQueSeRedesenha>();
        var velho = tela.FindAll("button")[0];

        tela.InvokeAsync(tela.Instance.Redesenhar).Wait();

        Assert.Throws<Bunit.Rendering.UnknownEventHandlerIdException>(() => velho.Click());
        Assert.Equal(0, tela.Instance.Cliques);
    }

    [Fact]
    public void Depois_de_uma_renderizacao_o_clique_da_exploracao_acerta_o_botao_uma_vez()
    {
        var tela = RenderComponent<BotaoQueSeRedesenha>();
        tela.InvokeAsync(tela.Instance.Redesenhar).Wait();

        Assert.True(TelasBlazorAbremTests.Clicar(tela, 0, "Consultar"));
        Assert.Equal(1, tela.Instance.Cliques);
    }

    [Fact]
    public void Renderizacao_entre_achar_e_clicar_o_clique_acha_o_botao_de_novo_e_conta_uma_vez()
    {
        var tela = RenderComponent<BotaoQueSeRedesenha>();
        var achados = 0;

        // A corrida do CI, sem depender da sorte: a tela se redesenha logo depois do PRIMEIRO achar.
        var clicou = TelasBlazorAbremTests.Clicar(tela, 0, "Consultar", depoisDeAchar: () =>
        {
            if (++achados == 1) tela.InvokeAsync(tela.Instance.Redesenhar).Wait();
        });

        Assert.True(clicou);
        Assert.Equal(2, achados);
        Assert.Equal(1, tela.Instance.Cliques);
    }

    [Fact]
    public void Botao_que_mudou_de_rotulo_nao_e_clicado()
    {
        var tela = RenderComponent<BotaoQueSeRedesenha>();
        Assert.False(TelasBlazorAbremTests.Clicar(tela, 0, "Limpar"));
        Assert.False(TelasBlazorAbremTests.Clicar(tela, 1, "Consultar"));
        Assert.Equal(0, tela.Instance.Cliques);
    }

    /// <summary>
    /// Um botão que NASCE DE NOVO a cada renderização, como a linha da lista que troca de bloco (o
    /// "lendo…" que vira a visita). O Blazor reaproveita o ID do handler quando o elemento continua o
    /// mesmo; quando o elemento é outro, o ID velho deixa de existir — é o caso do CI.
    /// </summary>
    public sealed class BotaoQueSeRedesenha : ComponentBase
    {
        private int _versao;
        public int Cliques { get; private set; }

        public void Redesenhar()
        {
            _versao++;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            // Sequência diferente em cada versão: para o diff, é outro elemento (sai um, entra outro).
            var seq = _versao % 2 == 0 ? 0 : 10;
            b.OpenElement(seq, "button");
            b.AddAttribute(seq + 1, "type", "button");
            b.AddAttribute(seq + 2, "onclick", EventCallback.Factory.Create(this, () => Cliques++));
            b.AddContent(seq + 3, "Consultar");
            b.CloseElement();
        }
    }
}
