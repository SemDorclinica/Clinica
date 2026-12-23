using System.Text.RegularExpressions;
using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D277 (homologação do PR 112): em Medidas e Avaliações, os pares rótulo e valor vêm em &lt;div&gt;, e a grade de duas
/// colunas do <c>.pares</c> jogava o valor para a direita, longe do rótulo dele. Ali cada par fica junto; o
/// <c>.pares</c> das outras telas não muda.
/// </summary>
public class ParesDoAcompanhamentoTests
{
    private static string Css(string arquivo) =>
        File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Ativos/css", arquivo));

    [Fact]
    public void No_acompanhamento_o_valor_fica_ao_lado_do_rotulo()
    {
        var css = Css("telas/acp-paciente.css");
        // .pares vem depois, no clinica.css: com uma classe só, a grade dela venceria.
        css.Should().Contain(".pares.acp-pares{display:flex;flex-wrap:wrap;");
        css.Should().Contain(".pares.acp-pares dd{text-align:left}");
        Regex.IsMatch(css, @"\.acp-pares>div\{display:flex;[^}]*gap:var\(--space-2\)").Should().BeTrue();
    }

    [Fact]
    public void Nas_outras_telas_os_pares_seguem_em_duas_colunas() =>
        Css("clinica.css").Should().Contain(".pares{display:grid;grid-template-columns:auto 1fr;gap:6px var(--space-4);margin:0}");
}
