using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261212;

/// <summary>
/// E1 (rodada 3 na HML, 12/12/2026): com uma guia estornada na lista de Pendências e baixas, a
/// frase "Baixa estornada em … · atendimento nº … · guia anterior …" ficava numa linha só
/// (white-space:nowrap), alargava a coluna Paciente e empurrava o "Dar baixa" para fora da tela
/// em 1366, 1024 e tablet. A frase tem de quebrar na largura da coluna.
/// </summary>
public class DarBaixaVisivelComEstornoTests
{
    [Fact]
    public void E1_a_frase_do_estorno_quebra_e_nao_alarga_a_coluna_do_paciente()
    {
        var css = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/telas/fat-pendencias.css"));
        var regra = Regex.Match(css, @"\.fat-pendencias \.fat-estornada \+ \.secundario\.corta\{(?<corpo>[^}]*)\}");

        regra.Success.Should().BeTrue("a regra da frase do estorno continua no CSS da tela");
        regra.Groups["corpo"].Value.Should().NotContain("nowrap");
        regra.Groups["corpo"].Value.Should().Contain("white-space:normal");
        regra.Groups["corpo"].Value.Should().Contain("overflow-wrap:anywhere");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
