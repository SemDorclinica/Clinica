using System.Globalization;
using System.Text.RegularExpressions;

namespace Clinica.Application.Formatacao;

/// <summary>
/// Leitura dos números que a clínica digita. Mora na Application (out/2026) porque passou
/// a ter DOIS desenhos de tela que a usam — o WPF (o <c>Valores</c> do shell, que agora só
/// repassa para cá) e as telas Blazor do Financeiro. Duas cópias da mesma regra viram dois
/// comportamentos diferentes no dia em que uma delas for corrigida.
/// </summary>
/// <remarks>
/// Homologação 11/12/2026 (B5): a leitura tentava primeiro o pt-BR com milhar, onde o ponto
/// é milhar — "1250.00" virava 125.000,00 no Caixa, nas Contas, no Pix e no repasse, e
/// "1,2,3" virava 123. Agora a regra é uma só, sem cultura do Windows:
/// <list type="bullet">
/// <item>com vírgula e ponto, o ÚLTIMO dos dois é o decimal e o outro tem de ser milhar bem formado ("1.250,00", "1,250.00");</item>
/// <item>só vírgula: uma vírgula é decimal ("10,5"); várias vírgulas são recusadas ("1,2,3");</item>
/// <item>só ponto: um ponto seguido de 1 ou 2 dígitos é decimal ("1250.00", "10.5", "1.5");
/// pontos separando grupos de 3 são milhar ("1.250", "1.250.000"); o resto é recusado;</item>
/// <item>espaço entre grupos de 3 vale como milhar ("1 250,00").</item>
/// </list>
/// </remarks>
public static class LeituraDeValores
{
    /// <summary>Entrada decimal sem separador de milhar; vírgula e ponto indicam fração, independentemente do Windows.</summary>
    public static bool TentarLerNumeroExato(string? texto, out decimal valor)
        => decimal.TryParse(texto?.Trim().Replace(',', '.'),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor);

    private static readonly Regex MilharComPonto = new(@"^\d{1,3}(\.\d{3})+$", RegexOptions.CultureInvariant);
    private static readonly Regex MilharComVirgula = new(@"^\d{1,3}(,\d{3})+$", RegexOptions.CultureInvariant);
    private static readonly Regex MilharComEspaco = new(@"^\d{1,3}( \d{3})+", RegexOptions.CultureInvariant);
    private static readonly Regex SoDigitos = new(@"^\d+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Lê um número como a clínica digita, com sinal opcional, pela regra única descrita na classe.
    /// Devolve falso para texto vazio ou que não seja número bem formado (nunca "adivinha").
    /// </summary>
    public static bool TentarLerNumero(string? texto, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;

        var limpo = texto.Trim().Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        var negativo = false;
        if (limpo.StartsWith('-')) { negativo = true; limpo = limpo[1..].Trim(); }
        else if (limpo.StartsWith('+')) limpo = limpo[1..].Trim();
        if (limpo.Length == 0) return false;

        // Espaço só vale como milhar entre grupos de 3 ("1 250,00"); qualquer outro espaço recusa.
        if (limpo.Contains(' ') || limpo.Contains(' '))
        {
            limpo = limpo.Replace(' ', ' ');
            var parteInteira = limpo.Split(',', '.')[0];
            if (!MilharComEspaco.IsMatch(parteInteira) || MilharComEspaco.Match(parteInteira).Length != parteInteira.Length)
                return false;
            limpo = limpo.Replace(" ", string.Empty);
        }

        string inteiro, fracao;
        var ultimaVirgula = limpo.LastIndexOf(',');
        var ultimoPonto = limpo.LastIndexOf('.');

        if (ultimaVirgula >= 0 && ultimoPonto >= 0)
        {
            var decimalEhVirgula = ultimaVirgula > ultimoPonto;
            var sep = decimalEhVirgula ? ',' : '.';
            var pos = decimalEhVirgula ? ultimaVirgula : ultimoPonto;
            inteiro = limpo[..pos];
            fracao = limpo[(pos + 1)..];
            if (inteiro.Contains(sep)) return false;
            if (!(decimalEhVirgula ? MilharComPonto : MilharComVirgula).IsMatch(inteiro)) return false;
            inteiro = inteiro.Replace(decimalEhVirgula ? "." : ",", string.Empty);
        }
        else if (ultimaVirgula >= 0)
        {
            if (limpo.IndexOf(',') != ultimaVirgula) return false; // "1,2,3"
            inteiro = limpo[..ultimaVirgula];
            fracao = limpo[(ultimaVirgula + 1)..];
        }
        else if (ultimoPonto >= 0)
        {
            if (limpo.IndexOf('.') == ultimoPonto && Regex.IsMatch(limpo, @"^\d+\.\d{1,2}$"))
            {
                inteiro = limpo[..ultimoPonto];
                fracao = limpo[(ultimoPonto + 1)..];
            }
            else if (MilharComPonto.IsMatch(limpo))
            {
                inteiro = limpo.Replace(".", string.Empty);
                fracao = string.Empty;
            }
            else return false; // "1.2345", "1.2.3"
        }
        else
        {
            inteiro = limpo;
            fracao = string.Empty;
        }

        if (inteiro.Length == 0) inteiro = "0";
        if (!SoDigitos.IsMatch(inteiro) || (fracao.Length > 0 && !SoDigitos.IsMatch(fracao))) return false;
        if (inteiro.Length > 15) return false; // além disso não é valor de clínica, é tecla presa

        var montado = fracao.Length > 0 ? $"{inteiro}.{fracao}" : inteiro;
        if (!decimal.TryParse(montado, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor))
            return false;
        if (negativo) valor = -valor;
        return true;
    }

    /// <summary>
    /// Aceita o valor como a clínica digita: "1.250,00" (pt-BR) e também "1250.00".
    /// O sinal nunca sai daqui — quem decide entrada ou saída é o tipo do lançamento.
    /// Devolve falso para zero e negativo; para campos em que zero vale, use <see cref="TentarLerValorOuZero"/>.
    /// </summary>
    public static bool TentarLerDecimal(string? texto, out decimal valor)
        => TentarLerNumero(texto, out valor) && valor > 0;

    /// <summary>
    /// Como <see cref="TentarLerDecimal"/>, mas aceita zero (ex.: "a gaveta estava vazia" no
    /// fechamento do caixa — Homologação A13). Negativo continua recusado.
    /// </summary>
    public static bool TentarLerValorOuZero(string? texto, out decimal valor)
        => TentarLerNumero(texto, out valor) && valor >= 0;

    /// <summary>
    /// D42 (homologação 11/12/2026): a frase da recusa diz O QUE está errado. "50 reais" não é
    /// "valor menor que zero", é texto que não se lê; vazio é "informe"; zero e negativo são
    /// "maior que zero". Devolve null quando o valor serve (positivo).
    /// </summary>
    public static string? RecusaDoValor(string? texto, string exemplo = "150,00")
    {
        if (string.IsNullOrWhiteSpace(texto)) return "Informe o valor.";
        if (!TentarLerNumero(texto, out var valor)) return $"Valor não reconhecido. Use só números, como {exemplo}.";
        return valor > 0 ? null : "O valor precisa ser maior que zero.";
    }

    /// <summary>Valor em reais escrito por extenso numérico, para a tela mostrar "= R$ 1.250,00" antes de gravar.</summary>
    public static string? EmReais(string? texto)
        => TentarLerNumero(texto, out var v) ? v.ToString("C2", new CultureInfo("pt-BR")) : null;

    /// <summary>
    /// Quantidade de insumo: aceita fração ("0,5" de um frasco) e recusa o negativo —
    /// quem tira do estoque é o tipo do movimento, não o sinal digitado. Campo vazio
    /// devolve zero e vale como "não consumiu", que é o caso comum.
    /// "1.5" é um e meio (antes virava 15 — Homologação B5, Rodada 7).
    /// </summary>
    public static bool TentarLerQuantidade(string? texto, out decimal quantidade)
    {
        quantidade = 0;
        if (string.IsNullOrWhiteSpace(texto)) return true;
        return TentarLerNumero(texto, out quantidade) && quantidade >= 0;
    }
}
