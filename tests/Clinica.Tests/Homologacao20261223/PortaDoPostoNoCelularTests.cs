using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D70 (reaberto em 23/12/2026): a porta do posto passou a se chamar "Abrir o consultório" também no menu de sempre, que
/// tem quatro áreas. No celular as cinco entradas dividem a barra de baixo, e o nome não cabe numa linha da coluna dele.
/// </summary>
public class PortaDoPostoNoCelularTests
{
    [Fact]
    public void Na_barra_de_baixo_a_porta_quebra_em_duas_linhas_e_nenhuma_coluna_fica_menor_que_a_palavra()
    {
        var raiz = ClassesSoCompactoTests.Raiz();
        var css = File.ReadAllText(Path.Combine(raiz, "src/Clinica.Ui.Blazor/Ativos/css/telas/moldura.css"));
        foreach (var regra in new[] { ".moldura-grupo{flex:1 1 0;min-width:min-content}", ".moldura-grupo > button.moldura-direto{white-space:normal" })
        {
            css.Should().Contain(regra);
            var bloco = css[css.LastIndexOf("@media", css.IndexOf(regra, StringComparison.Ordinal), StringComparison.Ordinal)..];
            bloco[..bloco.IndexOf('{')].Should().Contain("max-width:640px");
        }
        File.ReadAllText(Path.Combine(raiz, "src/Clinica.Ui.Blazor/Moldura/MolduraDoApp.razor"))
            .Should().Contain("class=\"moldura-direto\" role=\"menuitem\"", "a quebra vale só para a entrada direta");
    }
}
