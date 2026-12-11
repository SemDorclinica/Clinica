using Clinica.Application.Formatacao;
using Clinica.Domain.Regras;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// Homologação da noite de 11/12/2026, achados transversais do Financeiro/Faturamento:
/// B5 (a leitura de valores) e a família das datas digitadas (B2, B3, B7, B9, B10, B11, B12).
/// </summary>
public class LeituraEDatasTransversaisTests
{
    [Theory]
    [InlineData("1250.00", 1250.00)]   // B5 a) virava 125.000,00
    [InlineData("10.5", 10.50)]        // B5 b) virava 105,00
    [InlineData("1.250,00", 1250.00)]
    [InlineData("1250,00", 1250.00)]
    [InlineData("1.250", 1250)]
    [InlineData("1.250.000,50", 1250000.50)]
    [InlineData("1,250.00", 1250.00)]
    [InlineData("R$ 139,90", 139.90)]
    [InlineData("1 250,00", 1250.00)]  // D42: espaço como milhar
    [InlineData("139", 139)]
    [InlineData("0,5", 0.5)]
    [InlineData("80.00", 80.00)]       // a regra de repasse que virou 8.000
    public void B5_le_o_valor_como_a_clinica_digita(string texto, double esperado)
    {
        LeituraDeValores.TentarLerDecimal(texto, out var v).Should().BeTrue();
        v.Should().Be((decimal)esperado);
    }

    [Theory]
    [InlineData("1,2,3")]   // B5 c) virava 123
    [InlineData("1.2.3")]
    [InlineData("1.2345")]
    [InlineData("12.50.00")]
    [InlineData("1.25,00")]
    [InlineData("abc")]
    [InlineData("12 5")]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-10")]
    public void B5_recusa_o_que_nao_e_valor_bem_formado(string texto)
        => LeituraDeValores.TentarLerDecimal(texto, out _).Should().BeFalse();

    [Fact]
    public void B5_quantidade_1_ponto_5_e_um_e_meio_nao_quinze()
    {
        LeituraDeValores.TentarLerQuantidade("1.5", out var q).Should().BeTrue();
        q.Should().Be(1.5m);
    }

    [Fact]
    public void A13_o_fechamento_do_caixa_aceita_gaveta_vazia()
    {
        LeituraDeValores.TentarLerValorOuZero("0", out var v).Should().BeTrue();
        v.Should().Be(0m);
        LeituraDeValores.TentarLerValorOuZero("0,00", out _).Should().BeTrue();
        LeituraDeValores.TentarLerValorOuZero("-1", out _).Should().BeFalse();
    }

    [Fact]
    public void B5_o_valor_em_reais_aparece_antes_de_gravar()
        => LeituraDeValores.EmReais("1250.00").Should().Be("R$ 1.250,00");

    private static readonly DateOnly Hoje = new(2026, 12, 11);

    [Fact]
    public void Datas_campo_vazio_e_01_01_0001_sao_recusados()
    {
        DatasDigitadas.Conferir((DateOnly?)null, "a data do pagamento", Hoje).Should().Be("Informe a data do pagamento.");
        DatasDigitadas.Conferir(default(DateOnly), "a data do pagamento", Hoje).Should().Be("Informe a data do pagamento.");
        DatasDigitadas.Conferir(default(DateTime), "a data da glosa", Hoje).Should().Be("Informe a data da glosa.");
    }

    [Fact]
    public void Datas_ano_absurdo_passado_e_futuro_sao_recusados()
    {
        DatasDigitadas.Conferir(new DateOnly(1999, 1, 1), "a data da baixa", Hoje).Should().Contain("ano errado");
        DatasDigitadas.Conferir(new DateOnly(2030, 5, 5), "a data da glosa", Hoje).Should().Contain("não pode ser no futuro");
        DatasDigitadas.Conferir(new DateOnly(2099, 12, 31), "o vencimento", Hoje, aceitaFuturo: true).Should().Contain("mais de 5 anos");
        DatasDigitadas.Conferir(new DateOnly(2027, 6, 9), "o vencimento", Hoje, aceitaFuturo: true).Should().BeNull();
    }

    [Fact]
    public void Datas_antes_do_limite_de_negocio_dizem_qual_e_o_limite()
    {
        DatasDigitadas.Conferir(new DateOnly(2001, 1, 1), "a data da baixa", Hoje, naoAntesDe: new DateOnly(2026, 12, 8), nomeDoLimite: "o atendimento")
            .Should().Be("A data da baixa (01/01/2001) é antes do atendimento (08/12/2026).");
        DatasDigitadas.Conferir(Hoje, "a data da baixa", Hoje, naoAntesDe: new DateOnly(2026, 12, 8), nomeDoLimite: "o atendimento").Should().BeNull();
    }

    [Fact]
    public void Datas_Exigir_lanca_a_frase_para_a_tela()
    {
        var acao = () => DatasDigitadas.Exigir((DateOnly?)null, "a data da compra", Hoje);
        acao.Should().Throw<DataDigitadaInvalidaException>().WithMessage("Informe a data da compra.");
    }

    [Fact]
    public void Periodo_invertido_ou_absurdo_e_recusado_antes_de_consultar()
    {
        DatasDigitadas.ConferirPeriodo(new DateOnly(2026, 1, 1), new DateOnly(9999, 12, 31), Hoje).Should().Contain("mais de 5 anos");
        DatasDigitadas.ConferirPeriodo(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1), Hoje).Should().Contain("antes da inicial");
        DatasDigitadas.ConferirPeriodo(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), Hoje).Should().BeNull();
    }
}
