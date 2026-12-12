using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// D2 (reteste da rodada 2 na HML): digitando "66034099" depressa no número da guia da baixa, o
/// formulário ficou com "664099" (2 de 7 tentativas). É o defeito do D32: <c>value="@x"</c> com
/// <c>@oninput</c> deixa o renderizador reescrever o campo com o valor velho no meio da digitação.
/// No Faturamento todo campo de texto usa <c>@bind</c> (ou <c>@bind:get/@bind:set</c>) com
/// <c>@bind:event="oninput"</c>, que não reescreve o que a pessoa acabou de digitar.
/// </summary>
public class DigitacaoRapidaNoFaturamentoTests
{
    private static readonly Regex Tag = new("<(input|textarea)\\b(?:[^>\"]|\"[^\"]*\")*>", RegexOptions.Singleline);

    [Fact]
    public void D2_campos_de_texto_do_faturamento_nao_usam_value_com_oninput()
    {
        var raiz = Path.Combine(Raiz(), "src/Clinica.Ui.Blazor");
        var achados = new[] { "Telas/Faturamento", "Formularios/Faturamento" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(raiz, p), "*.razor"))
            // A credencial do web service fica de fora desta rodada (envio à operadora é área proibida).
            .Where(f => !f.EndsWith("WebServiceDoConvenioForm.razor"))
            .SelectMany(f => Tag.Matches(File.ReadAllText(f))
                .Where(m => m.Value.Contains("value=\"@") && m.Value.Contains("@oninput"))
                .Select(m => $"{Path.GetFileName(f)}: {m.Value.Split('\n')[0].Trim()}"))
            .ToList();

        achados.Should().BeEmpty("campo com value + @oninput perde tecla digitada depressa (D2/D32)");
    }

    [Fact]
    public void D2_numero_da_guia_da_baixa_usa_bind_no_oninput()
    {
        var form = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Formularios/Faturamento/BaixaGuiaForm.razor"));
        form.Should().Contain("<input class=\"campo numero-guia\" @bind=\"_numero\" @bind:event=\"oninput\"");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
