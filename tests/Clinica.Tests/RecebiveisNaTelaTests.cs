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

    // Homologação 21/12/2026: "1 crédito(s)" e "3 dia(s)" viraram singular e plural de verdade.
    [Theory]
    [InlineData(-5, 2, "2 créditos · DEVIA TER CAÍDO faz 5 dias")]
    [InlineData(-1, 1, "1 crédito · DEVIA TER CAÍDO ontem")]
    [InlineData(0, 2, "2 créditos · cai hoje")]
    [InlineData(1, 1, "1 crédito · cai amanhã")]
    [InlineData(18, 2, "2 créditos · cai em 18 dias")]
    public void O_prazo_do_deposito_e_dito_em_palavras(int dias, int creditos, string esperado)
        => RecebiveisNaTela.DetalheDoEsperado(Esperado(Hoje.AddDays(dias), quantidade: creditos), Hoje).Should().Be(esperado);

    [Theory]
    [InlineData(0, "0 créditos")]
    [InlineData(1, "1 crédito")]
    [InlineData(2, "2 créditos")]
    [InlineData(1500, "1500 créditos")]
    public void O_plural_e_de_verdade(int n, string esperado)
    {
        RecebiveisNaTela.Creditos(n).Should().Be(esperado);
        RecebiveisNaTela.Dias(n).Should().Be(esperado.Replace("créditos", "dias").Replace("crédito", "dia"));
        RecebiveisNaTela.Contar(n, "venda", "vendas").Should().Be(esperado.Replace("créditos", "vendas").Replace("crédito", "venda"));
    }

    [Fact]
    public void O_atraso_do_ja_creditado_continua_visivel_depois_de_o_dinheiro_entrar()
    {
        var atrasou = new DepositoConfirmado("Cielo", Hoje.AddDays(-3), Hoje.AddDays(-6), 100, 3, 97, 1, [1]);
        var adiantou = atrasou with { Creditado = Hoje.AddDays(-7) };
        var semPrevisao = atrasou with { Previsto = null };

        RecebiveisNaTela.DetalheDoConfirmado(atrasou).Should().Be("1 crédito · caiu 3 dias depois do previsto");
        RecebiveisNaTela.Atrasou(atrasou).Should().BeTrue();
        RecebiveisNaTela.DetalheDoConfirmado(adiantou).Should().Be("1 crédito · caiu 1 dia adiantado");
        RecebiveisNaTela.DetalheDoConfirmado(atrasou with { Quantidade = 4, Creditado = Hoje.AddDays(-5) })
            .Should().Be("4 créditos · caiu 1 dia depois do previsto");
        RecebiveisNaTela.DetalheDoConfirmado(atrasou with { Creditado = Hoje.AddDays(-6) }).Should().Be("1 crédito · caiu no dia previsto");
        RecebiveisNaTela.Atrasou(adiantou).Should().BeFalse();
        RecebiveisNaTela.DetalheDoConfirmado(semPrevisao).Should().EndWith("sem previsão registrada");
    }

    [Fact]
    public void O_resumo_dos_previstos_separa_o_que_atrasou()
    {
        var esperados = new[] { Esperado(Hoje.AddDays(-2), 3), Esperado(Hoje.AddDays(4)) };
        var r = RecebiveisService.Resumir(esperados, Hoje);

        RecebiveisNaTela.ResumoDosPrevistos(esperados.Length, r)
            .Should().Be("2 depósitos previstos · 3 créditos que a adquirente JÁ DEVIA TER DEPOSITADO.");
        RecebiveisNaTela.ResumoDosPrevistos(1, RecebiveisService.Resumir([Esperado(Hoje.AddDays(4))], Hoje))
            .Should().Be("1 depósito previsto, nenhum atrasado.");
        RecebiveisNaTela.NotaDoAtrasado(r).Should().Be("3 créditos que já deviam ter caído");
        RecebiveisNaTela.NotaDoAtrasado(RecebiveisService.Resumir([Esperado(Hoje.AddDays(-1))], Hoje)).Should().Be("1 crédito que já devia ter caído");
        RecebiveisNaTela.NotaDoAtrasado(RecebiveisService.Resumir([], Hoje)).Should().Be("Nenhum depósito passou da data");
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
            .Should().Be("2 depósitos confirmados nos últimos 30 dias · 1 caiu depois do previsto.");
        RecebiveisNaTela.ResumoDosConfirmados([c, c], 30)
            .Should().Be("2 depósitos confirmados nos últimos 30 dias · 2 caíram depois do previsto.");
        RecebiveisNaTela.ResumoDosConfirmados([c with { Previsto = c.Creditado }], 30)
            .Should().Be("1 depósito confirmado nos últimos 30 dias.");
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

    [Fact]
    public void Os_avisos_do_Caiu_e_do_Desfazer_tem_singular_e_plural()
    {
        RecebiveisNaTela.AvisoDeConfirmados(1).Should().Be("1 recebimento confirmado.");
        RecebiveisNaTela.AvisoDeConfirmados(3).Should().Be("3 recebimentos confirmados.");
        RecebiveisNaTela.AvisoDeDevolvidos(1).Should().Be("1 recebimento devolvido à espera.");
        RecebiveisNaTela.AvisoDeDevolvidos(2).Should().Be("2 recebimentos devolvidos à espera.");
    }

    // ===================== Os créditos dentro do depósito (homologação 21/12/2026) =====================

    private static CreditoDoDeposito Credito(string descricao, string? paciente = null, int? parcela = null, int? deParcelas = 1)
        => new(Hoje, descricao, paciente, parcela, deParcelas, 100m, 3m, 97m);

    [Fact]
    public void O_credito_diz_de_quem_e_sem_repetir_o_paciente_que_a_descricao_ja_traz()
    {
        RecebiveisNaTela.QuemDoCredito(Credito("Acupuntura — Ana Fictícia", "Ana Fictícia")).Should().Be("Acupuntura — Ana Fictícia");
        RecebiveisNaTela.QuemDoCredito(Credito("Venda no cartão", "Ana Fictícia")).Should().Be("Venda no cartão · Ana Fictícia");
        RecebiveisNaTela.QuemDoCredito(Credito("Venda no cartão")).Should().Be("Venda no cartão");
        RecebiveisNaTela.QuemDoCredito(Credito("  ", "Ana Fictícia")).Should().Be("Ana Fictícia");
        RecebiveisNaTela.QuemDoCredito(Credito("")).Should().Be("Venda sem descrição");
    }

    [Fact]
    public void A_parcela_do_credito_e_dita_em_palavras()
    {
        RecebiveisNaTela.ParcelaDoCredito(Credito("Pacote", parcela: 2, deParcelas: 3)).Should().Be("parcela 2 de 3");
        RecebiveisNaTela.ParcelaDoCredito(Credito("Pacote", parcela: 2, deParcelas: null)).Should().Be("parcela 2");
        RecebiveisNaTela.ParcelaDoCredito(Credito("Sessão", deParcelas: 3)).Should().Be("em 3x");
        RecebiveisNaTela.ParcelaDoCredito(Credito("Sessão")).Should().Be("à vista");
        RecebiveisNaTela.ParcelaDoCredito(Credito("Sessão", deParcelas: null)).Should().Be("à vista");
    }

    [Fact]
    public void O_botao_que_abre_o_deposito_conta_os_creditos()
    {
        RecebiveisNaTela.VerCreditos(1, aberto: false).Should().Be("Ver o crédito");
        RecebiveisNaTela.VerCreditos(3, aberto: false).Should().Be("Ver os 3 créditos");
        RecebiveisNaTela.VerCreditos(3, aberto: true).Should().Be("Esconder os 3 créditos");
    }
}
