using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D263 (homologação do PR 112): a 390, o seletor de opções dos Lançamentos rolava de lado sem barra e escondia a última
/// opção. No celular a opção que não cabe desce de linha; na tela larga nada muda.
/// </summary>
public class OpcoesQueDescemNoCelularTests
{
    [Fact]
    public void No_celular_o_seletor_de_opcoes_quebra_em_linhas_em_vez_de_rolar()
    {
        var css = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/clinica.css"));
        const string celular = ".segmentado{display:flex;flex-wrap:wrap;width:auto;max-width:100%}";
        css.Should().Contain(celular);
        var bloco = css[css.LastIndexOf("@media", css.IndexOf(celular, StringComparison.Ordinal), StringComparison.Ordinal)..];
        bloco[..bloco.IndexOf('{')].Should().Contain("max-width");
        css.Should().NotContain(".segmentado{display:flex;width:auto;max-width:100%;overflow-x:auto");
    }
}
