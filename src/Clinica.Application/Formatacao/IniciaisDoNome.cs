namespace Clinica.Application.Formatacao;

/// <summary>
/// As iniciais do avatar, num lugar só (paciente, usuário da moldura, equipe, agenda). Contam só
/// as palavras do NOME: "(fictício)", "Dra." e "·" não são de ninguém, e conectivos minúsculos
/// ("de", "da", "dos") não viram sobrenome. "HML Importado Teste Um (ficticio)" → "HU", nunca
/// "H(" (homologação de 11/12/2026, financeiro D16).
/// </summary>
public static class IniciaisDoNome
{
    private static readonly HashSet<string> Tratamentos = new(StringComparer.OrdinalIgnoreCase) { "dr", "dra", "sr", "sra" };

    // Lista FECHADA: "não ter maiúscula" não é ser conectivo — "ana souza" digitado em minúsculas
    // é "AS", não "S".
    private static readonly HashSet<string> Conectivos = new(StringComparer.Ordinal) { "de", "da", "do", "das", "dos", "e", "d'" };

    public static string De(string? nome)
    {
        // O que está entre parênteses é observação ("(fictício)", "(inativo)"), não nome.
        var semObservacao = System.Text.RegularExpressions.Regex.Replace(nome ?? string.Empty, @"\([^)]*\)?", " ");
        var partes = semObservacao
            .Split(new[] { ' ', '\t', '·', '-', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(ContaComoNome).ToList();
        if (partes.Count == 0) return "?";
        var primeira = char.ToUpperInvariant(partes[0][0]);
        return partes.Count == 1 ? primeira.ToString() : $"{primeira}{char.ToUpperInvariant(partes[^1][0])}";
    }

    private static bool ContaComoNome(string p)
        => char.IsLetter(p[0])
           && !p.EndsWith('.')
           && !Tratamentos.Contains(p)
           && !Conectivos.Contains(p);
}
