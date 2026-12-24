using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D287 (homologação do PR 112): em Previsão e recebimento, a 768 px, o selo da faixa quebrava em duas linhas, a seta do
/// atalho caía e a tabela passava do cartão. Até 900 px a linha fica em dois andares, e o total usa a mesma grade.
/// </summary>
public sealed class PrevisaoNaJanelaMediaTests
{
    [Fact]
    public void A_tabela_por_convenio_usa_a_linha_em_dois_andares_so_na_janela_estreita()
        => File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Telas/Gestao/PrevisaoPorConvenioEFaixa.razor"))
            .Should().Contain("<div class=\"tabela-rolagem tabela-media so-estreita\">").And.NotContain("<div class=\"tabela-rolagem\">");

    [Fact]
    public void O_total_usa_a_mesma_grade_das_linhas()
    {
        const string grade = "display:grid;grid-template-columns:repeat(12,minmax(0,1fr))";
        ClassesSoCompactoTests.Css("clinica.css").Should().Contain("> table.lista > tbody > tr{" + grade, "é a grade das linhas");

        var folha = ClassesSoCompactoTests.Css("telas/previsao-convenio.css");
        folha.Should().Contain(".tabela-media > table.lista > tfoot > tr{" + grade);
        // A faixa e a diferença levam três colunas na linha; no total, "Total" ocupa a da faixa e a diferença é a quinta célula.
        folha.Should().Contain("> tbody > tr > td:is(:nth-child(2),:nth-child(6)){grid-column:span 3}");
        folha.Should().Contain("> tfoot > tr > td:is(:first-child,:nth-child(5)){grid-column:span 3}");
    }
}
