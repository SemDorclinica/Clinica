using Clinica.Application.Abstracoes;
using Clinica.Application.Formatacao;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// As faltas do período por profissional (dez/2026, Gestão · Agenda · Ocupação): a frase da linha
/// e a conta da porcentagem — faltas sobre o que tinha de acontecer (atendimentos + faltas).
/// </summary>
public class FaltasPorProfissionalTests
{
    private static MedidaOcupacao Medida(int atendimentos, int cancelados, int faltas)
        => new(atendimentos, cancelados, faltas, 0, 0, 0, 0, 0);

    [Fact]
    public void Sem_falta_nem_cancelamento_nao_ha_frase()
        => VisaoGeralDaAgendaNaTela.Ausencias(Medida(30, 0, 0)).Should().BeNull();

    [Fact]
    public void A_porcentagem_e_das_faltas_sobre_atendimentos_mais_faltas()
        => VisaoGeralDaAgendaNaTela.Ausencias(Medida(28, 0, 2)).Should().Be("2 faltas (6,7%)");

    [Fact]
    public void O_cancelamento_aparece_mas_nao_entra_na_base()
        => VisaoGeralDaAgendaNaTela.Ausencias(Medida(9, 3, 1)).Should().Be("1 falta (10%) · 3 cancelamentos");

    [Fact]
    public void So_cancelamento_nao_acusa_falta()
    {
        VisaoGeralDaAgendaNaTela.Ausencias(Medida(5, 1, 0)).Should().Be("1 cancelamento");
        new LinhaProfissionalOcupacao(new ProfissionalOcupacao(1, "Dra. Helena", "", Medida(5, 1, 0))).TemFalta.Should().BeFalse();
    }

    [Fact]
    public void Quem_so_faltou_tem_cem_por_cento()
        => VisaoGeralDaAgendaNaTela.Ausencias(Medida(0, 0, 2)).Should().Be("2 faltas (100%)");
}
