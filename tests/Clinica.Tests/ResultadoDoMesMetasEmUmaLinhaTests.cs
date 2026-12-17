using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// QA de design (#63): o cartão "Metas do mês" dentro de Resultado do mês repetia a aba Metas.
/// Agora o Resultado traz uma linha só (o resumo) com "Ver metas"; a tabela mora só em Metas.
/// </summary>
public class ResultadoDoMesMetasEmUmaLinhaTests
{
    [Fact]
    public void Resultado_do_mes_mostra_so_o_resumo_das_metas_com_link_para_a_aba_Metas()
    {
        var razor = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/ResultadoDoMes.razor"));

        razor.Should().Contain("Ver metas").And.Contain("IrParaMetasAsync");
        razor.Should().NotContain("Editar metas", "a edição é só na tela Metas");
        razor.Should().NotContain("in _metas", "a tabela de metas não é mais desenhada aqui");
        razor.Should().NotContain("<th>Meta</th>");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
