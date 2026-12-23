using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A planilha do Repasse do mês (Gerente v2, 18/12/2026): uma linha por item e o total de cada
/// profissional. O total é o APURADO quando a apuração existe, e o item sem preço não vira R$ 0,00.
/// </summary>
public sealed class RepasseDoMesPlanilhaTests
{
    private static readonly DateOnly Dia = new(2026, 12, 10);

    [Fact]
    public void Uma_linha_por_item_e_o_total_do_profissional_em_seguida()
    {
        var helena = new LinhaDoRepasseDoMes(1, "Dra. Helena",
        [
            new(10, Dia.AddDays(1), "Bruno", "Unimed", "Eletroacupuntura", 62.50m, 0m, "R$ 60,00 por atendimento"),
            new(10, Dia.AddDays(1), "Bruno", "Unimed", "Acupuntura", 145m, 60m, "R$ 60,00 por atendimento"),
            new(11, Dia, "Ana", "Petrobras", "Consulta", 0m, 0m, null),
        ], null);

        var linhas = ContaDoRepasseDoMes.LinhasCsv([helena]);

        linhas.Should().HaveCount(4);
        linhas.Should().AllSatisfy(l => l.Should().HaveCount(ContaDoRepasseDoMes.CabecalhoCsv.Count));
        linhas[0].Should().Equal("Dra. Helena", "10/12/2026", "Ana", "Petrobras", "Consulta", "sem preço", "sem regra", "R$ 0,00", "A apurar");
        linhas[1][1].Should().Be("11/12/2026");
        linhas[3].Should().Equal("Dra. Helena", "Total", "2 sessões", "", "", "R$ 207,50", "R$ 60,00 por atendimento", "R$ 60,00", "A apurar");
    }

    [Fact]
    public void Profissional_apurado_sai_com_o_valor_gravado_e_nao_o_recalculado()
    {
        var apurado = new LinhaDoRepasseDoMes(2, "Dr. Marcos",
            [new(20, Dia, "Carla", "Amil", "Consulta", 210m, 70m, "R$ 70,00 por atendimento")],
            new RepasseApurado { Valor = 60m, BaseCalculo = 200m, RegraDescricao = "R$ 60,00 por atendimento" });

        var total = ContaDoRepasseDoMes.LinhasCsv([apurado])[^1];

        total[5].Should().Be("R$ 200,00");
        total[7].Should().Be("R$ 60,00");
        total[8].Should().Be("Apurado");
    }

    [Fact]
    public void Profissional_so_com_itens_sem_regra_tem_total_em_traco()
    {
        var semRegra = new LinhaDoRepasseDoMes(3, "Dr. Túlio",
            [new(30, Dia, "Davi", "Amil", "Consulta", 210m, 0m, null)], null);

        var total = ContaDoRepasseDoMes.LinhasCsv([semRegra])[^1];

        total[7].Should().Be("—");
        total[8].Should().Be("Sem valor definido");
    }
}
