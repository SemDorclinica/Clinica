using System.Text.RegularExpressions;
using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D286 (homologação do PR 112): em Atendimentos e apuração, no celular, cada total parava num lugar. As linhas da tabela
/// viram cartão pelo td; os totais estavam em th e ficavam de fora. Agora são td, com o nome e o valor nas colunas de cima.
/// </summary>
public sealed class TotaisDaApuracaoNoCelularTests
{
    [Fact]
    public void Cada_total_e_uma_linha_de_nome_e_valor_em_td()
    {
        var tela = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Telas/Gestao/TabelaDeApuracao.razor"));
        var pe = Regex.Match(tela, "<tfoot>.*?</tfoot>", RegexOptions.Singleline).Value;
        pe.Should().NotBeEmpty().And.NotContain("<th");

        Regex.Matches(pe, "<tr>\\s*<td colspan=\"4\">([^<]+)</td>\\s*<td class=\"direita numero\">@Formato\\.Dinheiro\\(.+\\)</td>\\s*</tr>")
            .Select(m => m.Groups[1].Value)
            .Should().Equal("Total pela tabela", "Já recebido destes convênios no mês", "Pago além do previsto", "Falta receber");
    }

    /// <summary>A tela só abre pelo menu clássico, e a regra comum do total só vale com o novo: quem o desenha é a folha dela.</summary>
    [Fact]
    public void O_desenho_do_celular_vale_tambem_no_menu_classico()
    {
        var folha = ClassesSoCompactoTests.Css("telas/apuracao.css");
        folha.Should().Contain(".apuracao table.lista > tfoot > tr{display:grid;grid-template-columns:7.75rem minmax(0,1fr)");
        folha.Should().Contain(".apuracao table.lista > tfoot > tr > td{padding:var(--space-1) 0;border:0;text-align:left",
            "o valor começa na coluna dos valores das linhas de cima, e não encostado à direita");
        folha.Should().NotContain("navegacao-v2");
        ClassesSoCompactoTests.Css("clinica.css").Should().Contain("@import url(\"telas/apuracao.css\");");
    }
}
