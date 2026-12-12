namespace Clinica.Application.Modelos;

/// <summary>
/// Os limites de data das telas de agenda (homologação 11/12/2026: R6-A1 e R9-A1). O campo de data
/// aceita 31/12/9999, e o "Próximo dia" a partir dali estourava o DateOnly: a tela inteira trocava
/// pelo cartão "Value to add was out of range", em inglês. A navegação e o campo passam por aqui:
/// fora de 1901–2199 o campo é ignorado e as setas param no limite.
/// </summary>
public static class DataDaAgenda
{
    public static readonly DateOnly Minima = new(1901, 1, 1);
    public static readonly DateOnly Maxima = new(2199, 12, 31);

    public static bool Valida(DateOnly dia) => dia >= Minima && dia <= Maxima;

    /// <summary>
    /// R6-D5 (homologação R2): a data DIGITADA no campo da grade. Devolve a frase de recusa quando ela
    /// existe mas cai fora do calendário (31/12/9999 deixava o campo em 9999 e o calendário em dez/2026,
    /// em silêncio); nulo quando a data vale ou o campo está vazio/incompleto (a pessoa ainda digita).
    /// Quem chama volta o campo ao dia que a grade mostra.
    /// </summary>
    public static string? RecusaDoCampo(string? valor, DateOnly diaNaGrade)
    {
        if (!DateOnly.TryParseExact(valor, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) || Valida(d))
            return null;
        return $"Data fora do calendário da agenda ({d:dd/MM/yyyy}): use uma data de {Minima:dd/MM/yyyy} a {Maxima:dd/MM/yyyy}. "
             + $"A grade continua em {diaNaGrade:dd/MM/yyyy}.";
    }

    /// <summary>Anda <paramref name="dias"/> a partir do dia, parando no limite (nunca lança).</summary>
    public static DateOnly Andar(DateOnly dia, int dias)
    {
        var alvo = (long)dia.DayNumber + dias;
        if (alvo < Minima.DayNumber) return Minima;
        if (alvo > Maxima.DayNumber) return Maxima;
        return DateOnly.FromDayNumber((int)alvo);
    }
}
