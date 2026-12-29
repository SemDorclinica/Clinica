using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D124 (F10.7): na Declaração de comparecimento, "1100" em Chegada e "1140" em Saída eram recusados ("use 14:30"),
/// e o Marcar já entende essas horas. Os dois usam agora a mesma leitura.
/// </summary>
public sealed class HoraDaDeclaracaoComoNoMarcarTests
{
    [Theory]
    [InlineData("1100", "11:00")]
    [InlineData("1140", "11:40")]
    [InlineData("14", "14:00")]
    [InlineData("14h30", "14:30")]
    [InlineData("9:5", "09:05")]
    [InlineData("14:30", "14:30")]
    public void Chegada_e_saida_entendem_a_hora_como_o_Marcar(string digitado, string esperado)
    {
        RascunhoDeDocumento.LerHora(digitado, "chegada")!.Value.ToString("HH:mm").Should().Be(esperado);
        RascunhoDeDocumento.HoraAoSairDoCampo(digitado).Should().Be(esperado);
    }

    [Fact]
    public void Hora_invalida_continua_recusada_com_a_frase()
    {
        var recusa = () => RascunhoDeDocumento.LerHora("25:99", "saída");
        recusa.Should().Throw<InvalidOperationException>().WithMessage("A hora de saída não foi entendida — use 14:30.");
        RascunhoDeDocumento.HoraAoSairDoCampo("25:99").Should().Be("25:99");
        RascunhoDeDocumento.LerHora("  ", "saída").Should().BeNull();
    }
}
