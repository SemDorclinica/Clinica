using Bunit;
using Clinica.Ui.Blazor.Componentes;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D48 (homologação 19/12/2026, caso F2.4): na v2, o sobretítulo era o texto fixo de cada tela, o lugar da
/// navegação antiga ("Financeiro · Caixa"), e não o setor onde a aba mora. A moldura manda o setor ativo
/// em cascata; fora da v2 nada chega e vale o texto da tela.
/// </summary>
public class SobretituloDoSetorDaV2Tests : TestContext
{
    [Fact]
    public void Na_v2_o_sobretitulo_diz_o_setor_da_barra()
    {
        var c = RenderComponent<CabecalhoPagina>(p => p
            .Add(x => x.Sobretitulo, "Financeiro · Caixa").Add(x => x.Titulo, "Caixa do mês")
            .AddCascadingValue(CabecalhoPagina.SetorDaNavegacao, "Entradas"));
        c.Find(".sobretitulo").TextContent.Should().Be("Entradas");
    }

    [Fact]
    public void Fora_da_v2_vale_o_sobretitulo_da_tela()
    {
        var c = RenderComponent<CabecalhoPagina>(p => p
            .Add(x => x.Sobretitulo, "Financeiro · Caixa").Add(x => x.Titulo, "Caixa do mês"));
        c.Find(".sobretitulo").TextContent.Should().Be("Financeiro · Caixa");
    }

    [Fact]
    public void A_moldura_manda_o_setor_ativo_so_na_v2()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var moldura = File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Moldura/MolduraDoApp.razor"));
        moldura.Should().Contain("<CascadingValue Name=\"@CabecalhoPagina.SetorDaNavegacao\" Value=\"@SetorDaNavegacao\">")
            .And.Contain("Moldura.NavegacaoV2 ? Moldura.Barra.FirstOrDefault(g => g.Ativo)?.Rotulo : null");
    }
}
