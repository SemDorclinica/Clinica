using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>G12-A1 (homologação de 11/12/2026): a tela prometia "o balcão exporta" e o botão vinha desligado
/// para a recepção. A frase tem de casar com o que a permissão deixa fazer.</summary>
public class DireitosDoTitularNaTelaTests
{
    [Fact]
    public void Recepcao_nao_ouve_que_o_balcao_exporta_e_sabe_para_quem_encaminhar()
    {
        var recepcaoExporta = PerfisAcesso.Padrao(PerfilAcesso.Recepcao).HasFlag(Permissao.VerProntuario);
        recepcaoExporta.Should().BeFalse("é a premissa do achado: a recepção não tem acesso ao prontuário");

        var frase = DireitosDoTitularNaTela.Frase(podeExportar: recepcaoExporta);
        frase.Should().NotContain("balcão exporta");
        frase.Should().Contain("encaminhe à direção");

        DireitosDoTitularNaTela.Frase(podeExportar: true).Should().Be(DireitosDoTitularNaTela.QuemFaz);
    }
}
