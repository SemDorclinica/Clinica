using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>A eletro das Unimed (#15): dois itens por sessão, eletro só com o 2º código, fixo uma vez.</summary>
public class RepasseDaSessaoComEletroTests
{
    private static readonly ItemDaSessao Acu = new(TipoCodigo.Acupuntura, 106.33m, true);
    private static readonly ItemDaSessao Eletro = new(TipoCodigo.Eletroacupuntura, 350m, true);
    private static readonly ItemDaSessao EletroSemCodigo = new(TipoCodigo.Eletroacupuntura, 350m, false);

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
    public void Eletro_sem_segundo_codigo_fica_fora_do_repasse()
    {
        RepasseDaSessaoComEletro.Calcular(BaseRepasse.PercentualDaReceita, 50m, null, [Acu, EletroSemCodigo])
            .Should().Be(53.17m); // só a acupuntura: 106,33 x 50% = 53,165 -> 53,17
        RepasseDaSessaoComEletro.ItensQueContam([Acu, EletroSemCodigo]).Should().ContainSingle(i => i.Tipo == TipoCodigo.Acupuntura);
    }

    [Fact]
    public void Ordem_invertida_dos_codigos_da_o_mesmo_resultado()
    {
        var a = RepasseDaSessaoComEletro.Calcular(BaseRepasse.PercentualDaReceita, 40m, null, [Acu, Eletro]);
        var b = RepasseDaSessaoComEletro.Calcular(BaseRepasse.PercentualDaReceita, 40m, null, [Eletro, Acu]);
        b.Should().Be(a);
    }

    [Fact]
    public void Previsao_so_conta_a_eletro_com_o_segundo_codigo_e_separa_as_que_faltam()
    {
        var guias = new List<GuiaNaPrevisao>
        {
            new(1, "UnimedPadrao", true, 0m, null, null, 106.33m),                   // acupuntura, 1º código
            new(2, "UnimedPadrao", true, 0m, null, null, 350m, Eletro: true),       // eletro com 2º código
            new(3, "UnimedPadrao", false, 0m, null, null, 350m, Eletro: true),      // eletro sem 2º código
        };
        var p = PrevisaoDeRecebimentoDoMes.Montar(guias, [], null);
        p.Total.Should().Be(456.33m);
        p.EletroContada.Should().Be(new FaixaDaPrevisao(350m, 1));
        p.EletroSemSegundoCodigo.Should().Be(1);
        p.Fecha.Should().BeTrue();
    }
}
