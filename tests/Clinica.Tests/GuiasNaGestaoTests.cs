using Clinica.Application.Modelos;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>
/// As contas das telas novas do Gerente v2 (#15): previsão por convênio e faixa e circuito (pelos
/// ATENDIMENTOS × tabela, os mesmos da Mesa), pendências (a guia como documento a pedir) e apuração.
/// </summary>
public class GuiasNaGestaoTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 17);

    private static GuiaDetalhada G(int id, string conv, bool baixada, decimal recebido, decimal? aLancar, DateOnly? venc,
        decimal? tabela, DateOnly? prazo = null, string paciente = "Paciente Fictício", bool eletro = false)
        => new(new GuiaNaPrevisao(id, conv, baixada, recebido, aLancar, venc, tabela, Eletro: eletro),
            new DateOnly(2026, 12, 10), paciente, "recepcao", "Sessão", prazo ?? Hoje);

    private static List<GuiaDetalhada> Mes() =>
    [
        G(1, "Unimed", true, 100m, null, null, 106.33m),                                   // quitada
        G(2, "Unimed", true, 0m, 106.33m, new DateOnly(2027, 1, 10), 106.33m),           // a vencer
        G(3, "Unimed", true, 0m, 106.33m, new DateOnly(2026, 11, 20), 106.33m),          // venceu há 27 dias
        G(4, "Amil", false, 0m, null, null, 80m, Hoje.AddDays(-3)),                      // a apurar, atrasada
        G(5, "Petrobras", false, 0m, null, null, null, Hoje.AddDays(2)),                 // sem preço, no prazo
        G(6, "Amil", false, 0m, null, null, 80m, Hoje.AddDays(20), eletro: true),        // eletro sem baixa: conta pelo atendimento
    ];

    private static AtendimentoNaPrevisao A(int id, string conv, decimal valor, DateOnly? recebe, bool semPreco = false)
        => new(id, new DateOnly(2026, 12, 10), $"Paciente {id}", "Dra. Fictícia", "recepcao", conv, valor, semPreco, recebe);

    /// <summary>Os atendimentos de convênio do mês × tabela; nenhum campo de guia.</summary>
    private static List<AtendimentoNaPrevisao> Atendimentos() =>
    [
        A(1, "Unimed", 106.33m, new DateOnly(2027, 1, 10)),       // a vencer
        A(2, "Unimed", 106.33m, new DateOnly(2026, 11, 20)),      // venceu há 27 dias
        A(3, "Amil", 80m, null),                                  // convênio sem prazo
        A(4, "Petrobras", 0m, Hoje.AddDays(2), semPreco: true),   // sem preço nenhum
        A(5, "Amil", 30m, null, semPreco: true),                  // parte com preço: entra com ela, como na Produção
    ];

    [Fact]
    public void Previsao_por_faixa_e_a_producao_pela_tabela_e_a_faixa_vem_do_prazo()
    {
        var atendimentos = Atendimentos();
        var linhas = PrevisaoPorFaixa.Montar(atendimentos, Hoje);

        linhas.Sum(l => l.Atendimentos).Should().Be(5);
        linhas.Sum(l => l.Previsto).Should().Be(322.66m).And.Be(atendimentos.Sum(a => a.Valor));
        linhas.Sum(l => l.SemPreco).Should().Be(2);
        linhas.Sum(l => l.Recebido).Should().Be(0m, "o recebido vem do pagamento do convênio pelo mês, não da guia");
        linhas.Should().Contain(l => l.Faixa == FaixaDeVencimento.SemPrazo && l.Convenio == "Amil" && l.Previsto == 110m);
        linhas.Should().Contain(l => l.Faixa == FaixaDeVencimento.De1a30 && l.Previsto == 106.33m);
        linhas.Should().Contain(l => l.Faixa == FaixaDeVencimento.AVencer);

        // O pagamento do mês quita o mais atrasado primeiro; o previsto não muda.
        var pagos = DemonstrativosDoMes.AplicarNaPrevisao(linhas,
            [new PagamentoDoConvenio(9, "Unimed", new DateOnly(2026, 12, 1), Hoje, 150m, null, "gerente")]);
        pagos.Sum(l => l.Previsto).Should().Be(322.66m);
        pagos.Single(l => l.Faixa == FaixaDeVencimento.De1a30).Recebido.Should().Be(106.33m);
    }

    [Fact]
    public void D113_mes_sem_atendimento_de_convenio_nao_diz_todos_com_preco_nem_manda_trocar_de_faixa()
    {
        var vazio = ConferenciaDoCircuito.Montar([]);
        vazio.NotaDoComPreco.Should().NotContain("todos com preço");
        vazio.TomDoComPreco.Should().NotBe("sucesso");
        vazio.FraseDasEtapas.Should().BeNull("nada se afirma sobre zero atendimentos");

        var dezembro = ConferenciaDoCircuito.Montar(Atendimentos());
        dezembro.FraseDasEtapas.Should().Be("2 atendimentos sem preço: contados aqui, fora dos valores.");
        dezembro.NotaDoComPreco.Should().Be("2 sem preço, fora dos valores");

        PrevisaoPorFaixa.Vazio(null).Titulo.Should().Be("Nenhum atendimento de convênio neste mês");
        PrevisaoPorFaixa.Vazio(null).Descricao.Should().NotContain("faixa");
        PrevisaoPorFaixa.Vazio(FaixaDeVencimento.SemPrazo).Descricao.Should().Contain("outra faixa");
    }

    [Fact]
    public void Circuito_e_pelo_atendimento_e_nunca_tem_etapa_maior_que_a_anterior()
    {
        var c = ConferenciaDoCircuito.Montar(Atendimentos());

        c.Etapas.Should().HaveCount(3);
        c.Fecha.Should().BeTrue();
        c.Atendidos.Atendimentos.Should().Be(5);
        c.ComPreco.Atendimentos.Should().Be(3);
        c.Pagos.Atendimentos.Should().Be(0, "ninguém registrou pagamento do mês");
        c.SemPreco.Should().Be(2);

        // A Amil registra o pagamento do mês em Demonstrativos: o atendimento com preço dela passa a "pago".
        var amil = new PagamentoDoConvenio(9, "Amil", new DateOnly(2026, 12, 1), Hoje, 80m, null, "gerente");
        var depois = ConferenciaDoCircuito.Montar(Atendimentos(), [amil]);
        depois.Pagos.Atendimentos.Should().Be(1);
        depois.Fecha.Should().BeTrue();
    }

    [Fact]
    public void Circuito_diz_quanto_vale_cada_etapa_pelo_atendimento_e_nunca_soma_o_sem_preco()
    {
        var atendimentos = Atendimentos();
        var c = ConferenciaDoCircuito.Montar(atendimentos);

        c.Atendidos.Valor.Should().Be(322.66m, "a produção pela tabela: o que tem parte sem preço entra com o que tem preço");
        c.ComPreco.Valor.Should().Be(292.66m);
        c.ComPreco.ValorParaTras.Should().BeNull("sem preço não há valor honesto para somar");
        c.Pagos.Valor.Should().Be(0m);
        c.Pagos.ValorParaTras.Should().Be(292.66m);

        var amil = new PagamentoDoConvenio(9, "Amil", new DateOnly(2026, 12, 1), Hoje, 80m, null, "gerente");
        var depois = ConferenciaDoCircuito.Montar(atendimentos, [amil]);
        depois.Pagos.Valor.Should().Be(80m);
        depois.Pagos.ValorParaTras.Should().Be(212.66m);
        (depois.Pagos.Valor + depois.Pagos.ValorParaTras).Should().Be(depois.ComPreco.Valor);
    }

    [Fact]
    public void Circuito_com_pagamento_parcial_diz_quanto_falta_receber_como_a_previsao()
    {
        // Homologação da 108: R$ 10,00 registrados contra R$ 10.832,36 deixavam "Falta receber R$ 0,00".
        var atendimentos = Atendimentos();
        var c = ConferenciaDoCircuito.Montar(atendimentos);
        var amilPrevisto = atendimentos.Where(a => !a.SemPreco && a.ConvenioCodigo == "Amil").Sum(a => a.Valor);
        var parcial = new PagamentoDoConvenio(9, "Amil", new DateOnly(2026, 12, 1), Hoje, 10m, null, "gerente");

        var depois = ConferenciaDoCircuito.Montar(atendimentos, [parcial]);

        depois.Pagos.ValorParaTras.Should().Be(c.ComPreco.Valor - 10m);
        depois.Pagos.Parou.Should().BeTrue();
        depois.NotaDoFaltaReceber.Should().NotBe("nada em aberto");

        var alem = new PagamentoDoConvenio(10, "Amil", new DateOnly(2026, 12, 1), Hoje, amilPrevisto + 50m, null, "gerente");
        ConferenciaDoCircuito.Montar(atendimentos, [alem]).Pagos.ValorParaTras
            .Should().Be(c.ComPreco.Valor - amilPrevisto, "o que um convênio paga além não cobre o de outro");
    }

    [Fact]
    public void Pendencias_respeitam_a_janela_e_marcam_o_atraso()
    {
        var hoje = PendenciasDoMes.Montar(Mes(), JanelaDaPendencia.Hoje, Hoje);
        hoje.Should().ContainSingle().Which.Prazo.Should().Be(SituacaoDoPrazo.Vencida);
        hoje[0].DiasDeAtraso.Should().Be(3);

        var semana = PendenciasDoMes.Montar(Mes(), JanelaDaPendencia.Semana, Hoje);
        semana.Should().HaveCount(2);
        semana.Last().Prazo.Should().Be(SituacaoDoPrazo.NoPrazo);

        PendenciasDoMes.Montar(Mes(), JanelaDaPendencia.Mes, Hoje).Should().HaveCount(2);
    }

    [Fact]
    public void Apuracao_e_uma_linha_por_atendimento_e_separa_fila_todos_e_sem_preco()
    {
        var atendimentos = Atendimentos();
        ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila).Should().HaveCount(5, "nenhum convênio registrou o pagamento do mês");
        ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila,
            [new PagamentoDoConvenio(9, "Unimed", new DateOnly(2026, 12, 1), Hoje, 300m, null, null)]).Should().HaveCount(3);
        var todos = ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Todos);
        todos.Should().HaveCount(5);
        todos.Sum(a => a.Valor).Should().Be(PrevisaoPorFaixa.Montar(atendimentos, Hoje).Sum(l => l.Previsto), "a soma é a da Previsão e da Produção");
        var semPreco = ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.SemPreco);
        semPreco.Select(a => a.ConvenioCodigo).Should().BeEquivalentTo(["Petrobras", "Amil"]);
        ApuracaoDosAtendimentos.Valor(semPreco.Single(a => a.ConvenioCodigo == "Petrobras")).Should().BeNull("sem preço nenhum não é R$ 0,00");
        ApuracaoDosAtendimentos.Valor(semPreco.Single(a => a.ConvenioCodigo == "Amil")).Should().Be(30m, "a parte com preço aparece");
    }

    /// <summary>
    /// Homologação do PR 108, D95: os R$ 10,00 de teste do F1.4 esvaziavam A receber, com a Unimed ainda
    /// devendo quase tudo. O convênio só sai da fila quando o recebido do mês cobre o previsto pela tabela.
    /// </summary>
    [Fact]
    public void D95_pagamento_parcial_deixa_o_convenio_em_A_receber_e_o_que_falta_bate_com_o_Demonstrativos_e_a_Previsao()
    {
        var atendimentos = Atendimentos();
        static PagamentoDoConvenio Unimed(decimal valor) => new(9, "Unimed", new DateOnly(2026, 12, 1), Hoje, valor, null, null);

        PagamentoDoConvenio[] parcial = [Unimed(10m)];
        var fila = ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, parcial);
        fila.Should().HaveCount(5, "R$ 10,00 de R$ 212,66 não tiram a Unimed da fila");
        fila.Should().Contain(a => a.ConvenioCodigo == "Petrobras", "quem não pagou nada fica, mesmo sem preço nenhum");
        var recebido = ApuracaoDosAtendimentos.RecebidoNaFila(fila, parcial);
        recebido.Should().Be(10m);
        var falta = fila.Sum(a => a.Valor) - recebido;
        falta.Should().Be(312.66m);

        // O mesmo que falta no Demonstrativos (abaixo do previsto mais o de quem não pagou) e na Previsão.
        var demonstrativo = DemonstrativosDoMes.Resumir(DemonstrativosDoMes.Montar(
            atendimentos.Select(a => new AtendimentoNoDemonstrativo(a.AtendimentoId, a.ConvenioCodigo, a.Paciente, a.Data, [],
                a.Valor, a.SemPreco, 0m)),
            parcial));
        (demonstrativo.AbaixoDoPrevisto + demonstrativo.FaltaReceber).Should().Be(falta);
        DemonstrativosDoMes.AplicarNaPrevisao(PrevisaoPorFaixa.Montar(atendimentos, Hoje), parcial)
            .Sum(l => l.Diferenca).Should().Be(falta);

        // Inteiro, inclusive na tolerância de centavos do Demonstrativos: a Unimed sai, e só ela.
        foreach (var inteiro in new[] { 212.66m, 212.62m, 300m })
        {
            var quitada = ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, [Unimed(inteiro)]);
            quitada.Select(a => a.ConvenioCodigo).Should().BeEquivalentTo(["Amil", "Petrobras", "Amil"], $"R$ {inteiro} cobre a Unimed");
            ApuracaoDosAtendimentos.RecebidoNaFila(quitada, [Unimed(inteiro)]).Should().Be(0m, "o que saiu da fila não desconta de quem ficou");
        }
        ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, [Unimed(212.60m)])
            .Should().HaveCount(5, "seis centavos abaixo já é abaixo do previsto no Demonstrativos");
    }

    /// <summary>
    /// D95, a ponta do sem preço (como o D112): o convênio com atendimento sem preço no mês não sai de
    /// "A receber" pelo pagamento, e o rodapé faz a conta convênio a convênio.
    /// </summary>
    [Fact]
    public void D95_convenio_com_atendimento_sem_preco_fica_em_A_receber_e_o_rodape_nao_abate_um_convenio_com_outro()
    {
        var atendimentos = Atendimentos();
        static PagamentoDoConvenio Pago(string convenio, decimal valor) => new(9, convenio, new DateOnly(2026, 12, 1), Hoje, valor, null, null);

        // Só sem preço (a Petrobras soma R$ 0,00 pela tabela): qualquer pagamento a tirava da fila.
        ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, [Pago("Petrobras", 10m)])
            .Should().Contain(a => a.ConvenioCodigo == "Petrobras", "sem preço não há previsto para o pagamento cobrir");
        // Com preço e sem preço (a Amil tem R$ 110,00 na parte com preço), paga por inteiro no que tem preço.
        ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, [Pago("Amil", 110m)])
            .Count(a => a.ConvenioCodigo == "Amil").Should().Be(2, "a parte sem preço ainda não tem valor");
        ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, [Pago("Unimed", 212.66m)])
            .Should().NotContain(a => a.ConvenioCodigo == "Unimed", "o convênio todo com preço continua saindo quando recebe o previsto");

        // A Amil pagou R$ 90,00 além do previsto, a Petrobras R$ 50,00 sem preço para comparar, e a Unimed nada.
        PagamentoDoConvenio[] pagos = [Pago("Amil", 200m), Pago("Petrobras", 50m)];
        var fila = ApuracaoDosAtendimentos.Filtrar(atendimentos, VisaoDaApuracao.Fila, pagos);
        fila.Should().HaveCount(5);
        var rodape = ApuracaoDosAtendimentos.Rodape(fila, pagos);
        rodape.Should().Be(new RodapeDaFila(Total: 322.66m, Recebido: 250m, PagoAlemDoPrevisto: 140m, FaltaReceber: 212.66m),
            "o que sobrou da Amil e da Petrobras não abate os R$ 212,66 da Unimed");
        (rodape.Total - rodape.Recebido + rodape.PagoAlemDoPrevisto).Should().Be(rodape.FaltaReceber);

        // Só quem pagou além na fila: o que falta é zero, nunca negativo.
        ApuracaoDosAtendimentos.Rodape(fila.Where(a => a.ConvenioCodigo == "Petrobras").ToList(), pagos)
            .FaltaReceber.Should().Be(0m);
    }
}
