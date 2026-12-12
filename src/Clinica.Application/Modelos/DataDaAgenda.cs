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

    /// <summary>Anda <paramref name="dias"/> a partir do dia, parando no limite (nunca lança).</summary>
    public static DateOnly Andar(DateOnly dia, int dias)
    {
        var alvo = (long)dia.DayNumber + dias;
        if (alvo < Minima.DayNumber) return Minima;
        if (alvo > Maxima.DayNumber) return Maxima;
        return DateOnly.FromDayNumber((int)alvo);
    }

    /// <summary>O "min"/"max" do campo de data (yyyy-MM-dd): o calendário do navegador não oferece o que a tela recusa.</summary>
    public static string MinimaNoCampo => Minima.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static string MaximaNoCampo => Maxima.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>NOVO-3 (complemento do R6-A1): digitar 31/12/9999 era ignorado em silêncio e o campo ficava com 9999.</summary>
    public const string ForaDoIntervalo = "Data fora do intervalo aceito; mostrando hoje.";

    /// <summary>
    /// O título do dia com o ANO quando não é o ano corrente (R6-D1): "sex, 31/12" para 9999 fazia o leigo achar que
    /// estava neste ano, numa agenda vazia. Ex.: "seg, 04/01/2027".
    /// </summary>
    public static string Titulo(DateOnly dia, DateOnly hoje)
        => dia.Year == hoje.Year ? RodadaDeConfirmacao.TituloDoDia(dia, hoje) : $"{RodadaDeConfirmacao.TituloDoDia(dia, hoje)}/{dia.Year:0000}";
}
