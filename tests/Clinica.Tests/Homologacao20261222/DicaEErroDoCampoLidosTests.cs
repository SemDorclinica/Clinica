using Bunit;
using Clinica.Ui.Blazor.Componentes;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// D205 (homologação de 21/12/2026): em Consultar guias, o De com "32/13" mostrava "Data não entendida…", mas o leitor de
/// tela só dizia o aria-label do campo e "inválido". O Campo dá id à dica e ao erro, o erro é anunciado quando aparece, e o
/// js/campo-descrito.js liga o texto ao controle. O que o navegador lê de fato foi conferido na prévia com o Playwright.
/// </summary>
public sealed class DicaEErroDoCampoLidosTests : TestContext
{
    [Fact]
    public void A_dica_tem_id_e_nao_e_anunciada_sozinha()
    {
        var c = RenderComponent<Campo>(p => p.Add(x => x.Rotulo, "De").Add(x => x.Dica, "Vale 17/12/2026."));
        var dica = c.Find(".campo-dica");
        dica.Id.Should().StartWith("campo-ajuda-");
        dica.HasAttribute("role").Should().BeFalse("dica não é alerta: só o erro é");
    }

    [Fact]
    public void O_erro_tem_id_e_e_anunciado()
    {
        var c = RenderComponent<Campo>(p => p.Add(x => x.Rotulo, "De").Add(x => x.Dica, "Vale 17/12/2026."));
        var id = c.Find(".campo-dica").Id;

        c.SetParametersAndRender(p => p.Add(x => x.Erro, "Data não entendida: use 17/12 ou 17/12/2026. A lista não mudou."));

        var erro = c.Find(".campo-erro");
        erro.GetAttribute("role").Should().Be("alert");
        erro.Id.Should().Be(id, "o campo é o mesmo: a descrição só troca de texto");
        c.FindAll(".campo-dica").Should().BeEmpty();
    }

    [Fact]
    public void Dois_campos_nunca_repetem_o_id()
    {
        var a = RenderComponent<Campo>(p => p.Add(x => x.Rotulo, "De").Add(x => x.Dica, "a"));
        var b = RenderComponent<Campo>(p => p.Add(x => x.Rotulo, "Até").Add(x => x.Dica, "b"));
        a.Find(".campo-dica").Id.Should().NotBe(b.Find(".campo-dica").Id);
    }

    /// <summary>Quem liga o texto ao controle é o script: a página que não o carrega volta ao defeito em silêncio.</summary>
    [Theory]
    [InlineData("src/Clinica.Ui.Blazor/Ativos/index.html", "js/campo-descrito.js")]
    [InlineData("src/Clinica.Gestao.Web/Componentes/App.razor", "@Arquivos.Endereco(\"js/campo-descrito.js\")")] // com a versão (D73)
    [InlineData("tools/PreviaBlazor/Componentes/App.razor", "js/campo-descrito.js")]
    public void Toda_pagina_que_hospeda_as_telas_carrega_o_script(string pagina, string endereco)
        => Ler(pagina).Should().Contain($"<script src=\"{endereco}\"></script>");

    [Fact]
    public void O_script_procura_o_que_o_Campo_desenha()
    {
        var js = Ler("src/Clinica.Ui.Blazor/Ativos/js/campo-descrito.js");
        js.Should().Contain("label.campo-bloco").And.Contain(".campo-erro[id]").And.Contain(".campo-dica[id]")
            .And.Contain("aria-describedby");
    }

    private static string Ler(string relativo)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d!.FullName, relativo));
    }
}
