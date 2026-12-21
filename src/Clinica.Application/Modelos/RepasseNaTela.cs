using System.Globalization;

namespace Clinica.Application.Modelos;

/// <summary>
/// A vigência de uma regra de repasse por extenso. A tabela de regras ("Regras de repasse") saiu em dez/2026:
/// os valores moram na grade da tela Repasse (<see cref="ValoresDoRepasseNaTela"/>).
/// Data em pt-BR FIXO: a tela roda no Windows da clínica e na prévia em Linux.
/// </summary>
public static class RepasseNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"a partir de 01/09/2026", "até …", "01/09/2026 a 30/09/2026" ou "sempre".</summary>
    public static string Vigencia(DateOnly? de, DateOnly? ate) => (de, ate) switch
    {
        (null, null) => "sempre",
        ({ } d, null) => $"a partir de {Data(d)}",
        (null, { } a) => $"até {Data(a)}",
        var (d, a) => $"{Data(d!.Value)} a {Data(a!.Value)}"
    };

    private static string Data(DateOnly d) => d.ToString("dd/MM/yyyy", PtBr);
}
