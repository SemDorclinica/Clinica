using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>A eletro das Unimed (#15): dois itens por sessão, a eletro conta pelo atendimento, fixo uma vez.</summary>
public class RepasseDaSessaoComEletroTests
{
    private static readonly ItemDaSessao Acu = new(TipoCodigo.Acupuntura, 106.33m);
    private static readonly ItemDaSessao Eletro = new(TipoCodigo.Eletroacupuntura, 350m);

    [Fact]
    public void Percentual_incide_sobre_a_soma_dos_dois_itens()
    {
        RepasseDaSessaoComEletro.Calcular(BaseRepasse.PercentualDaReceita, 50m, null, [Acu, Eletro])
            .Should().Be(228.17m); // (106,33 + 350) x 50% = 228,165 -> 228,17
    }

    [Fact]
    public void Fixo_paga_uma_vez_por_sessao_mesmo_com_eletro()
    {
        RepasseDaSessaoComEletro.Calcular(BaseRepasse.ValorPorAtendimento, null, 80m, [Acu, Eletro])
            .Should().Be(80m);
    }

    [Fact]
    public void Ordem_invertida_dos_codigos_da_o_mesmo_resultado()
    {
        var a = RepasseDaSessaoComEletro.Calcular(BaseRepasse.PercentualDaReceita, 40m, null, [Acu, Eletro]);
        var b = RepasseDaSessaoComEletro.Calcular(BaseRepasse.PercentualDaReceita, 40m, null, [Eletro, Acu]);
        b.Should().Be(a);
    }

    [Fact]
    public void Previsao_conta_a_eletro_pelo_atendimento_com_ou_sem_baixa()
    {
        var guias = new List<GuiaNaPrevisao>
        {
            new(1, "UnimedPadrao", true, 0m, null, null, 106.33m),                   // acupuntura
            new(2, "UnimedPadrao", true, 0m, null, null, 350m, Eletro: true),       // eletro, guia baixada
            new(3, "UnimedPadrao", false, 0m, null, null, 350m, Eletro: true),      // eletro, guia não baixada: conta igual
        };
        var p = PrevisaoDeRecebimentoDoMes.Montar(guias, [], null);
        p.Total.Should().Be(806.33m);
        p.EletroContada.Should().Be(new FaixaDaPrevisao(700m, 2));
        p.Fecha.Should().BeTrue();
    }
}
