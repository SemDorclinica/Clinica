using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O Resultado do mês é UMA conta (nova Gestão, dez/2026): sem abas dentro da tela, sem um segundo resultado por
/// competência ao lado, com o teto de gasto como coluna. As metas continuam numa porta só (QA de design, #63).
/// </summary>
public class ResultadoDoMesMetasEmUmaLinhaTests
{
    [Fact]
    public void Resultado_do_mes_nao_repete_as_metas()
    {
        Razor().Should().NotContain("IrParaMetasAsync").And.NotContain("Ver metas")
            .And.NotContain("Editar metas").And.NotContain("in _metas").And.NotContain("<th>Meta</th>");
        Razor().Should().Contain("Teto de gasto");
    }

    [Fact]
    public void Resultado_do_mes_tem_uma_conta_so_e_nenhuma_aba_dentro()
    {
        Razor().Should().NotContain("role=\"tablist\"").And.NotContain("CompetenciaDoMesAsync")
            .And.Contain("DreGerencialService");
    }

    private static string Razor() => File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/ResultadoDoMes.razor"));

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
