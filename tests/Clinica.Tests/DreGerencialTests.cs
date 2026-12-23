using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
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

        DreGerencialNaTela.SemPreco(d).Should().Be("3 atendimentos sem preço apurado: o que falta não entra no produzido.");
        DreGerencialNaTela.SemPreco(new DreGerencial(2026, 12, 1_000m, 10, 0, 0m, 0m)).Should().BeNull();
    }

    [Fact]
    public void Mes_sem_nada_e_vazio()
    {
        new DreGerencial(2026, 12, 0m, 0, 0, 0m, 0m).Vazio.Should().BeTrue();
        new DreGerencial(2026, 12, 0m, 0, 2, 0m, 0m).Vazio.Should().BeFalse("atendimento sem preço ainda é o que o mês tem para apurar");
        new DreGerencial(2027, 1, 0m, 0, 0, 60m, 0m).Vazio.Should().BeFalse("o repasse de uma sessão de mês fechado também é resultado (D235)");
        new DreGerencial(2027, 1, 0m, 0, 0, 0m, 0m) { Taxas = 5m }.Vazio.Should().BeFalse("a taxa também muda o resultado");
        new DreGerencial(2027, 1, 0m, 0, 0, 0m, 0m) { Impostos = 5m }.Vazio.Should().BeFalse("o imposto também muda o resultado");
    }
}

/// <summary>A divisão por categoria (competência) e o ponto de equilíbrio: contas puras.</summary>
public class PontoDeEquilibrioTests
{
    private static readonly DateOnly Inicio = new(2026, 12, 1);
    private static readonly DateOnly Fim = new(2026, 12, 31);

    private static LancamentoDatado L(DateOnly data, TipoLancamento tipo, decimal valor, string? cat,
        StatusLancamento status = StatusLancamento.Realizado) =>
        new(data, null, null, tipo, status, valor, cat);

    [Fact]
    public void Despesas_por_categoria_saem_da_competencia_sem_receita_e_sem_cancelado()
    {
        var lancs = new List<LancamentoDatado>
        {
            L(new(2026, 12, 3), TipoLancamento.Saida, 500m, "Aluguel"),
            L(new(2026, 12, 9), TipoLancamento.Saida, 200m, "Aluguel", StatusLancamento.Previsto),
            L(new(2026, 12, 9), TipoLancamento.Saida, 999m, "Aluguel", StatusLancamento.Cancelado),
            L(new(2026, 12, 9), TipoLancamento.Entrada, 800m, "Convênios"),
            L(new(2026, 12, 12), TipoLancamento.Saida, 50m, null),
            L(new(2026, 11, 28), TipoLancamento.Saida, 700m, "Aluguel") // competência de novembro
        };

        var cats = PontoDeEquilibrioNaTela.DespesasDaCompetencia(lancs, Inicio, Fim);

        cats.Select(c => (c.Categoria, c.Valor)).Should().Equal(("Aluguel", 700m), ("Sem categoria", 50m));
    }

    [Fact]
    public void Ponto_de_equilibrio_arredonda_para_cima_pela_margem_media_com_preco()
    {
        // Produzido 1000, repasse 400 → margem 600 sobre 4 sessões com preço = 150 por sessão.
        // Despesas 1000 ÷ 150 = 6,67 → 7 sessões para empatar.
        var d = new DreGerencial(2026, 12, 1000m, 4, 0, 400m, 1000m) { SessoesRealizadas = 5 };

        var p = PontoDeEquilibrioNaTela.Montar(d);

        p.MargemMediaPorSessao.Should().Be(150m);
        p.SessoesParaEmpatar.Should().Be(7);
        PontoDeEquilibrioNaTela.Frase(p).Should().Contain("7 sessões").And.Contain("fez 5");
    }

    [Fact]
    public void Sem_margem_positiva_o_ponto_e_traco_e_a_frase_diz_por_que()
    {
        var d = new DreGerencial(2026, 12, 300m, 3, 0, 400m, 500m);

        var p = PontoDeEquilibrioNaTela.Montar(d);

        p.SessoesParaEmpatar.Should().BeNull();
        PontoDeEquilibrioNaTela.Sessoes(p.SessoesParaEmpatar).Should().Be("—");
        PontoDeEquilibrioNaTela.Frase(p).Should().Contain("não é positiva");
    }

    [Fact]
    public void Sem_sessao_com_preco_nao_ha_margem_media_e_sem_despesa_nada_a_cobrir()
    {
        PontoDeEquilibrioNaTela.Montar(new DreGerencial(2026, 12, 0m, 0, 2, 0m, 300m)).MargemMediaPorSessao.Should().BeNull();
        var semDespesa = PontoDeEquilibrioNaTela.Montar(new DreGerencial(2026, 12, 900m, 3, 0, 300m, 0m));
        semDespesa.SessoesParaEmpatar.Should().Be(0);
        PontoDeEquilibrioNaTela.Frase(semDespesa).Should().Contain("nada a cobrir");
    }
}
