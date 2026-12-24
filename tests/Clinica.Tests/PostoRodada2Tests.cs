using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Rodada 2 da homologação de 11/12/2026 (Atrapalha e Detalhes do posto): a recusa diz QUAL
/// campo está errado (R1-A8, R3-3, R5-A3), o CID fora do formato é recusado (R1-A9), a medida
/// cancelada continua visível (R1-D4) e o exame lançado por engano se cancela com motivo (R1-D18).
/// Dados fictícios.
/// </summary>
public sealed partial class AtendimentoTabletTests
{
    [Fact] public async Task Medida_com_pressao_invertida_diz_o_que_corrigir()
    {
        await Preparar();var tipo=MedidaClinicaService.Registraveis.First(t=>t.RotuloSegundoValor!=null);
        var e=await Assert.ThrowsAsync<InvalidOperationException>(()=>Posto.RegistrarMedidaAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),svc.Hoje,tipo.Codigo,80,120,null),default));
        Assert.True(ErroFormularioTablet.EhPublico(e));
        Assert.Contains("não pode ser maior que o primeiro valor",e.Message);
    }

    [Fact] public async Task Problema_com_CID_fora_do_formato_e_recusado_com_frase_publica()
    {
        await Preparar();
        var e=await Assert.ThrowsAsync<InvalidOperationException>(()=>Posto.SalvarProblemaAsync(sessao,horario.PacienteId,
            new(Guid.NewGuid(),0,null,NaturezaProblema.Diagnostico,"Lombalgia fictícia","ZZZ.99",null,null),default));
        Assert.True(ErroFormularioTablet.EhPublico(e));
        Assert.Equal(Clinica.Domain.CatalogoCid.FraseFormatoInvalido,e.Message);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.ProblemasPaciente.ToListAsync());
    }

    [Fact] public async Task Medida_cancelada_continua_na_ficha_com_motivo()
    {
        await Preparar();var tipo=MedidaClinicaService.Registraveis.First(t=>t.RotuloSegundoValor!=null);
        var r=await Posto.RegistrarMedidaAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),svc.Hoje,tipo.Codigo,120,80,null),default);
        var f=Json(await Posto.FichaAsync(sessao,horario.PacienteId,0,default));
        await Posto.CancelarMedidaAsync(sessao,horario.PacienteId,r.Id,new(Guid.NewGuid(),f.GetProperty("medidas")[0].GetProperty("versao").GetString()!,"Aparelho fictício descalibrado"),default);
        f=Json(await Posto.FichaAsync(sessao,horario.PacienteId,0,default));
        Assert.Equal(0,f.GetProperty("medidas").GetArrayLength());
        var cancelada=Assert.Single(f.GetProperty("medidasCanceladas").EnumerateArray());
        Assert.Equal("Aparelho fictício descalibrado",cancelada.GetProperty("motivoCancelamento").GetString());
    }

    [Fact] public async Task Exame_lancado_por_engano_se_cancela_com_motivo_e_versao()
    {
        await PrepararBSV();await Enfermeira();
        var r=await Posto.RegistrarExameAsync(sessao,horario.PacienteId,new(Guid.NewGuid(),svc.Hoje,"Exame fictício","Não reagente",null,null,null,null),default);
        var f=Json(await Posto.FichaAsync(sessao,horario.PacienteId,0,default));
        var versao=f.GetProperty("exames")[0].GetProperty("versao").GetString()!;
        var vazio=await Assert.ThrowsAsync<InvalidOperationException>(()=>Posto.CancelarExameAsync(sessao,horario.PacienteId,r.Id,new(Guid.NewGuid(),versao,"  "),default));
        Assert.True(ErroFormularioTablet.EhPublico(vazio));
        await db.Entry(sessao).ReloadAsync();
        await Assert.ThrowsAsync<ConflitoClinicoTablet>(()=>Posto.CancelarExameAsync(sessao,horario.PacienteId,r.Id,new(Guid.NewGuid(),"versao-antiga","Lançado no paciente errado"),default));
        await db.Entry(sessao).ReloadAsync();
        await Posto.CancelarExameAsync(sessao,horario.PacienteId,r.Id,new(Guid.NewGuid(),versao,"Lançado no paciente errado"),default);
        db.ChangeTracker.Clear();
        var exame=await db.ResultadosExame.SingleAsync();
        Assert.NotNull(exame.CanceladoEm); // a linha fica: registro clínico não se apaga
        Assert.Equal(0,Json(await Posto.FichaAsync(sessao,horario.PacienteId,0,default)).GetProperty("exames").GetArrayLength());
    }

    [Fact] public async Task Infusao_externa_no_futuro_diz_qual_campo_esta_errado()
    {
        await Preparar();await Enfermeira();
        db.Usuarios.Add(new UsuarioSistema {Nome="Médico B",Login="medico.b",Perfil=PerfilAcesso.Profissional,ProfissionalId=outro.ProfissionalId});await db.SaveChangesAsync();
        var pedido=new InfusaoExternaTablet(Guid.NewGuid(),new(horario.PacienteId,outro.ProfissionalId!.Value,null,new DateOnly(2099,1,1),new(8,0),"Execução fictícia","Orientação médica externa fictícia"));
        // A regra comum de datas digitadas (#69) responde com a sua exceção, que também é InvalidOperationException.
        var e=await Assert.ThrowsAnyAsync<InvalidOperationException>(()=>Posto.RegistrarInfusaoExternaAsync(sessao,horario.PacienteId,pedido,default));
        Assert.True(ErroFormularioTablet.EhPublico(e));
        Assert.Contains("data da prescrição",e.Message);Assert.Contains("futuro",e.Message);
    }

    [Fact] public async Task Apos_aplicacao_antes_da_chegada_e_recusado()
    {
        await PrepararBSV();await Enfermeira();
        var pedido=new ObservacoesEnfermagemTablet(Guid.NewGuid(),svc.Hoje,horario.Id,
            [new(new(9,0),"Chegada fictícia",false,new SinaisVitais(120,80,72,18,SaturacaoOxigenio:98),NegaAlergia:true,FaseAtendimento:"Chegada"),
             new(new(8,0),"Após aplicação fictícia",false,new SinaisVitais(118,78,70,17,SaturacaoOxigenio:99),FaseAtendimento:"AposAplicacao")]);
        var e=await Assert.ThrowsAsync<InvalidOperationException>(()=>Posto.RegistrarObservacoesEnfermagemAsync(sessao,horario.PacienteId,pedido,default));
        Assert.True(ErroFormularioTablet.EhPublico(e));
        Assert.Contains("não pode ser antes da chegada",e.Message);
    }

    /// <summary>D128 (PR 108, F10.15): a chegada salva depois do após já gravado não fica depois dele; igual ou antes passa.</summary>
    [Fact] public async Task D128_chegada_depois_do_apos_ja_salvo_e_recusada_e_igual_passa()
    {
        await PrepararBSV();await Enfermeira();
        await Posto.RegistrarObservacoesEnfermagemAsync(sessao,horario.PacienteId,new ObservacoesEnfermagemTablet(Guid.NewGuid(),svc.Hoje,horario.Id,
            [new(new(6,5),"Após aplicação fictícia",false,new SinaisVitais(118,78,70,17,SaturacaoOxigenio:99),FaseAtendimento:"AposAplicacao")]),default);
        await db.Entry(sessao).ReloadAsync();
        var depois=new ObservacoesEnfermagemTablet(Guid.NewGuid(),svc.Hoje,horario.Id,
            [new(new(6,7),"Chegada fictícia",false,new SinaisVitais(120,80,72,18,SaturacaoOxigenio:98),NegaAlergia:true,FaseAtendimento:"Chegada")]);
        var e=await Assert.ThrowsAsync<InvalidOperationException>(()=>Posto.RegistrarObservacoesEnfermagemAsync(sessao,horario.PacienteId,depois,default));
        Assert.True(ErroFormularioTablet.EhPublico(e));
        Assert.Equal("A chegada (06:07) não pode ser depois do registro após a aplicação (06:05). Confira a hora.",e.Message);
        await db.Entry(sessao).ReloadAsync();
        var igual=new ObservacoesEnfermagemTablet(Guid.NewGuid(),svc.Hoje,horario.Id,
            [new(new(6,5),"Chegada fictícia",false,new SinaisVitais(120,80,72,18,SaturacaoOxigenio:98),NegaAlergia:true,FaseAtendimento:"Chegada")]);
        Assert.Single((await Posto.RegistrarObservacoesEnfermagemAsync(sessao,horario.PacienteId,igual,default)).Ids);
    }

    [Fact] public async Task Pendencias_contam_a_propria_infusao_em_rascunho_e_a_lista_fica_na_fila()
    {
        await Preparar();await Folha(SituacaoPrescricao.Rascunho);await Folha();
        var r=Json(await Posto.PendenciasAsync(sessao,0,default));
        Assert.Equal(1,r.GetProperty("rascunhosInfusao").GetInt32());
        Assert.False(r.TryGetProperty("infusoes",out _));
        await Enfermeira();
        Assert.Equal(0,Json(await Posto.PendenciasAsync(sessao,0,default)).GetProperty("rascunhosInfusao").GetInt32());
    }

    /// <summary>D264 (PR 112): "Documentos para assinar" mostrava RECEITUARIOCONTROLEESPECIAL e RELATORIOEVOLUCAO, o nome interno do tipo.</summary>
    [Fact] public async Task D264_o_papel_para_assinar_vai_ao_posto_com_o_nome_em_portugues()
    {
        await Preparar();
        TipoDocumentoClinico[] tipos=[TipoDocumentoClinico.Receita,TipoDocumentoClinico.ReceituarioControleEspecial,TipoDocumentoClinico.PedidoExame,TipoDocumentoClinico.RelatorioEvolucao];
        foreach(var t in tipos)db.DocumentosClinicos.Add(new DocumentoClinico {Numero="2026/99"+(int)t,CodigoVerificacao="D264"+(int)t,Tipo=t,PacienteId=horario.PacienteId,ProfissionalId=horario.ProfissionalId,Data=svc.Hoje,Corpo="Texto fictício"});
        await db.SaveChangesAsync();
        var docs=Json(await Posto.PendenciasAsync(sessao,0,default)).GetProperty("documentos").EnumerateArray().Select(d=>d.GetProperty("tipo").GetString()).ToList();
        Assert.Equal(["Receita","Receituário de Controle Especial","Pedido de exame","Relatório de evolução"],docs);
    }

    [Fact] public async Task Fila_da_medica_conta_o_registro_externo_que_aguarda_a_enfermagem()
    {
        await Preparar();var f=await Folha(SituacaoPrescricao.Encerrada);
        f.OrigemEnfermagem=true;f.ExigeAssinaturaEletronicaDaExecucao=true;await db.SaveChangesAsync();
        var r=Json(await Posto.FilaAsync(sessao,0,default));
        Assert.Equal(1,r.GetProperty("resumo").GetProperty("externasAguardandoEnfermagem").GetInt32());
    }

    [Fact] public async Task Modelo_de_documento_arquivado_sai_da_busca_e_a_linha_fica()
    {
        await Preparar();
        db.ModelosDocumento.Add(new ModeloDocumento {Nome="Modelo fictício R1-A12",Tipo=TipoDocumentoClinico.Atestado,Corpo="Texto fictício",Ativo=true});
        await db.SaveChangesAsync();
        var lista=Json(await Posto.ModelosDocumentoAsync(sessao,default));
        var m=lista.EnumerateArray().Single(x=>x.GetProperty("nome").GetString()=="Modelo fictício R1-A12");
        var id=m.GetProperty("id").GetInt32();var versao=m.GetProperty("versao").GetString()!;
        await Assert.ThrowsAsync<ConflitoClinicoTablet>(()=>Posto.ArquivarModeloDocumentoAsync(sessao,id,new(Guid.NewGuid(),"versao-antiga"),default));
        await db.Entry(sessao).ReloadAsync();
        await Posto.ArquivarModeloDocumentoAsync(sessao,id,new(Guid.NewGuid(),versao),default);
        Assert.DoesNotContain("Modelo fictício R1-A12",Json(await Posto.ModelosDocumentoAsync(sessao,default)).ToString());
        db.ChangeTracker.Clear();
        Assert.False((await db.ModelosDocumento.SingleAsync(x=>x.Id==id)).Ativo);
        Assert.Contains(await db.Auditoria.ToListAsync(),a=>a.Acao=="TabletModeloDocumentoArquivado");
    }
}
