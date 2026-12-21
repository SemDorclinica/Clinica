using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D122 (F10.7): o orçamento baixava "Orcamento-ORC 2026-0013.pdf" na emissão e "Orçamento-ORC 2026-0013.pdf" na
/// 2ª via. O mesmo papel baixa sempre com o mesmo nome, com ç.
/// </summary>
public sealed class MesmoNomeDoArquivoDoOrcamentoTests
{
    [Fact]
    public void Emitir_e_baixar_a_segunda_via_dao_o_mesmo_nome_com_c_cedilha()
    {
        CentralDeDocumentosNaTela.NomeDoArquivoDoOrcamento("ORC 2026/0013").Should().Be("Orçamento-ORC 2026-0013.pdf");
        CentralDeDocumentosNaTela.NomeDoArquivo("Orçamento", "ORC 2026/0013")
            .Should().Be(CentralDeDocumentosNaTela.NomeDoArquivoDoOrcamento("ORC 2026/0013"));

        foreach (var rel in new[] { "Particular/OrcamentoPacoteForm.razor", "Recepcao/OrcamentoLivreForm.razor" })
            Ler("src/Clinica.Ui.Blazor/Formularios/" + rel).Should().Contain("CentralDeDocumentosNaTela.NomeDoArquivoDoOrcamento(")
                .And.NotContain("\"Orcamento-");
        Ler("src/Clinica.Ui.Blazor/Telas/Recepcao/DocumentosDaRecepcao.razor")
            .Should().Contain("CentralDeDocumentosNaTela.NomeDoArquivo(l.Folha.FolhaRotulo, l.Folha.Numero)");
    }

    private static string Ler(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel));
    }
}
