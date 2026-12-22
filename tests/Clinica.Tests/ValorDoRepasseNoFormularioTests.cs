using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>As frases do formulário do valor do repasse (homologação do PR 112: D214 e D225).</summary>
public class ValorDoRepasseNoFormularioTests
{
    [Theory]
    [InlineData(null, false, "Informe o valor padrão em reais e centavos (ex.: 80,00).")]
    [InlineData(null, true, "Informe o percentual padrão, maior que 0 e até 100 (ex.: 35).")]
    [InlineData("Petrobras", false, "Informe o valor de Petrobras em reais e centavos (ex.: 80,00).")]
    [InlineData("Petrobras", true, "Informe o percentual de Petrobras, maior que 0 e até 100 (ex.: 35).")]
    [InlineData("Amil, Psiquiatria", false, "Informe o valor de Amil, Psiquiatria em reais e centavos (ex.: 80,00).")]
    public void D214_a_recusa_diz_o_campo_sem_repetir_a_palavra_valor(string? deQuem, bool emPercentual, string frase)
        => ValorDoRepasseNoFormulario.Recusa(deQuem, emPercentual).Should().Be(frase);
}
