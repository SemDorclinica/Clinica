using Bunit;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// D41 e D43 (homologação 11/12/2026): dentro de um formulário (Modal) o Tab fica preso na caixa e o Enter
/// num campo de uma linha aciona o botão principal do rodapé — mas não na caixa de várias linhas
/// (Observações). Quem faz é o js/janela.js (clinicaModal); este teste casa o script com o que o Modal
/// desenha (os seletores que o script procura), para uma mudança de um lado não desligar o outro em silêncio.
/// </summary>
public sealed class TecladoDoFormularioTests : IDisposable
{
    private readonly TestContext _ctx = new();

    private static string Script()
    {
        var ativos = new ManifestEmbeddedFileProvider(typeof(IHostDaTela).Assembly, "Ativos");
        using var leitor = new StreamReader(ativos.GetFileInfo("js/janela.js").CreateReadStream());
        return leitor.ReadToEnd();
    }

    [Fact]
    public void D41_o_tab_fica_preso_na_caixa_de_cima()
    {
        var js = Script();
        js.Should().Contain("window.clinicaModal");
        js.Should().Contain("[role=dialog][aria-modal=true]");
        js.Should().Contain("e.key === 'Tab'");
        js.Should().Contain("primeiro.focus()", "depois do último botão o foco volta ao primeiro campo");
        js.Should().Contain("ultimo.focus()", "Shift+Tab no primeiro campo vai ao último botão");
    }

    [Fact]
    public void D43_enter_aciona_o_botao_principal_so_em_campo_de_uma_linha()
    {
        var js = Script();
        js.Should().Contain(".modal-rodape .botao.primario");
        js.Should().Contain("alvo.tagName !== 'INPUT'", "textarea (Observações), select e botões ficam de fora");
        js.Should().Contain("e.defaultPrevented", "o campo que já tratou o Enter (lista de sugestões) manda");
        js.Should().Contain("e.isComposing");
        js.Should().Contain("botoes[0].disabled");
        js.Should().Contain("[data-enter-proprio]");
        js.Should().Contain("new Event('change'", "o valor digitado chega à tela antes do clique");
    }

    [Fact]
    public void O_modal_desenha_o_que_o_script_procura()
    {
        var modal = _ctx.RenderComponent<Modal>(p => p
            .Add(m => m.Titulo, "Formulário fictício")
            .Add(m => m.ChildContent, (RenderFragment)(b => b.AddMarkupContent(0, "<input class=\"campo\" /><textarea class=\"campo\"></textarea>")))
            .Add(m => m.Rodape, (RenderFragment)(b => b.AddMarkupContent(0,
                "<button type=\"button\" class=\"botao\">Cancelar</button><button type=\"button\" class=\"botao primario\">Gravar</button>"))));

        var caixa = modal.Find("[role=dialog]");
        caixa.GetAttribute("aria-modal").Should().Be("true");
        modal.FindAll(".modal-rodape .botao.primario").Should().ContainSingle();
    }

    [Fact]
    public void Os_campos_com_enter_proprio_estao_marcados()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddSingleton<IServiceScopeFactory>(new FabricaVazia());
        var seletor = _ctx.RenderComponent<SeletorDePaciente>();
        seletor.Find("input.campo").HasAttribute("data-enter-proprio").Should().BeTrue(
            "o Enter na busca de paciente não pode gravar o formulário pela metade");
    }

    private sealed class FabricaVazia : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new NotSupportedException();
    }

    public void Dispose() => _ctx.Dispose();
}

/// <summary>
/// D6 e D33 (homologação 11/12/2026): a bolinha do chat da equipe não tapa o aviso do canto nem o fim da página.
/// </summary>
public sealed class AvisoAcimaDoChatTests
{
    private static string Css()
    {
        var ativos = new ManifestEmbeddedFileProvider(typeof(IHostDaTela).Assembly, "Ativos");
        using var leitor = new StreamReader(ativos.GetFileInfo("css/telas/chat-equipe.css").CreateReadStream());
        return leitor.ReadToEnd();
    }

    [Fact]
    public void D6_o_aviso_do_canto_sobe_acima_da_bolinha_e_D33_a_pagina_tem_folga()
    {
        var css = Css();
        css.Should().Contain("body:has(.chat-flutuante) .notificacoes{bottom:calc(max(var(--space-6), var(--chat-piso, 0px)) + 56px");
        css.Should().Contain("body:has(.chat-flutuante) .pagina{padding-bottom:");
    }
}
