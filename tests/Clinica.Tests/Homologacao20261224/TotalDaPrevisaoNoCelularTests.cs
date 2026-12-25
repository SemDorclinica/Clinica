using System.Text.RegularExpressions;
using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D284 (homologação do PR 112): em Previsão e recebimento, no celular, a linha Total saía cortada. As linhas da
/// tabela viram cartão pelo td; o total estava em th e ficava de fora. Cada valor é td com o nome da sua coluna.
/// </summary>
public sealed class TotalDaPrevisaoNoCelularTests
{
    [Fact]
    public void Cada_valor_do_total_e_td_e_leva_o_nome_da_sua_coluna()
    {
        var tela = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Telas/Gestao/PrevisaoPorConvenioEFaixa.razor"));
        var pe = Regex.Match(tela, "<tfoot>.*?</tfoot>", RegexOptions.Singleline).Value;
        pe.Should().NotBeEmpty().And.NotContain("<th");

        var colunas = Regex.Matches(Regex.Match(tela, "<thead>.*?</thead>", RegexOptions.Singleline).Value, "<th class=\"direita\">([^<]+)</th>").Select(m => m.Groups[1].Value);
        Regex.Matches(pe, "data-rotulo=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Should().Equal(colunas);
    }

    /// <summary>A tela só abre pelo menu clássico, e a regra comum do nome no total só vale com o novo: a folha dela escreve o nome.</summary>
    [Fact]
    public void O_nome_da_coluna_aparece_tambem_no_menu_classico()
    {
        var folha = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/telas/previsao-convenio.css"));
        folha.Should().Contain(".previsao-convenio table.lista > tfoot > tr > td[data-rotulo]::before{content:attr(data-rotulo)");
        folha.Should().NotContain("navegacao-v2");
    }
}
