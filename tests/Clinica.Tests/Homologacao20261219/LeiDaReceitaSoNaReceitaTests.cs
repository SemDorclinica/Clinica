using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D123 (F10.7): a Declaração de comparecimento sem quem emite dizia "Escolha o profissional que assina o documento
/// (art. 35 da Lei 5.991/1973)" — a lei da RECEITA. A citação fica só na receita.
/// </summary>
public sealed class LeiDaReceitaSoNaReceitaTests
{
    [Theory]
    [InlineData(TipoDocumentoClinico.Comparecimento)]
    [InlineData(TipoDocumentoClinico.Atestado)]
    [InlineData(TipoDocumentoClinico.RelatorioEvolucao)]
    public void Fora_da_receita_o_aviso_pede_o_profissional_sem_citar_a_lei_da_receita(TipoDocumentoClinico tipo)
    {
        var doc = new DocumentoClinico { Tipo = tipo, Paciente = new Paciente { Nome = "Paciente Fictício" } };

        var frases = ConformidadeDocumentoClinico.Conferir(doc).Select(f => f.Frase).ToList();

        frases.Should().Contain("Escolha o profissional que assina o documento");
        frases.Should().NotContain(f => f.Contains("5.991"));
    }

    [Fact]
    public void Na_receita_o_aviso_continua_citando_o_art_35()
    {
        var doc = new DocumentoClinico { Tipo = TipoDocumentoClinico.Receita, Paciente = new Paciente { Nome = "Paciente Fictício" } };

        ConformidadeDocumentoClinico.Conferir(doc).Select(f => f.Frase)
            .Should().Contain($"Escolha o profissional que assina o documento ({ConformidadeDocumentoClinico.Art35})");
    }
}
