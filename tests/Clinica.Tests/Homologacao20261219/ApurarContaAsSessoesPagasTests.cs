using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D94 (homologação 20/12/2026): a pergunta do Apurar dizia "pelas 5 sessões de dezembro" num repasse de R$ 60,00
/// de uma sessão só: contava as sessões sem regra, que a mesma pergunta diz que "ficam de fora".
/// </summary>
public class ApurarContaAsSessoesPagasTests
{
    private static ItemDoRepasseDoMes Item(int id, string? regra, decimal valor = 0m, string? motivo = null, bool deOutroMes = false)
        => new(id, new DateOnly(2026, 12, 19), "Paciente", "Particular", "Consulta", 100m, valor, regra,
            Motivo: motivo, DeOutroMes: deOutroMes);

    [Fact]
    public void Conta_so_as_sessoes_com_regra_do_mes()
    {
        var linha = new LinhaDoRepasseDoMes(1, "Dr. Teste", [
            Item(1, "R$ 60,00 por atendimento", 60m),
            Item(2, null), Item(3, null), Item(4, null), Item(5, null),
            Item(6, null, motivo: ContaDoRepasseDoMes.MotivoAguardandoPagamento),
            Item(7, "R$ 60,00 por atendimento", 60m, deOutroMes: true)
        ], null);

        linha.SessoesNoValor.Should().Be(6, "a base de sempre, que a apuração grava, não muda");
        linha.SessoesPagasNoApurar.Should().Be(1);
        linha.ItensSemRegra.Should().Be(4);
    }
}
