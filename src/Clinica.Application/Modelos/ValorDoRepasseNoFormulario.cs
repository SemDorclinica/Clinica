namespace Clinica.Application.Modelos;

/// <summary>
/// As frases do formulário do valor do repasse (<c>ValorDoRepasseForm</c>): o que ele recusa e o que ele explica sobre o
/// campo em branco. Ficam aqui, puras e com teste (<c>ValorDoRepasseNoFormularioTests</c>); o Razor só as mostra.
/// </summary>
public static class ValorDoRepasseNoFormulario
{
    /// <summary>
    /// A recusa do número que não se lê, pelo nome do campo (D214: saía "Informe o valor de valor padrão").
    /// <paramref name="deQuem"/> nulo é o valor padrão da célula; senão, o convênio ou a especialidade ("Petrobras",
    /// "Amil, Psiquiatria").
    /// </summary>
    public static string Recusa(string? deQuem, bool emPercentual)
    {
        var campo = (emPercentual ? "o percentual " : "o valor ") + (deQuem is null ? "padrão" : $"de {deQuem}");
        return emPercentual
            ? $"Informe {campo}, maior que 0 e até 100 (ex.: 35)."
            : $"Informe {campo} em reais e centavos (ex.: 80,00).";
    }
}
