using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>A conta da meta: porcentagem para baixo, falta nunca negativa, ritmo por dia útil contando hoje.</summary>
public class CalculoDaMetaTests
{
    private static CalculoDaMeta Meta(decimal alvo, decimal? realizado, DateOnly hoje, IndicadorMeta i = IndicadorMeta.Faturamento, decimal? projecao = null)
        => CalculoDaMeta.Calcular(i, 2026, 12, alvo, realizado, projecao, hoje);

    [Fact]
    public void Porcentagem_arredonda_para_baixo_e_so_da_100_quando_chega()
    {
        Meta(1000m, 999.99m, new(2026, 12, 21)).Percentual.Should().Be(99);
        Meta(1000m, 1000m, new(2026, 12, 21)).Percentual.Should().Be(100);
        Meta(1000m, 1255m, new(2026, 12, 21)).Percentual.Should().Be(125);
        Meta(1000m, null, new(2026, 12, 21)).Percentual.Should().BeNull();
    }

    [Fact]
    public void Falta_nunca_e_negativa()
    {
        var batida = Meta(1000m, 1200m, new(2026, 12, 21));
        batida.Falta.Should().Be(0m);
        batida.RitmoPorDiaUtil.Should().BeNull();
        batida.Frase().Should().Be("meta batida");
    }

    [Fact]
    public void Dias_uteis_contam_hoje_e_pulam_fim_de_semana_e_feriado_nacional()
    {
        // 21/12/2026 é segunda: 21, 22, 23, 24, 28, 29, 30 e 31 (o Natal, sexta, não conta).
        CalculoDaMeta.DiasUteisQueFaltam(2026, 12, new(2026, 12, 21)).Should().Be(8);
        CalculoDaMeta.DiasUteisQueFaltam(2026, 12, new(2026, 12, 31)).Should().Be(1);
        CalculoDaMeta.DiasUteisQueFaltam(2026, 11, new(2026, 12, 21)).Should().Be(0);
        CalculoDaMeta.DiasUteisQueFaltam(2027, 1, new(2026, 12, 21)).Should().Be(20);
    }

    [Fact]
    public void Ritmo_e_a_falta_pelos_dias_uteis_em_dinheiro_com_centavos_e_em_sessao_para_cima()
    {
        Meta(100_000m, 60_000m, new(2026, 12, 21)).RitmoPorDiaUtil.Should().Be(5_000m);
        Meta(100m, 63m, new(2026, 12, 21), IndicadorMeta.Sessoes).RitmoPorDiaUtil.Should().Be(5m); // 37 ÷ 8 = 4,6
        Meta(80m, 60m, new(2026, 12, 21), IndicadorMeta.Ocupacao).RitmoPorDiaUtil.Should().BeNull();
    }

    [Fact]
    public void A_frase_diz_o_que_falta_e_o_ritmo()
    {
        Meta(100m, 63m, new(2026, 12, 21), IndicadorMeta.Sessoes).Frase()
            .Should().Be("faltam 37 sessões · 5 sessões por dia útil (8 dias úteis)");
        Meta(80m, 60m, new(2026, 12, 21), IndicadorMeta.Ocupacao).Frase().Should().Be("faltam 20 pontos");
        Meta(100m, null, new(2026, 12, 21)).Frase().Should().Be("ainda não foi possível medir");
    }

    [Fact]
    public void O_selo_so_fala_do_ritmo_quando_ha_projecao()
    {
        Meta(100m, 63m, new(2026, 12, 3), projecao: null).Selo().Should().BeNull();
        Meta(100m, 63m, new(2026, 12, 21), projecao: 90m).Selo().Should().Be(("em risco", TomDaMeta.Aviso));
        Meta(100m, 63m, new(2026, 12, 21), projecao: 110m).Selo().Should().Be(("no ritmo", TomDaMeta.Sucesso));
        Meta(100m, 100m, new(2026, 12, 21), projecao: 110m).Selo().Should().Be(("batida", TomDaMeta.Sucesso));
    }
}
