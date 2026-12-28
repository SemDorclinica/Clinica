using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D86 (F10.6): depois de Gerar rodada, a linha "5 sessão(ões) para avisar." ficava parada enquanto o placar ao
/// lado mudava a cada confirmação, dispensa ou aviso. Ela vale só enquanto o placar é o de quando foi dita.
/// </summary>
public sealed class LinhaDaRodadaAcompanhaOPlacarTests
{
    private static readonly PlacarDaRodada Gerado = new(0, 0, 5, 0, 5, 0, 0, 0);

    [Fact]
    public void O_resultado_da_geracao_some_quando_o_placar_muda()
    {
        ConfirmacoesNaTela.ResultadoDaGeracaoAindaVale(Gerado, Gerado with { }).Should().BeTrue();
        ConfirmacoesNaTela.ResultadoDaGeracaoAindaVale(Gerado, Gerado with { Confirmaram = 1, NaoAvisados = 4, Percentual = 20 }).Should().BeFalse();
        ConfirmacoesNaTela.ResultadoDaGeracaoAindaVale(null, Gerado).Should().BeFalse();
    }

    [Fact]
    public void A_tela_guarda_o_placar_da_geracao_e_limpa_a_linha_ao_publicar_um_placar_novo()
    {
        var razor = Ler("src/Clinica.Ui.Blazor/Telas/Recepcao/ConfirmacoesDeAgenda.razor");
        razor.Should().Contain("_placarDaGeracao = _placar;");
        razor.Should().Contain("if (_placarDaGeracao is not null && !ConfirmacoesNaTela.ResultadoDaGeracaoAindaVale(_placarDaGeracao, _placar))");
    }

    private static string Ler(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel));
    }
}
