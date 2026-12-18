using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>A DRE gerencial pelo atendimento: as contas e as frases, puras (o serviço só soma o que o banco der).</summary>
public class DreGerencialTests
{
    [Fact]
    public void Margem_e_produzido_menos_repasse_e_resultado_e_margem_menos_despesas()
    {
        var d = new DreGerencial(2026, 12, Produzido: 10_000m, AtendimentosComPreco: 50, AtendimentosSemPreco: 0,
            Repasse: 4_000m, Despesas: 3_500m);

        d.MargemDeContribuicao.Should().Be(6_000m);
        d.Resultado.Should().Be(2_500m);
        DreGerencialNaTela.MargemSobreProduzido(d).Should().Be("60%");
    }

    [Fact]
    public void Sem_producao_a_margem_e_traco_e_nao_zero()
    {
        var d = new DreGerencial(2026, 12, 0m, 0, 0, 0m, 800m);

        DreGerencialNaTela.MargemSobreProduzido(d).Should().Be("—");
        d.Resultado.Should().Be(-800m);
    }

    [Fact]
    public void Atendimento_sem_preco_fica_dito_e_fora_do_produzido()
    {
        var d = new DreGerencial(2026, 12, 1_000m, 10, 3, 0m, 0m);

        DreGerencialNaTela.SemPreco(d).Should().Be("3 atendimentos sem preço apurado ficaram de fora do produzido.");
        DreGerencialNaTela.SemPreco(new DreGerencial(2026, 12, 1_000m, 10, 0, 0m, 0m)).Should().BeNull();
    }

    [Fact]
    public void Mes_sem_nada_e_vazio()
    {
        new DreGerencial(2026, 12, 0m, 0, 0, 0m, 0m).Vazio.Should().BeTrue();
        new DreGerencial(2026, 12, 0m, 0, 2, 0m, 0m).Vazio.Should().BeFalse("atendimento sem preço ainda é o que o mês tem para apurar");
    }
}
