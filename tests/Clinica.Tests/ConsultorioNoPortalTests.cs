using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// As telas do Consultório no portal (dez/2026, issue #196). Cada leitura é EXECUTADA aqui, porque a
/// tradução da consulta só se prova rodando, e as escritas provam o duplo toque (idempotência), a
/// versão antiga e a frase do serviço que chega ao portal.
/// </summary>
public sealed partial class AtendimentoTabletTests
{
    [Fact] public async Task Portal_mostra_a_semana_so_de_quem_entrou()
    {
        await Preparar();
        var semana = Json(await Posto.SemanaAsync(sessao, null, default));
        Assert.False(semana.GetProperty("daClinica").GetBoolean());
        Assert.Equal(7, semana.GetProperty("dias").GetArrayLength());
        var sessoes = semana.GetProperty("dias").EnumerateArray().SelectMany(d => d.GetProperty("sessoes").EnumerateArray()).ToList();
        Assert.Single(sessoes);
        Assert.Equal(horario.Id, sessoes[0].GetProperty("agendamentoId").GetInt32());
        Assert.Contains(semana.GetProperty("dias").EnumerateArray(), d => d.GetProperty("ehHoje").GetBoolean());
    }

    [Fact] public async Task Portal_traz_a_semana_para_a_ponta_quando_a_data_estoura()
    {
        await Preparar();
        var semana = Json(await Posto.SemanaAsync(sessao, new DateOnly(9999, 12, 31), default));
        Assert.False(string.IsNullOrWhiteSpace(semana.GetProperty("aviso").GetString()));
    }

    [Fact] public async Task Portal_le_numeros_exames_e_prontuarios_com_a_regra_do_app()
    {
        await Preparar();
        var numeros = Json(await Posto.NumerosAsync(sessao, "período que não existe", default));
        Assert.Equal(Clinica.Application.Modelos.MeusNumerosNaTela.PeriodoPadrao, numeros.GetProperty("periodo").GetString());
        Assert.Equal(8, numeros.GetProperty("cartoes").GetArrayLength());
        var exames = Json(await Posto.PedidosDeExameAsync(sessao, default));
        Assert.Equal(0, exames.GetProperty("pedidos").GetArrayLength());
        var prontuarios = Json(await Posto.ProntuariosAsync(sessao, default));
        Assert.DoesNotContain(prontuarios.GetProperty("linhas").EnumerateArray(), l => l.GetProperty("pacienteId").GetInt32() == outro.PacienteId);
    }

    [Fact] public async Task Portal_mostra_a_curva_da_dor_e_audita_a_leitura()
    {
        await Preparar();
        var dor = Json(await Posto.EvolucaoDaDorAsync(sessao, horario.PacienteId, default));
        Assert.False(dor.GetProperty("temCurva").GetBoolean());
        Assert.True(await db.Auditoria.AnyAsync(e => e.Acao == "TabletEvolucaoDorConsultada" && e.PacienteId == horario.PacienteId));
        await Assert.ThrowsAsync<RecursoClinicoIndisponivel>(() => Posto.EvolucaoDaDorAsync(sessao, 999999, default));
    }

    [Fact] public async Task Portal_aplica_escala_uma_vez_mesmo_com_dois_toques_e_cancela_pela_versao()
    {
        await Preparar();
        var lista = Json(await Posto.AvaliacoesAsync(sessao, horario.PacienteId, null, false, default));
        Assert.True(lista.GetProperty("podeAplicar").GetBoolean());
        var codigo = lista.GetProperty("escolhido").GetString()!;
        var instrumento = AvaliacaoClinicaService.Instrumento(codigo)!;
        var respostas = instrumento.Itens.ToDictionary(i => i.Codigo, i => i.Opcoes[0].Valor);
        var pedido = new AvaliacaoTablet(Guid.NewGuid(), codigo, respostas, svc.Hoje, "Aplicação fictícia");

        var primeira = await Posto.AplicarAvaliacaoAsync(sessao, horario.PacienteId, pedido, default);
        var segunda = await Posto.AplicarAvaliacaoAsync(sessao, horario.PacienteId, pedido, default);
        Assert.Equal(primeira.Id, segunda.Id);
        Assert.Equal(1, await db.AvaliacoesClinicas.CountAsync(a => a.PacienteId == horario.PacienteId));

        var vazia = await Assert.ThrowsAsync<InvalidOperationException>(() => Posto.AplicarAvaliacaoAsync(sessao, horario.PacienteId,
            pedido with { Idempotencia = Guid.NewGuid(), Respostas = [] }, default));
        Assert.True(ErroFormularioTablet.EhPublico(vazia));
        var futura = await Assert.ThrowsAsync<InvalidOperationException>(() => Posto.AplicarAvaliacaoAsync(sessao, horario.PacienteId,
            pedido with { Idempotencia = Guid.NewGuid(), Data = svc.Hoje.AddDays(1) }, default));
        Assert.True(ErroFormularioTablet.EhPublico(futura));

        await Assert.ThrowsAsync<ConflitoClinicoTablet>(() => Posto.CancelarAvaliacaoAsync(sessao, horario.PacienteId, primeira.Id,
            new(Guid.NewGuid(), "versão antiga", "Aplicada no paciente errado"), default));
        var atual = Json(await Posto.AvaliacoesAsync(sessao, horario.PacienteId, codigo, false, default));
        var versao = atual.GetProperty("aplicadas")[0].GetProperty("versao").GetString()!;
        await Posto.CancelarAvaliacaoAsync(sessao, horario.PacienteId, primeira.Id, new(Guid.NewGuid(), versao, "Aplicada no paciente errado"), default);
        Assert.NotNull((await db.AvaliacoesClinicas.SingleAsync(a => a.Id == primeira.Id)).CanceladaEm);
    }

    [Fact] public async Task Portal_cadastra_medicamento_uma_vez_e_diz_o_campo_que_falta()
    {
        await Preparar();
        var lista = Json(await Posto.MedicamentosAsync(sessao, null, default));
        Assert.True(lista.GetProperty("total").GetInt32() > 0);
        var pedido = new MedicamentoTablet(Guid.NewGuid(), null, "Medicamento fictício de teste", "Princípio fictício", "10 mg", null);
        await Posto.SalvarMedicamentoAsync(sessao, pedido, default);
        await Posto.SalvarMedicamentoAsync(sessao, pedido, default);
        Assert.Equal(1, await db.MedicamentosCadastro.CountAsync(m => m.Nome == "Medicamento fictício de teste"));
        var achado = Json(await Posto.MedicamentosAsync(sessao, "fictício de teste", default));
        Assert.Equal(1, achado.GetProperty("encontrados").GetInt32());

        var semNome = await Assert.ThrowsAsync<InvalidOperationException>(() => Posto.SalvarMedicamentoAsync(sessao,
            pedido with { Idempotencia = Guid.NewGuid(), Nome = " " }, default));
        Assert.Equal("Informe o nome do medicamento.", semNome.Message);
    }

    [Fact] public async Task Enfermeira_nao_abre_o_cadastro_de_medicamentos_pelo_portal()
    {
        await Preparar(); await Enfermeira();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Posto.MedicamentosAsync(sessao, null, default));
        var semana = Json(await Posto.SemanaAsync(sessao, null, default));
        Assert.True(semana.GetProperty("daClinica").GetBoolean());
    }
}
