using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação 11/12/2026, R5-A1: a folha de checagens de uma infusão registrada pela
/// enfermagem a partir de orientação EXTERNA dizia "Prescrição assinada na via impressa" e
/// chamava de "Prescritor" o médico que a enfermagem só escolheu numa lista.
/// </summary>
public class OrientacaoExternaNaFolhaTests
{
    [Fact]
    public void Orientacao_externa_nao_se_diz_assinada_nem_atribui_a_prescricao()
    {
        var externa = new PrescricaoInterna { OrigemEnfermagem = true, OrientacaoExterna = "receita do Dr. de fora" };

        var frase = PrescricaoInternaPdfService.FraseSemAssinatura(externa);

        frase.Should().NotContain("assinada na via impressa");
        frase.Should().Contain("Orientação externa").And.Contain("receita do Dr. de fora")
            .And.Contain("aguarda validação médica");
        PrescricaoInternaPdfService.RotuloDoPrescritor(externa).Should().NotBe("Prescritor");
    }

    [Fact]
    public void Prescricao_do_medico_continua_com_as_frases_de_antes()
    {
        PrescricaoInternaPdfService.RotuloDoPrescritor(new PrescricaoInterna()).Should().Be("Prescritor");
        PrescricaoInternaPdfService.FraseSemAssinatura(new PrescricaoInterna { ModoSemAssinatura = true })
            .Should().Contain("sem assinatura digital");
    }
}
