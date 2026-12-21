using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A mesa da direção (out/2026): a régua do mês, a pauta e as listas. O que a tela afirma
/// mora em <see cref="MesaDaDirecaoNaTela"/>, puro — a tela só desenha.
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
    public void Sem_meta_a_regua_nao_inventa_alvo_e_mostra_o_recebido()
    {
        var r = MesaDaDirecaoNaTela.Regua(Painel());
        Assert.False(r.TemMeta);
        Assert.Null(r.Selo);
        Assert.Equal(84_320m, r.Recebido);
        Assert.Equal(19, r.Dia);
        Assert.Equal(31, r.DiasNoMes);
    }

    [Fact]
    public void A_regua_usa_a_meta_de_faturamento_da_clinica_inteira_e_nao_a_de_um_profissional()
    {
        var r = MesaDaDirecaoNaTela.Regua(Painel(metas:
        [
            MetaFaturamento(30_000m, 20_000m, 32_000m, profissional: 7),
            MetaFaturamento(50_000m, 30_000m, 45_000m, segmento: "BSV"),
            MetaFaturamento(140_000m, 84_320m, 131_600m)
        ]));
        Assert.Equal(140_000m, r.Meta);
        Assert.Equal(131_600m, r.Projecao);
        Assert.True(r.SeloEmRisco);
        Assert.Equal("Projeção R$ 8.400 abaixo da meta", r.Selo);
    }

    [Fact]
    public void Meta_batida_e_antes_do_quinto_dia_o_selo_diz_so_o_que_sabe()
    {
        var batida = MesaDaDirecaoNaTela.Regua(Painel(metas: [MetaFaturamento(80_000m, 84_320m, 120_000m)]));
        Assert.Equal("Meta do mês batida", batida.Selo);
        Assert.False(batida.SeloEmRisco);

        // Sem projeção (o serviço não projeta antes do dia 5): nada a afirmar sobre o fim do mês.
        var cedo = MesaDaDirecaoNaTela.Regua(Painel(metas: [MetaFaturamento(140_000m, 9_000m, null)]));
        Assert.Null(cedo.Selo);
        Assert.Null(cedo.FracaoProjecao);
    }

    [Fact]
    public void A_escala_da_regua_e_a_meta_ou_a_projecao_quando_ela_passa_da_meta()
    {
        var abaixo = MesaDaDirecaoNaTela.Regua(Painel(metas: [MetaFaturamento(100_000m, 50_000m, 80_000m)]));
        Assert.Equal(0.5, abaixo.FracaoRecebida, 3);
        Assert.Equal(0.8, abaixo.FracaoProjecao!.Value, 3);
        Assert.Equal(1.0, abaixo.FracaoMeta!.Value, 3);

        var acima = MesaDaDirecaoNaTela.Regua(Painel(metas: [MetaFaturamento(100_000m, 50_000m, 125_000m)]));
        Assert.Equal(1.0, acima.FracaoProjecao!.Value, 3);
        Assert.Equal(0.8, acima.FracaoMeta!.Value, 3);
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
        Assert.Equal("metas", pauta[2].ChaveDestino);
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
    /// Homologação 21/12/2026: a Mesa dizia 329 sessões e Tendências 324 no mesmo mês. As regras são diferentes de
    /// propósito (atendimento com presença × horário da agenda), e cada tela diz a sua e aponta a outra.
    /// </summary>
    [Fact]
    public void As_sessoes_da_Mesa_e_de_Tendencias_dizem_o_que_contam()
    {
        var dica = MesaDaDirecaoNaTela.DicaDasSessoes(null);
        Assert.Contains("Atendimentos com presença confirmada", dica);
        Assert.Contains("Tendências de atendimento conta os horários da agenda", dica);
        Assert.EndsWith("entra aqui e não lá.", dica);
        Assert.EndsWith(" Ocupação X.", MesaDaDirecaoNaTela.DicaDasSessoes("Ocupação X."));

        Assert.Contains("horários da agenda", TendenciaNaTela.NotaDasSessoes);
        Assert.Contains("A Mesa da Direção", TendenciaNaTela.DicaDasSessoes);
    }

    /// <summary>Homologação 21/12/2026: "R$ 8.414" na Mesa e "R$ 8.414,30" em Contas pareciam dois valores.</summary>
    [Fact]
    public void O_dinheiro_que_se_confere_em_outra_tela_tem_centavos()
    {
        Assert.Equal("R$ 8.414,30", MesaDaDirecaoNaTela.DinheiroExato(8_414.30m));
        Assert.Equal("R$ 8.414", MesaDaDirecaoNaTela.Dinheiro(8_414.30m)); // o número grande segue redondo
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

    [Fact]
    public void Agenda_de_hoje_ordena_pela_ocupacao_e_nao_inventa_zero_para_quem_nao_tem_jornada()
    {
        var lista = MesaDaDirecaoNaTela.AgendaDeHoje(
        [
            new ProdutividadeProfissional(1, "Dra. Marta", 3, 0, 0, 0, 0, 3, 120, 1, 480, 0, null),
            new ProdutividadeProfissional(2, "Dr. Paulo", 4, 2, 0, 0, 0, 6, 360, 1, 480, 2, null),
            new ProdutividadeProfissional(3, "Enf. Joana", 2, 1, 0, 0, 0, 3, 90, 1, 0, 0, null),
            new ProdutividadeProfissional(null, "Sem profissional", 1, 0, 0, 0, 0, 1, 30, 1, 0, 0, null),
            new ProdutividadeProfissional(4, "Dra. Ana", 0, 0, 0, 2, 0, 0, 0, 0, 480, 0, null)
        ]);

        Assert.Equal(["Dr. Paulo", "Dra. Marta", "Enf. Joana"], lista.Select(o => o.Profissional));
        Assert.Equal(0.75, lista[0].Ocupacao!.Value, 3);
        Assert.Null(lista[2].Ocupacao);
    }

    /// <summary>
    /// Homologação 21/12/2026: a lista "Convênios no mês" mostrava "_convenioDoPagamento R$ 0 sem prazo" — um
    /// pagamento velho de teste gravado com o nome da variável no lugar do código (D67, já corrigido). Linha sem
    /// atendimento no mês sai da lista; o pagamento continua no "Já pago pelo mês"; o convênio real só com
    /// atendimento sem preço continua (a tela mostra "sem preço").
    /// </summary>
    [Fact]
    public void A_lista_de_convenios_mostra_so_quem_teve_atendimento_no_mes()
    {
        var dia = new DateOnly(2026, 12, 10);
        var p = PrevisaoDeRecebimentoDoMes.Montar(
            [
                new AtendimentoNaPrevisao(1, dia, "P1", null, null, "Unimed", 120m, false, null),
                new AtendimentoNaPrevisao(2, dia, "P2", null, null, "Amil", 0m, true, null)
            ],
            [], meta: null,
            pagamentosDoConvenio: new Dictionary<string, decimal> { ["_convenioDoPagamento"] = 50m, ["Unimed"] = 20m });

        var lista = MesaDaDirecaoNaTela.ConveniosDaLista(p);

        Assert.Equal(["Unimed", "Amil"], lista.Select(c => c.ConvenioCodigo));
        Assert.Equal(70m, p.RecebidoDoMes);
        Assert.True(p.Fecha);
    }

    [Fact]
    public void O_aviso_do_sem_prazo_diz_que_a_previsao_conta_o_atendimento_no_mes() =>
        Assert.Equal(
            "Prazo de pagamento não informado: Amil, Petrobras. Até ele ser informado, a previsão conta estes atendimentos como a receber neste mês.",
            MesaDaDirecaoNaTela.AvisoDoSemPrazo(["Amil", "Petrobras"]));
}
