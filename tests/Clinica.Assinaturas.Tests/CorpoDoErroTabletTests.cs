using System.Text.Json;
using Clinica.Application.Tablet;
using Clinica.Assinaturas.Api;
using Xunit;

namespace Clinica.Assinaturas.Tests;

/// <summary>D165 (F11.4): o 409 do conflito de versão leva a versão atual da evolução junto do erro.</summary>
public sealed class CorpoDoErroTabletTests
{
    [Fact]
    public void D165_o_conflito_de_versao_leva_a_versao_atual_e_os_outros_erros_so_a_frase()
    {
        var atual = new EvolucaoClinicaTablet(7, "v2", null, null, null, null, null, null, "Texto gravado na gestão",
            null, null, 6, null, null);
        var conflito = new ConflitoClinicoTablet("O atendimento mudou em outro acesso.", atual);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(CorpoDoErroTablet.De(conflito.Message, conflito), ContratoTablet.Json));
        Assert.Equal("O atendimento mudou em outro acesso.", doc.RootElement.GetProperty("erro").GetString());
        var versao = doc.RootElement.GetProperty("versaoAtual");
        Assert.Equal("Texto gravado na gestão", versao.GetProperty("textoEvolucao").GetString());
        Assert.Equal("v2", versao.GetProperty("versao").GetString());
        Assert.Equal(6, versao.GetProperty("evaAntes").GetInt32());

        using var outro = JsonDocument.Parse(JsonSerializer.Serialize(
            CorpoDoErroTablet.De("Este atendimento já foi concluído.", new ConflitoClinicoTablet("Este atendimento já foi concluído.")), ContratoTablet.Json));
        Assert.False(outro.RootElement.TryGetProperty("versaoAtual", out _));
    }
}
