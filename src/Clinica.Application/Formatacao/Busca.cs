using System.Globalization;
using System.Text;

namespace Clinica.Application.Formatacao;

/// <summary>
/// (Mora na Application desde out/2026: as telas Blazor e as WPF filtram pela MESMA regra.)
///
/// Comparação de texto para FILTRO DIGITADO, dentro de listas já carregadas.
///
/// Não substitui a busca no banco (<c>SeletorPacienteViewModel</c>, que resolve limite e
/// ordem no SQL). Serve ao caso oposto: a lista já veio, tem dezenas de linhas, e a
/// pessoa digita para achar uma.
///
/// O acento é o ponto. Quem está com o demonstrativo da operadora na mão digita
/// "jose antonio" — sem tirar o acento dos DOIS lados, "José Antônio" não aparece, e o
/// filtro passa a impressão de que a guia não está na lista. Um filtro que esconde o que
/// existe é pior do que filtro nenhum, porque a pessoa conclui e age.
/// </summary>
public static class Busca
{
    /// <summary>
    /// <paramref name="texto"/> contém <paramref name="termo"/>, ignorando caixa e acento.
    /// Termo vazio casa com tudo — quem não digitou não filtrou.
    /// </summary>
    public static bool Casa(string? texto, string? termo)
    {
        if (string.IsNullOrWhiteSpace(termo)) return true;
        if (string.IsNullOrWhiteSpace(texto)) return false;

        return Simplificar(texto).Contains(Simplificar(termo), StringComparison.Ordinal);
    }

    /// <summary>
    /// Cada palavra de <paramref name="termo"/> é o COMEÇO de alguma palavra de <paramref name="texto"/> — todas
    /// juntas, ignorando caixa e acento; a palavra só de DÍGITOS tem de ser a palavra inteira (o "2" não acha o "25").
    /// Palavra é a sequência de letras e dígitos: "PV-AG2530" são "pv" e "ag2530", "0,25" são "0" e "25". Termo vazio
    /// casa com tudo.
    /// <para>
    /// Para listas de cadastro em que o número separado quer dizer algo (homologação 21/12/2026, Estoque: "armário 2"
    /// casava com o Armário 1, porque o "2" achava-se dentro de "0,25" e de "AG2530"). Por começo de palavra, "ag25"
    /// ainda acha o código AG2530, "alcool" acha "Álcool 70%" e "70" também.
    /// </para>
    /// </summary>
    public static bool CasaPalavras(string? texto, string? termo)
    {
        var buscadas = Palavras(termo);
        if (buscadas.Count == 0) return true;
        var doTexto = Palavras(texto);
        return buscadas.All(b => b.All(char.IsDigit)
            ? doTexto.Contains(b)
            : doTexto.Any(p => p.StartsWith(b, StringComparison.Ordinal)));
    }

    /// <summary>As palavras (letras e dígitos), já simplificadas.</summary>
    private static List<string> Palavras(string? texto)
    {
        var palavras = new List<string>();
        if (string.IsNullOrWhiteSpace(texto)) return palavras;
        var atual = new StringBuilder();
        foreach (var c in Simplificar(texto))
        {
            if (char.IsLetterOrDigit(c)) { atual.Append(c); continue; }
            if (atual.Length > 0) { palavras.Add(atual.ToString()); atual.Clear(); }
        }
        if (atual.Length > 0) palavras.Add(atual.ToString());
        return palavras;
    }

    /// <summary>Minúsculas, sem acento e sem espaço nas pontas.</summary>
    public static string Simplificar(string texto)
    {
        var decomposto = texto.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var limpo = new StringBuilder(decomposto.Length);

        foreach (var c in decomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                limpo.Append(c);

        return limpo.ToString().Normalize(NormalizationForm.FormC);
    }
}
