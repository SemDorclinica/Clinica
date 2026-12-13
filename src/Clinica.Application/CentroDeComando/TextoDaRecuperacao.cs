using System.Globalization;

namespace Clinica.Application.CentroDeComando;

/// <summary>Formatação pt-BR dos textos da recuperação (a Application não enxerga o <c>Formato</c> da UI).</summary>
public static class TextoDaRecuperacao
{
    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Data(DateOnly data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string Data(DateOnly? data) => data is { } d ? Data(d) : "—";

    public static string Dinheiro(decimal valor) => valor.ToString("C", PtBr);

    /// <summary>Valor com as guias sem preço ditas por extenso: "R$ 300,00 + 2 sem preço".</summary>
    public static string Dinheiro(Parcela p) => p.NaoApuradas == 0
        ? Dinheiro(p.Valor)
        : p.NaoApuradas == p.Guias
            ? "não apurado"
            : $"{Dinheiro(p.Valor)} + {p.NaoApuradas} sem preço";

    public static string DinheiroOuNaoApurado(decimal? valor) => valor is { } v ? Dinheiro(v) : "não apurado";

    public static string Mes(DateOnly mes)
    {
        var t = mes.ToString("MMMM 'de' yyyy", PtBr);
        return char.ToUpper(t[0], PtBr) + t[1..];
    }

    /// <summary>Número para CSV (vírgula decimal, sem símbolo).</summary>
    public static string Numero(decimal? valor) => valor is { } v ? v.ToString("0.00", PtBr) : string.Empty;
}
