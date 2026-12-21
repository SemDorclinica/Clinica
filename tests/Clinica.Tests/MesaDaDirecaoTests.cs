using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A Visão geral (dez/2026, antes Mesa da direção): a meta de produção, as notas dos números e a pauta. O que a tela
/// afirma mora em <see cref="MesaDaDirecaoNaTela"/>, puro: a tela só desenha.
/// </summary>
public sealed class MesaDaDirecaoTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 19);

    private static PainelDirecao Painel(decimal entradas = 84_320m, IReadOnlyList<MetaApurada>? metas = null,
        IReadOnlyList<AlertaDirecao>? alertas = null, decimal? anterior = 75_000m) =>
        new(Hoje, entradas, 62_840m, anterior,
            new ResumoContas(0, 0, 0, 0, 0), new ResumoRecebiveis(0, 0, 0, null),
            0, 0, 0, 0,
            metas ?? [], 0, 0, 0,
            alertas ?? [], []);

    private static MetaApurada MetaFaturamento(decimal alvo, decimal? realizado, decimal? projecao, int? profissional = null, string? segmento = null) =>
        new(IndicadorMeta.Faturamento, 2026, 10, alvo, realizado, projecao, profissional, profissional is null ? null : "Dra. Ana", segmento);

    [Fact]
    public void Sem_meta_o_cartao_nao_inventa_alvo()
    {
        Assert.Null(MesaDaDirecaoNaTela.MetaDeProducao(Painel()));
        Assert.Null(MesaDaDirecaoNaTela.MetaDeProducao(Painel(metas: [MetaFaturamento(0m, 9_000m, null)])));
        Assert.Equal("sem meta para este mês", MesaDaDirecaoNaTela.NotaDaProducao(null));
    }

    [Fact]
    public void A_producao_usa_a_meta_da_clinica_inteira_e_nao_a_de_um_profissional_ou_recorte()
    {
        var meta = MesaDaDirecaoNaTela.MetaDeProducao(Painel(metas:
        [
            MetaFaturamento(30_000m, 20_000m, 32_000m, profissional: 7),
            MetaFaturamento(50_000m, 30_000m, 45_000m, segmento: "BSV"),
            MetaFaturamento(140_000m, 84_320m, 131_600m)
        ]));

        Assert.Equal(140_000m, meta!.Alvo);
        var conta = CalculoDaMeta.De(meta, Hoje);
        Assert.True(conta.EmRisco); // no ritmo do mês, fecha em 131.600
        Assert.StartsWith("60% da meta de ", MesaDaDirecaoNaTela.NotaDaProducao(conta));
        Assert.EndsWith("por dia útil (10 dias úteis)", MesaDaDirecaoNaTela.NotaDaProducao(conta));
    }

    [Fact]
    public void Meta_batida_e_antes_do_quinto_dia_a_nota_diz_so_o_que_sabe()
    {
        var batida = CalculoDaMeta.De(MetaFaturamento(80_000m, 84_320m, 120_000m), Hoje);
        Assert.EndsWith("meta batida", MesaDaDirecaoNaTela.NotaDaProducao(batida));
        Assert.False(batida.EmRisco);

        // Sem projeção (o serviço não projeta antes do dia 5): nada a afirmar sobre o fim do mês.
        var cedo = CalculoDaMeta.De(MetaFaturamento(140_000m, 9_000m, null), Hoje);
        Assert.False(cedo.EmRisco);
        Assert.Null(cedo.Selo());
        Assert.Equal("ainda não foi possível medir", MesaDaDirecaoNaTela.NotaDaProducao(CalculoDaMeta.De(MetaFaturamento(140_000m, null, null), Hoje)));
    }

    [Fact]
    public void A_barra_da_meta_vai_ate_o_fim_e_nao_passa()
    {
        Assert.Equal(0.5, CalculoDaMeta.De(MetaFaturamento(100_000m, 50_000m, 80_000m), Hoje).Fracao, 3);
        Assert.Equal(1.0, CalculoDaMeta.De(MetaFaturamento(100_000m, 125_000m, 150_000m), Hoje).Fracao, 3);
    }

    [Fact]
    public void A_pauta_poe_o_perigo_primeiro_e_cada_item_leva_a_tela_que_resolve()
    {
        var pauta = MesaDaDirecaoNaTela.Pauta(Painel(alertas:
        [
            new AlertaDirecao(AssuntoDirecao.ProntuarioEmAberto, "9 sessões sem evolução", "", GravidadeDirecao.Aviso),
            new AlertaDirecao(AssuntoDirecao.ContasVencidas, "3 contas a pagar vencidas", "", GravidadeDirecao.Perigo),
            new AlertaDirecao(AssuntoDirecao.MetaEmRisco, "Meta em risco", "", GravidadeDirecao.Info)
        ]));

        Assert.Equal([AssuntoDirecao.ContasVencidas, AssuntoDirecao.ProntuarioEmAberto, AssuntoDirecao.MetaEmRisco],
            pauta.Select(i => i.Assunto));
        Assert.Equal("contas", pauta[0].ChaveDestino);
        Assert.Equal("Contas a pagar/receber", pauta[0].Modulo); // 21/12/2026: o setor da direção (Entradas e Saídas viraram um), nunca "Financeiro"
        // D153: a pauta leva à mesma lista do cartão "Sessões sem evolução" (a da clínica).
        Assert.Equal("agenda-sem-evolucao", pauta[1].ChaveDestino);
        Assert.Equal("indicadores-metas", pauta[2].ChaveDestino); // dez/2026: as metas moram na aba de Resultados
    }

    /// <summary>21/12/2026: a conferência do caixa do dia saiu da Gestão, e o cartão se confirma na aba Conferir.</summary>
    [Fact]
    public void A_pauta_nao_pede_o_caixa_do_dia_e_o_deposito_atrasado_leva_a_Conferir()
    {
        var pauta = MesaDaDirecaoNaTela.Pauta(Painel(alertas:
        [
            new AlertaDirecao(AssuntoDirecao.CaixaNaoConferido, "2 dias sem conferir a gaveta", "", GravidadeDirecao.Aviso),
            new AlertaDirecao(AssuntoDirecao.DepositoAtrasado, "1 venda sem depósito", "", GravidadeDirecao.Perigo)
        ]));

        Assert.Equal("contas-conferir", Assert.Single(pauta).ChaveDestino);
    }

    [Fact]
    public void Todo_assunto_tem_destino_e_acao()
    {
        foreach (var assunto in Enum.GetValues<AssuntoDirecao>())
        {
            var (chave, acao, modulo) = MesaDaDirecaoNaTela.Destino(assunto);
            Assert.False(string.IsNullOrWhiteSpace(chave), assunto.ToString());
            Assert.False(string.IsNullOrWhiteSpace(acao), assunto.ToString());
            Assert.False(string.IsNullOrWhiteSpace(modulo), assunto.ToString());
        }
    }

    /// <summary>21/12/2026: o alerta do estoque abre a aba Estoque no chip dele, não a tela inteira com abas dentro.</summary>
    [Fact]
    public void Alerta_do_estoque_abre_no_chip_dele()
    {
        Assert.Equal("estoque-minimo", MesaDaDirecaoNaTela.Destino(AssuntoDirecao.EstoqueMinimo).Chave);
        Assert.Equal("estoque-validades", MesaDaDirecaoNaTela.Destino(AssuntoDirecao.EstoqueValidade).Chave);
        Assert.Equal("Estoque e compras", MesaDaDirecaoNaTela.Destino(AssuntoDirecao.EstoqueMinimo).Modulo);
    }

    /// <summary>
    /// Homologação 21/12/2026: "Quem deve" abria a tela antiga de inadimplência. O alerta abre Contas no lado do que
    /// entra (a aba A receber), onde a conta vencida se baixa, adia ou cancela. A tela antiga continua na chave dela.
    /// </summary>
    [Fact]
    public void Pacientes_devendo_abre_as_contas_a_receber()
    {
        var (chave, acao, modulo) = MesaDaDirecaoNaTela.Destino(AssuntoDirecao.PacientesDevendo);
        Assert.Equal("contas-receber", chave);
        Assert.Equal("Ver contas a receber", acao);
        Assert.Equal("Contas a pagar/receber", modulo);
    }

    /// <summary>
    /// 21/12/2026: a Mesa dizia 329 sessões e Tendências 324 no mesmo mês. Agora a regra é uma só, e as telas dizem a
    /// mesma coisa em vez de apontar uma para a outra.
    /// </summary>
    [Fact]
    public void As_sessoes_dizem_a_mesma_regra_em_toda_tela()
    {
        Assert.Contains("Atendimentos com presença confirmada", NumerosDaDirecao.Sessoes);

        Assert.Contains("Atendimentos com presença confirmada", TendenciaNaTela.NotaDasSessoes);
        Assert.DoesNotContain("horários da agenda", TendenciaNaTela.DicaDasSessoes);
    }

    [Fact]
    public void As_sessoes_e_a_ocupacao_dizem_o_que_falta_em_vez_de_zero()
    {
        var agenda = new IndicadoresAgenda(40, 27, 3, 2, 1, 20, 600, 1_200) { SessoesRealizadas = 29, SessoesSemHorario = 2 };
        Assert.Equal("3 faltas (10%) · 2 sem horário na agenda", MesaDaDirecaoNaTela.NotaDasSessoes(agenda));
        Assert.Equal("da jornada, de 1º até hoje", MesaDaDirecaoNaTela.NotaDaOcupacao(agenda));

        var semJornada = new IndicadoresAgenda(0, 0, 0, 0, 0, 0, 0, 0);
        Assert.Equal("sem horário fechado no mês", MesaDaDirecaoNaTela.NotaDasSessoes(semJornada));
        Assert.Equal("sem jornada cadastrada", MesaDaDirecaoNaTela.NotaDaOcupacao(semJornada));

        Assert.Equal("a agenda não pôde ser lida", MesaDaDirecaoNaTela.NotaDasSessoes(null));
        Assert.Equal("a agenda não pôde ser lida", MesaDaDirecaoNaTela.NotaDaOcupacao(null));
    }

    /// <summary>Decisão de 21/12/2026: sem conta bancária e saldo na Gestão. A pauta não pode voltar a cobrar o extrato.</summary>
    [Fact]
    public void Nenhum_assunto_da_pauta_leva_a_banco_ou_saldo()
    {
        foreach (var assunto in Enum.GetValues<AssuntoDirecao>())
        {
            var (chave, acao, _) = MesaDaDirecaoNaTela.Destino(assunto);
            Assert.DoesNotContain("banc", (assunto + chave + acao).ToLowerInvariant());
            Assert.DoesNotContain("saldo", (assunto + chave + acao).ToLowerInvariant());
        }
    }

    [Theory]
    [InlineData(0.12, "12% acima do mesmo trecho do mês passado")]
    [InlineData(-0.3, "30% abaixo do mesmo trecho do mês passado")]
    [InlineData(0.001, "igual ao mesmo trecho do mês passado")]
    public void A_variacao_e_dita_em_palavras(double variacao, string frase) =>
        Assert.Equal(frase, MesaDaDirecaoNaTela.FraseVariacao(variacao));

    [Fact]
    public void Sem_base_de_comparacao_nao_ha_frase_de_variacao() =>
        Assert.Null(MesaDaDirecaoNaTela.FraseVariacao(null));
}
