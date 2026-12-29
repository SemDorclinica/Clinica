using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>D117 (F10.7): depois de Emitir, a janela fica aberta e a folha ainda dizia "Nº gerado ao emitir".</summary>
public sealed class NumeroDaFolhaDepoisDeEmitirTests
{
    [Fact]
    public void Emitida_a_folha_mostra_o_numero_dado_e_a_nova_volta_ao_gerado_ao_emitir()
    {
        EmissaoDeDocumentoNaTela.NumeroDaFolha(null, "2026/0239").Should().Be("Nº 2026/0239");
        EmissaoDeDocumentoNaTela.NumeroDaFolha("2026/0002", "2026/0239").Should().Be("Nº 2026/0239");
        EmissaoDeDocumentoNaTela.NumeroDaFolha(null, null).Should().Be("Nº gerado ao emitir");
        EmissaoDeDocumentoNaTela.NumeroDaFolha("2026/0002", null).Should().Be("Nº gerado ao emitir · substitui o 2026/0002");

        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var razor = File.ReadAllText(Path.Combine(d!.FullName, "src", "Clinica.Ui.Blazor", "Formularios", "Documentos", "DocumentoForm.razor"));
        razor.Should().Contain("@EmissaoDeDocumentoNaTela.NumeroDaFolha(r.VersaoDe?.Numero, _jaEmitido)");
        // "Novo documento" e "Com o mesmo texto" limpam o número emitido.
        razor.Should().Contain("_ultimo = null; _jaEmitido = null; Limpar();");
    }
}
