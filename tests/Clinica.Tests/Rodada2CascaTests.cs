using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Moldura;
using Xunit;

namespace Clinica.Tests;

/// <summary>Rodada 2 da homologação de 11/12/2026: saudação, iniciais e o aviso de vínculo do usuário.</summary>
public sealed class Rodada2CascaTests
{
    [Theory]
    [InlineData(0, "Boa noite")]
    [InlineData(2, "Boa noite")]   // G7-D1: às 02:42 dizia "Bom dia"
    [InlineData(4, "Boa noite")]
    [InlineData(5, "Bom dia")]
    [InlineData(11, "Bom dia")]
    [InlineData(12, "Boa tarde")]
    [InlineData(17, "Boa tarde")]
    [InlineData(18, "Boa noite")]
    [InlineData(23, "Boa noite")]
    public void G7_D1_saudacao_de_madrugada_e_boa_noite_nas_tres_portas(int hora, string esperado)
    {
        Assert.Equal(esperado, SaudacaoPelaHora.Parte(hora));
        Assert.Equal(esperado, MesaDaDirecaoNaTela.Saudacao(hora));
        Assert.Equal(esperado, InicioDoBalcao.Saudacao(new DateTime(2026, 12, 11, hora, 42, 0), null));
        Assert.StartsWith(esperado + ",", SistemaEquipeRegras.Saudacao("Ana Lima", new DateTime(2026, 12, 11, hora, 42, 0)));
    }

    [Theory]
    [InlineData("HML Importado Teste Um (ficticio)", "HU")]   // D16: mostrava "H("
    [InlineData("Maria da Silva", "MS")]
    [InlineData("Dra. Helena Duarte", "HD")]
    [InlineData("Dra Helena Duarte", "HD")]
    [InlineData("(sem nome) Ana", "A")]
    [InlineData("Bianca", "B")]
    [InlineData("  ", "?")]
    [InlineData(null, "?")]
    [InlineData("ana souza", "AS")]                            // minúscula não é conectivo
    [InlineData("Maria dos Santos e Silva", "MS")]
    public void D16_iniciais_ignoram_sinais_tratamentos_e_conectivos(string? nome, string esperado)
        => Assert.Equal(esperado, IniciaisDoNome.De(nome));

    [Fact]
    public void D16_moldura_agenda_e_equipe_usam_a_mesma_regra()
    {
        Assert.Equal("HU", MolduraDoApp.Iniciais("HML Importado Teste Um (ficticio) · Recepção"));
        Assert.Equal("HU", AgendaDoDiaNaTela.Iniciais("HML Importado Teste Um (ficticio)"));
        Assert.Equal("HU", TelaDaEquipe.Iniciais("HML Importado Teste Um (ficticio)"));
    }

    [Theory]
    [InlineData(PerfilAcesso.Enfermagem, null, true)]
    [InlineData(PerfilAcesso.Profissional, null, true)]
    [InlineData(PerfilAcesso.Psicologia, 0, true)]
    [InlineData(PerfilAcesso.Enfermagem, 3, false)]
    [InlineData(PerfilAcesso.Recepcao, null, false)]
    [InlineData(PerfilAcesso.Gerente, null, false)]
    public void R5_A6_perfil_que_atende_sem_profissional_vinculado_e_avisado_no_formulario(PerfilAcesso perfil, int? profissional, bool avisa)
    {
        var aviso = AcessosNaTela.AvisoDeVinculo(perfil, profissional);
        Assert.Equal(avisa, aviso is not null);
        if (avisa) Assert.Contains("Profissionais e salas", aviso);
    }
}
