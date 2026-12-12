using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação 11/12/2026 (R5-A2): o registro da infusão com orientação externa aceitava "Volume: 0" e "999 horas".
/// A porta confere como a prescrição interna confere (a regra veio com o R5-A4, #73; aqui fica a prova de volume zero). Dados fictícios, nenhuma assinatura.
/// </summary>
public partial class SegundaAssinaturaExecucaoTests
{
    [Theory]
    [InlineData("0", "1h", "O volume precisa")]
    [InlineData("250 mL", "999 horas", "O tempo de infusão")]
    public async Task Infusao_externa_recusa_volume_zero_e_tempo_absurdo(string volume, string tempo, string inicio)
    {
        var c=await CenarioAsync();
        _db.Usuarios.Add(new UsuarioSistema {Nome="Médica",Login="medica",Perfil=PerfilAcesso.Profissional,ProfissionalId=c.ProfissionalMedicaId});
        await _db.SaveChangesAsync();
        var ontem=DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        var e=await Assert.ThrowsAsync<InvalidOperationException>(()=>_prescricoes.RegistrarExecucaoExternaAsync(
            new(c.PacienteId,c.ProfissionalMedicaId,null,ontem,new(9,30),"Infusão fictícia","Orientação fictícia",
                Volume:volume,Tempo:tempo,DataPrescricao:ontem,HoraPrescricao:new(8,15)),c.UsuarioEnfermeiraId));
        Assert.StartsWith(inicio,e.Message);
        Assert.Equal(0,await _db.PrescricoesInternas.CountAsync());
    }
}
