using Clinica.Domain;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

public sealed partial class AtendimentoTabletTests
{
    /// <summary>
    /// Clínico R6-D11 (homologação dez/2026): o registro externo da enfermagem leva a data da prescrição de
    /// fora (dias antes) e não aparecia em "Mostrar encerradas" no dia em que foi registrado.
    /// </summary>
    [Fact] public async Task Registro_externo_feito_hoje_entra_em_mostrar_encerradas()
    {
        await Preparar();
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var externo = new PrescricaoInterna {PacienteId=horario.PacienteId,ProfissionalId=horario.ProfissionalId,Data=hoje.AddDays(-3),
            Numero="PRE fictícia externa",CodigoVerificacao=Guid.NewGuid().ToString("N")[..20],Situacao=SituacaoPrescricao.Encerrada,
            OrigemEnfermagem=true,EncerradaEm=DateTime.Now,
            Itens=[new ItemPrescricaoInterna {Descricao="Item fictício externo",Ordem=1,Via=ViaAdministracao.Endovenosa}]};
        var antigo = new PrescricaoInterna {PacienteId=horario.PacienteId,ProfissionalId=horario.ProfissionalId,Data=hoje.AddDays(-3),
            Numero="PRE fictícia antiga",CodigoVerificacao=Guid.NewGuid().ToString("N")[..20],Situacao=SituacaoPrescricao.Encerrada,
            OrigemEnfermagem=true,EncerradaEm=DateTime.Now.AddDays(-3),
            Itens=[new ItemPrescricaoInterna {Descricao="Item fictício antigo",Ordem=1,Via=ViaAdministracao.Endovenosa}]};
        db.PrescricoesInternas.AddRange(externo,antigo);await db.SaveChangesAsync();
        Assert.Equal([externo.Id],(await repo.PrescricoesInternasDoDiaAsync(hoje,incluirEncerradas:true)).Select(p=>p.Id));
        Assert.DoesNotContain(await repo.PrescricoesInternasDoDiaAsync(hoje),p=>p.Id==externo.Id);
    }
}
