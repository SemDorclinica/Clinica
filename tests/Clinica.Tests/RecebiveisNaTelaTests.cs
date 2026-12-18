using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O QUE A TELA DE RECEBÍVEIS AFIRMA (out/2026, migração para Blazor). A Conciliação por guia,
/// que dividia este arquivo, saiu em dez/2026.
///
/// As frases e o filtro moravam nos ViewModels WPF, que o `dotnet test` não alcança. Elas
/// decidem o que a pessoa faz a seguir: o "DEVIA TER CAÍDO" é a única linha de Recebíveis
/// que pede ação.
/// </summary>
public class RecebiveisNaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 15);

    private static DepositoEsperado Esperado(DateOnly previsao, int quantidade = 1, decimal liquido = 100m)
        => new("Stone", previsao, liquido + 3m, 3m, liquido, quantidade, [1]);

    // ===================== Recebíveis =====================

    [Theory]
    [InlineData(-5, "2 crédito(s) · DEVIA TER CAÍDO faz 5 dia(s)")]
    [InlineData(0, "2 crédito(s) · cai hoje")]
    [InlineData(1, "2 crédito(s) · cai amanhã")]
    [InlineData(18, "2 crédito(s) · cai em 18 dia(s)")]
    public void O_prazo_do_deposito_e_dito_em_palavras(int dias, string esperado)
        => RecebiveisNaTela.DetalheDoEsperado(Esperado(Hoje.AddDays(dias), quantidade: 2), Hoje).Should().Be(esperado);

    [Fact]
    public void O_atraso_do_ja_creditado_continua_visivel_depois_de_o_dinheiro_entrar()
    {
        var atrasou = new DepositoConfirmado("Cielo", Hoje.AddDays(-3), Hoje.AddDays(-6), 100, 3, 97, 1, [1]);
        var adiantou = atrasou with { Creditado = Hoje.AddDays(-7) };
        var semPrevisao = atrasou with { Previsto = null };

        RecebiveisNaTela.DetalheDoConfirmado(atrasou).Should().Be("1 crédito(s) · caiu 3 dia(s) depois do previsto");
        RecebiveisNaTela.Atrasou(atrasou).Should().BeTrue();
        RecebiveisNaTela.DetalheDoConfirmado(adiantou).Should().Be("1 crédito(s) · caiu 1 dia(s) adiantado");
        RecebiveisNaTela.Atrasou(adiantou).Should().BeFalse();
        RecebiveisNaTela.DetalheDoConfirmado(semPrevisao).Should().EndWith("sem previsão registrada");
    }

    [Fact]
    public void O_resumo_dos_previstos_separa_o_que_atrasou()
    {
        var esperados = new[] { Esperado(Hoje.AddDays(-2), 3), Esperado(Hoje.AddDays(4)) };
        var r = RecebiveisService.Resumir(esperados, Hoje);

        RecebiveisNaTela.ResumoDosPrevistos(esperados.Length, r)
            .Should().Be("2 depósito(s) previsto(s) · 3 crédito(s) que a adquirente JÁ DEVIA TER DEPOSITADO.");
        RecebiveisNaTela.ResumoDosPrevistos(0, RecebiveisService.Resumir([], Hoje))
            .Should().Be("Nenhum recebimento de cartão pendente no período.");
    }

    /// <summary>"—" e não "R$ 0,00": não haver próximo depósito e ele ser zero são coisas diferentes.</summary>
    [Fact]
    public void Sem_proximo_deposito_o_cartao_diz_traco()
    {
        RecebiveisNaTela.Proximo(RecebiveisService.Resumir([], Hoje)).Should().Be("—");
        RecebiveisNaTela.Proximo(RecebiveisService.Resumir([Esperado(Hoje.AddDays(3))], Hoje)).Should().Be("18/10/2026");
    }

    [Fact]
    public void O_resumo_dos_confirmados_diz_a_janela_e_quantos_atrasaram()
    {
        var c = new DepositoConfirmado("Rede", Hoje.AddDays(-3), Hoje.AddDays(-6), 100, 3, 97, 1, [1]);
        RecebiveisNaTela.ResumoDosConfirmados([], 30).Should().Be("Nenhum depósito confirmado nos últimos 30 dias.");
        RecebiveisNaTela.ResumoDosConfirmados([c, c with { Previsto = c.Creditado }], 30)
            .Should().Be("2 depósito(s) confirmado(s) nos últimos 30 dias · 1 caiu(íram) depois do previsto.");
    }

    /// <summary>A data do crédito é INFORMADA — campo vazio não vira "hoje" em silêncio.</summary>
    [Fact]
    public void Sem_a_data_do_credito_a_confirmacao_nao_segue()
    {
        RecebiveisNaTela.ConferirDataDoCredito(null).Should().NotBeNull();
        RecebiveisNaTela.ConferirDataDoCredito(Hoje).Should().BeNull();
        RecebiveisNaTela.PerguntaDeConfirmar(Esperado(Hoje.AddDays(-5)), Hoje.AddDays(-1), Hoje)
            .Should().Contain("R$ 100,00").And.Contain("14/10/2026").And.Contain("DEVIA TER CAÍDO");
    }
}
