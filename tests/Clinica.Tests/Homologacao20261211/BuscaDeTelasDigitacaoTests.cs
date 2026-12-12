using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// D47 (reteste da rodada 2 na HML): digitando "inadimplencia" depressa na busca de telas da
/// moldura, o campo ficou com "a" ou "inadimplncia" ("comissao" virou "ca"), e a busca respondia
/// outra coisa. É o mesmo defeito do D2/D32: <c>value="@x"</c> com <c>@oninput</c> deixa o
/// renderizador reescrever o campo com o valor velho no meio da digitação. A busca usa
/// <c>@bind:get/@bind:set</c> com <c>@bind:event="oninput"</c>.
/// </summary>
public class BuscaDeTelasDigitacaoTests
{
    private static readonly Regex Tag = new("<input\\b(?:[^>\"]|\"[^\"]*\")*>", RegexOptions.Singleline);

    [Fact]
    public void D47_busca_de_telas_da_moldura_usa_bind_no_oninput()
    {
        var moldura = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Moldura/MolduraDoApp.razor"));
        var campo = Tag.Matches(moldura).Select(m => m.Value).Single(v => v.Contains("id=\"pesquisa-global\""));

        campo.Should().NotContain("value=\"@", "value + @oninput perde tecla digitada depressa (D47)");
        campo.Should().NotContain("@oninput=");
        campo.Should().Contain("@bind:get=\"Moldura.TextoPesquisa\"");
        campo.Should().Contain("@bind:set=\"AoDigitarBusca\"");
        campo.Should().Contain("@bind:event=\"oninput\"");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
