using System.Globalization;

namespace Clinica.Application.Servicos;

/// <summary>Períodos de vigência abertos (null = sem início / sem fim), usados por taxas e tributos.</summary>
public static class Vigencias
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static bool SeCruzam(DateOnly? deA, DateOnly? ateA, DateOnly? deB, DateOnly? ateB)
        => (deA ?? DateOnly.MinValue) <= (ateB ?? DateOnly.MaxValue)
           && (deB ?? DateOnly.MinValue) <= (ateA ?? DateOnly.MaxValue);

    /// <summary>"de 01/12/2026 a 31/12/2026", "desde 01/12/2026", "até 31/12/2026" ou "sem prazo".</summary>
    public static string Descrever(DateOnly? de, DateOnly? ate) => (de, ate) switch
    {
        ({ } d, { } a) => $"de {d.ToString("dd/MM/yyyy", PtBr)} a {a.ToString("dd/MM/yyyy", PtBr)}",
        ({ } d, null) => $"desde {d.ToString("dd/MM/yyyy", PtBr)}",
        (null, { } a) => $"até {a.ToString("dd/MM/yyyy", PtBr)}",
        _ => "sem prazo"
    };
}
