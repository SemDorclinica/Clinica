using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A maquininha e a bandeira que a recepção ESCOLHE no recebimento em cartão (R34-A2,
/// homologação de 11/12/2026). Antes eram texto livre: "Stone", "stone " e "Ston" viravam três
/// maquininhas, e a taxa do Financeiro (que casa pelo nome) não era achada. A lista sai do
/// catálogo de taxas do Financeiro — é a mesma fonte que o cálculo da taxa consulta.
/// </summary>
public static class MaquininhasNaTela
{
    /// <summary>Rótulo da bandeira vazia: a taxa genérica do adquirente vale para todas.</summary>
    public const string RotuloBandeiraQualquer = "Outra / não sei";

    /// <summary>O caminho do cadastro na Gestão (22/12/2026: "Taxas e impostos" saiu do menu e ninguém achava onde cadastrar).</summary>
    public const string OndeCadastrar = "Gestão › Administração › Configurações › Maquininhas e taxas";

    public const string SemCatalogo =
        "Nenhuma maquininha está cadastrada. Quem cuida do Financeiro cadastra em " + OndeCadastrar + ", antes de receber em cartão.";

    /// <summary>Adquirentes com taxa ativa na data, sem repetição (sem diferenciar caixa nem espaços), em ordem alfabética.</summary>
    public static IReadOnlyList<string> Adquirentes(IEnumerable<TaxaCartao> catalogo, DateOnly data, string? atual = null)
        => ComAtual(catalogo
                .Where(t => t.VigenteEm(data) && !string.IsNullOrWhiteSpace(t.Adquirente))
                .Select(t => t.Adquirente.Trim()), atual);

    /// <summary>Bandeiras declaradas para o adquirente escolhido. Vazio = só a taxa genérica (vale para todas).</summary>
    public static IReadOnlyList<string> Bandeiras(IEnumerable<TaxaCartao> catalogo, string? adquirente, DateOnly data, string? atual = null)
    {
        if (string.IsNullOrWhiteSpace(adquirente)) return ComAtual([], atual);
        return ComAtual(catalogo
            .Where(t => t.VigenteEm(data)
                        && string.Equals(t.Adquirente?.Trim(), adquirente.Trim(), StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(t.Bandeira))
            .Select(t => t.Bandeira!.Trim()), atual);
    }

    /// <summary>A opção vazia do &lt;select&gt; volta como null, não como texto vazio.</summary>
    public static string? Escolha(object? valor)
        => valor?.ToString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    // Quem não edita PRESERVA: um valor já gravado (maquininha que saiu do catálogo) continua
    // na lista, para a remarcação não apagá-lo em silêncio.
    private static IReadOnlyList<string> ComAtual(IEnumerable<string> nomes, string? atual)
    {
        var lista = nomes.ToList();
        if (!string.IsNullOrWhiteSpace(atual)) lista.Add(atual.Trim());
        return lista
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(n => n, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), true))
            .ToList();
    }
}
