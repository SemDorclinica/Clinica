using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação 11/12/2026, rodada 2: o papel que sai do POSTO traz o que o da gestão traz — o atestado com CID
/// (só com autorização), início e frase de atestação (R6-D1/R2-A3), o comparecimento com as horas do dia
/// (R6-A5/R8-D5) e o relatório com as sessões do período (R6-A4). Dados fictícios.
/// </summary>
public sealed partial class AtendimentoTabletTests
{
    [Fact] public async Task Posto_emite_atestado_com_cid_autorizado_e_inicio()
    {
        await Preparar();
        var inicio=svc.Hoje.AddDays(1);
        await Posto.EmitirAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),"atestado","Texto clínico fictício",
            DiasAfastamento:2,Cid:" m54.5 ",CidAutorizado:true,InicioAfastamento:inicio),default);
        var d=await db.DocumentosClinicos.SingleAsync();
        Assert.Equal("M54.5",d.Cid);Assert.True(d.CidAutorizado);Assert.Equal(inicio,d.PeriodoInicio);Assert.Equal(2,d.DiasAfastamento);
        Assert.Contains("a partir de "+inicio.ToString("dd/MM/yyyy"),DocumentosClinicosPdfService.FraseDeAtestacao(d));
    }
    [Fact] public async Task Posto_atestado_sem_cid_nao_marca_autorizacao_e_comeca_hoje()
    {
        await Preparar();
        await Posto.EmitirAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),"atestado","Texto clínico fictício",
            DiasAfastamento:1,CidAutorizado:true),default);
        var d=await db.DocumentosClinicos.SingleAsync();
        Assert.Null(d.Cid);Assert.False(d.CidAutorizado);Assert.Equal(svc.Hoje,d.PeriodoInicio);
    }
    [Fact] public async Task Posto_recusa_inicio_de_afastamento_fora_da_janela()
    {
        await Preparar();
        var e=await Assert.ThrowsAsync<InvalidOperationException>(()=>Posto.EmitirAsync(sessao,horario.PacienteId,
            new(Guid.NewGuid(),"atestado","Texto clínico fictício",DiasAfastamento:1,InicioAfastamento:svc.Hoje.AddDays(90)),default));
        Assert.Equal(ValidacaoFormularioTablet.FraseInicioAfastamento,e.Message);
        Assert.Empty(await db.DocumentosClinicos.ToListAsync());
    }
    [Fact] public async Task Posto_comparecimento_traz_as_horas_da_agenda_do_dia()
    {
        await Preparar();
        horario.ChegadaEm=svc.Hoje.ToDateTime(new TimeOnly(8,40));horario.FimAtendimentoEm=svc.Hoje.ToDateTime(new TimeOnly(9,50));
        await db.SaveChangesAsync();
        await Posto.EmitirAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),"comparecimento","Texto clínico fictício"),default);
        var d=await db.DocumentosClinicos.SingleAsync();
        Assert.Equal(new TimeOnly(8,40),d.HoraChegada);Assert.Equal(new TimeOnly(9,50),d.HoraSaida);Assert.Equal(svc.Hoje,d.PeriodoInicio);
        Assert.Equal(", das 08:40 às 09:50, para atendimento.",DocumentosClinicosPdfService.FimDoComparecimento(d));
    }
    [Fact] public async Task Posto_relatorio_leva_as_sessoes_do_periodo()
    {
        await Preparar();
        db.Evolucoes.AddRange(new Evolucao {PacienteId=horario.PacienteId,Data=svc.Hoje.AddDays(-7),TextoEvolucao="Sessão fictícia 1"},
            new Evolucao {PacienteId=horario.PacienteId,Data=svc.Hoje.AddDays(-1),TextoEvolucao="Sessão fictícia 2"});
        await db.SaveChangesAsync();
        await Posto.EmitirAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),"relatorio","Texto do médico, fictício"),default);
        var d=await db.DocumentosClinicos.Include(x=>x.Itens).SingleAsync();
        Assert.Equal("Texto do médico, fictício",d.Corpo);
        Assert.Equal(2,d.Itens.Count);Assert.Equal(svc.Hoje.AddDays(-7),d.PeriodoInicio);Assert.Equal(svc.Hoje.AddDays(-1),d.PeriodoFim);
    }
}
