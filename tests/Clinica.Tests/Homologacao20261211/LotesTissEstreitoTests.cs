using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// D40 (reteste da rodada 2 na HML, 911 px): a tabela de Lotes TISS rolava 71 px para o lado e
/// escondia a coluna Ações. Abaixo de 1000 px as células perdem folga lateral e o protocolo corta antes.
/// </summary>
public class LotesTissEstreitoTests
{
    [Fact]
    public void D40_abaixo_de_1000_px_a_tabela_de_lotes_aperta_as_celulas_e_o_protocolo()
    {
        var css = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/telas/fat-tiss.css"));
        var bloco = Regex.Match(css, @"@media \(max-width:1000px\)\{(?<corpo>(?:[^{}]|\{[^{}]*\})*)\}").Groups["corpo"].Value;

        bloco.Should().Contain(".fat-tiss-lotes th,.fat-tiss-lotes td{padding-left:var(--space-2);padding-right:var(--space-2)}");
        bloco.Should().Contain(".fat-tiss-lotes th:last-child,.fat-tiss-lotes td:last-child{padding-right:var(--space-3)}");
        bloco.Should().Contain(".fat-tiss-protocolo{max-width:96px}");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
