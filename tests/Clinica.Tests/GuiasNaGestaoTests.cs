using Clinica.Application.Modelos;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>
/// As contas das telas novas do Gerente v2 (#15): previsão por convênio e faixa, circuito, pendências
/// e apuração. Puras, sobre as mesmas guias da previsão da Mesa.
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
        G(6, "Amil", false, 0m, null, null, 80m, eletro: true),                          // eletro sem 2º código: fora da conta
    ];

    [Fact]
    public void Previsao_por_faixa_fecha_com_a_soma_das_guias_e_nunca_soma_o_sem_preco()
    {
        var guias = Mes();
        var linhas = PrevisaoPorFaixa.Montar(guias, Hoje);

        linhas.Sum(l => l.Guias).Should().Be(5, "a eletro sem o 2º código não entra na conta");
        linhas.Sum(l => l.Previsto).Should().Be(guias.Where(g => g.EntraNaConta).Sum(g => g.Previsto ?? 0m));
        linhas.Sum(l => l.SemPreco).Should().Be(1);
        linhas.Where(l => l.Convenio == "Petrobras").Sum(l => l.Previsto).Should().Be(0m);
        linhas.Should().OnlyContain(l => l.Diferenca == l.Previsto - l.Recebido);
        linhas.Should().Contain(l => l.Faixa == FaixaDeVencimento.Quitada && l.Recebido == 100m);
        linhas.Should().Contain(l => l.Faixa == FaixaDeVencimento.De1a30);
    }

    [Fact]
    public void Circuito_e_pelo_atendimento_e_nunca_tem_etapa_maior_que_a_anterior()
    {
        var c = ConferenciaDoCircuito.Montar(Mes());

        c.Etapas.Should().HaveCount(3);
        c.Fecha.Should().BeTrue();
        c.Atendidos.Atendimentos.Should().Be(5);
        c.ComPreco.Atendimentos.Should().Be(4);
        c.Pagos.Atendimentos.Should().Be(1, "só o que tem dinheiro ligado; ninguém pagou o mês ainda");
        c.SemPreco.Should().Be(1);

        // A Amil registra o pagamento do mês em Demonstrativos: os atendimentos dela passam a "pagos",
        // sem que nenhuma guia tenha sido baixada.
        var amil = new PagamentoDoConvenio(9, "Amil", new DateOnly(2026, 12, 1), Hoje, 80m, null, "gerente");
        var depois = ConferenciaDoCircuito.Montar(Mes(), [amil]);
        depois.Pagos.Atendimentos.Should().Be(2);
        depois.Fecha.Should().BeTrue();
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
    public void Apuracao_separa_fila_todos_e_sem_preco()
    {
        var guias = Mes();
        ApuracaoDosAtendimentos.Filtrar(guias, VisaoDaApuracao.Fila).Should().HaveCount(4, "a receber: sem dinheiro ligado, baixada ou não");
        ApuracaoDosAtendimentos.Filtrar(guias, VisaoDaApuracao.Fila,
            [new PagamentoDoConvenio(9, "Unimed", new DateOnly(2026, 12, 1), Hoje, 300m, null, null)]).Should().HaveCount(2);
        ApuracaoDosAtendimentos.Filtrar(guias, VisaoDaApuracao.Todos).Should().HaveCount(5);
        ApuracaoDosAtendimentos.Filtrar(guias, VisaoDaApuracao.SemPreco).Should().ContainSingle()
            .Which.Guia.ConvenioCodigo.Should().Be("Petrobras");
    }
}
