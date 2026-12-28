using Clinica.Application.Modelos;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O recorte do Caixa (Gerente v2, a aba "Caixa do dia"): o mês do seletor ou só hoje. O dia é um
/// período de um dia sobre o MESMO filtro do repositório; o que muda são as palavras da tela.
/// </summary>
public class CaixaDoDiaTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 18);

    [Fact]
    public void O_mes_vai_do_dia_1_ao_ultimo_dia_qualquer_que_seja_o_dia_passado()
    {
        var p = CaixaNaTela.Periodo(new DateOnly(2026, 2, 17), soHoje: false, Hoje);
        Assert.Equal(new DateOnly(2026, 2, 1), p.Inicio);
        Assert.Equal(new DateOnly(2026, 2, 28), p.Fim);
        Assert.False(p.SoHoje);
        Assert.Equal("Caixa do mês", p.Titulo);
        Assert.Equal("caixa-2026-02.csv", p.NomeDoCsv);
        Assert.Equal(CaixaNaTela.Subtitulo, p.Subtitulo);
    }

    [Fact]
    public void Hoje_ignora_o_mes_do_seletor_e_e_um_periodo_de_um_dia()
    {
        var p = CaixaNaTela.Periodo(new DateOnly(2026, 3, 1), soHoje: true, Hoje);
        Assert.Equal(Hoje, p.Inicio);
        Assert.Equal(Hoje, p.Fim);
        Assert.Equal("Caixa de hoje", p.Titulo);
        Assert.Equal("de hoje", p.DoPeriodo);
        Assert.Equal("hoje", p.NoPeriodo);
        Assert.Equal("caixa-2026-12-18.csv", p.NomeDoCsv);
        Assert.DoesNotContain("mês", p.Subtitulo);
    }
}
