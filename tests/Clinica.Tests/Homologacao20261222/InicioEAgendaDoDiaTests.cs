using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>Início da Recepção e Agenda do dia (22/12/2026): a ocupação num arredondamento só, o respiro do título e as pílulas com zero.</summary>
public class InicioEAgendaDoDiaTests
{
    [Theory]
    [InlineData(0.0, "0%")]
    [InlineData(0.4, "0%")]
    [InlineData(0.5, "1%")]
    [InlineData(0.8, "1%")]
    [InlineData(2.5, "3%")]
    [InlineData(62.4, "62%")]
    public void A_ocupacao_do_cartao_e_a_da_barra_sao_o_mesmo_numero(double percentual, string texto)
    {
        var p = (decimal)percentual;
        InicioRecepcaoTela.DetalheAgendados(p, 0).Should().Be($"{texto} da agenda ocupada · 0 encaixes");
        InicioRecepcaoTela.PercentualOcupado(InicioRecepcaoTela.FracaoOcupada(p)!.Value).Should().Be(texto);
    }

    [Fact]
    public void A_barra_do_Inicio_nao_faz_conta_propria()
    {
        var razor = File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Telas/Recepcao/InicioRecepcao.razor"));
        razor.Should().Contain("InicioRecepcaoTela.PercentualOcupado(").And.NotContain("ToString(\"P0\"");
    }

    [Fact]
    public void O_titulo_dos_cartoes_do_Inicio_tem_respiro()
        => ClassesSoCompactoTests.Css("telas/rec-inicio.css").Should()
            .Contain(".rec-inicio .rec-titulo{padding:var(--space-4) var(--space-6);min-height:64px");

    [Fact]
    public void Situacao_com_zero_some_menos_Todos_e_a_escolhida()
    {
        var contagens = new Dictionary<string, int> { ["todos"] = 3, ["pendente"] = 3, ["faltou"] = 0 };
        AgendaDoDiaNaTela.SituacoesNaTela(contagens, "todos").Select(s => (s.Chave, s.Quantos)).Should().Equal(("todos", 3), ("pendente", 3));
        AgendaDoDiaNaTela.SituacoesNaTela(contagens, "faltou").Select(s => s.Chave).Should().Equal("todos", "pendente", "faltou");
        // Dia vazio: "Todos 0" continua à vista.
        AgendaDoDiaNaTela.SituacoesNaTela(new Dictionary<string, int>(), "todos").Should().ContainSingle().Which.Chave.Should().Be("todos");
    }
}
