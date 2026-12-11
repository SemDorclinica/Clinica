namespace Clinica.Application.Modelos;

/// <summary>
/// A troca de acento da busca de paciente (R1-A2/R7-A1). A MESMA lista serve ao termo digitado (em memória) e
/// ao nome no banco (REPLACE encadeado em <c>ClinicaRepositorio.FiltrarPacientes</c>), para os dois lados ficarem
/// iguais. Tem as maiúsculas porque o lower() do SQLite só baixa ASCII.
/// </summary>
public static class TextoDeBusca
{
    // ⚠️ No máximo ~24 trocas: o REPLACE encadeado no SQLite estoura a pilha do analisador
    // ("parser stack overflow") a partir de ~29 níveis. Por isso só as letras dos nomes brasileiros.
    public static readonly IReadOnlyList<(string De, string Para)> Acentos =
    [
        ("á", "a"), ("à", "a"), ("â", "a"), ("ã", "a"),
        ("Á", "a"), ("Â", "a"), ("Ã", "a"),
        ("é", "e"), ("ê", "e"), ("É", "e"), ("Ê", "e"),
        ("í", "i"), ("Í", "i"),
        ("ó", "o"), ("ô", "o"), ("õ", "o"), ("Ó", "o"), ("Ô", "o"), ("Õ", "o"),
        ("ú", "u"), ("Ú", "u"),
        ("ç", "c"), ("Ç", "c"),
    ];

    /// <summary>O texto com as letras acentuadas da lista trocadas pela letra simples (minúscula).</summary>
    public static string SemAcento(string texto)
    {
        foreach (var (de, para) in Acentos)
            texto = texto.Replace(de, para, StringComparison.Ordinal);
        return texto;
    }
}
