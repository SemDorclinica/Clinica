using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A evolução mês a mês da Produção pela tabela: a composição das três fontes e a regra do
/// repasse de convênio (particular fica de fora). A leitura contra o banco é coberta pela
/// tela (TelasBlazorAbrem) e pelas leituras de Produção e Rentabilidade já testadas.
/// </summary>
public class EvolucaoDoAtendimentoTests
{
    private static ProducaoDoMes Mes(int ano, int mes, int atendimentos, int semPreco, decimal valor)
        => new(ano, mes, $"{mes:00}/{ano}", atendimentos, semPreco, valor);

    [Fact]
    public void Compor_junta_producao_repasse_e_recebido_pelo_mes()
    {
        var producao = new[] { Mes(2026, 10, 12, 2, 900m), Mes(2026, 11, 8, 0, 640m) };
        var repasse = new Dictionary<(int, int), decimal> { [(2026, 11)] = 320m };
        var recebido = new Dictionary<(int, int), decimal> { [(2026, 10)] = 700m, [(2026, 11)] = 410m };

        var meses = EvolucaoDoAtendimentoService.Compor(producao, repasse, recebido);

        meses.Should().HaveCount(2);
        meses[0].Mes.Should().Be(10);
        meses[0].Valor.Should().Be(900m);
        meses[0].Repasse.Should().Be(0m, "mês sem regra paga zero, não some");
        meses[0].Recebido.Should().Be(700m);
        meses[1].Repasse.Should().Be(320m);
        meses[1].Recebido.Should().Be(410m);
        meses[1].ComPreco.Should().Be(8);
        meses[1].ValorMedio.Should().Be(640m / 8m);
    }

    [Fact]
    public void Repasse_do_mes_soma_so_convenio_e_deixa_o_particular_de_fora()
    {
        var itens = new[]
        {
            Item(1, 80m, "AMIL", null),
            Item(2, 65m, "AMIL", null),
            Item(3, 200m, FechamentoRepasseService.CodigoParticular, null),
            Item(4, 40m, "SULAMERICA", "Regra geral")
        };

        EvolucaoDoAtendimentoService.Repasse(itens).Should().Be(80m + 65m + 40m);
    }

    [Fact]
    public void Repasse_sem_itens_vale_zero()
    {
        EvolucaoDoAtendimentoService.Repasse([]).Should().Be(0m);
    }

    private static ItemDoRepasseDoMes Item(int atendimento, decimal valor, string convenioCodigo, string? regra)
        => new(atendimento, new DateOnly(2026, 11, 3), "Paciente fictício", "Convênio fictício", "Consulta",
            valor, valor, regra, convenioCodigo, TipoCodigo.Consulta);
}
