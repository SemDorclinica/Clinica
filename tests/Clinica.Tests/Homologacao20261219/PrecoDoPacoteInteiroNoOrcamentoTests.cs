using Clinica.Application.Servicos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>D121 (F10.7): a 1280 o select do Orçamento cortava a linha do pacote, e o preço não aparecia antes de emitir.</summary>
public sealed class PrecoDoPacoteInteiroNoOrcamentoTests
{
    [Fact]
    public void O_pacote_escolhido_aparece_inteiro_abaixo_do_campo()
    {
        var opcoes = new[] { new OpcaoDePacote(5, "HML R3 pacote criado pela recepcao (ficticio) — 10 sessões — R$ 1.234,00", 1234m) };

        PacotesNaTela.DicaDoPacoteEscolhido(opcoes, 5).Should().Be(opcoes[0].Rotulo);
        PacotesNaTela.DicaDoPacoteEscolhido(opcoes, null).Should().BeNull();
        PacotesNaTela.DicaDoPacoteEscolhido(opcoes, 99).Should().BeNull();

        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        File.ReadAllText(Path.Combine(d!.FullName, "src", "Clinica.Ui.Blazor", "Formularios", "Particular", "OrcamentoPacoteForm.razor"))
            .Should().Contain("Dica=\"@PacotesNaTela.DicaDoPacoteEscolhido(_opcoes, _pacoteId)\"");
    }
}
