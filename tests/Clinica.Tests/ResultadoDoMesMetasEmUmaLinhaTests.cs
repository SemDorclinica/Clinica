using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// QA de design (#63): as metas apareciam no Resultado do mês e na tela Metas. Agora moram só
/// em Metas; o Resultado do mês fica com a aba "Teto de gasto".
/// </summary>
public class ResultadoDoMesMetasEmUmaLinhaTests
{
    [Fact]
    public void Resultado_do_mes_nao_repete_as_metas()
    {
        var razor = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/ResultadoDoMes.razor"));

        razor.Should().NotContain("IrParaMetasAsync").And.NotContain("Ver metas")
            .And.NotContain("Editar metas").And.NotContain("in _metas").And.NotContain("<th>Meta</th>");
        razor.Should().Contain("Teto de gasto");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
