using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A frase "corrigida por X em dd/MM/yyyy HH:mm" de uma sessão que foi alterada depois de
/// escrita (R6-B1, homologação de 11/12/2026).
///
/// Mora num lugar só porque o relatório em PDF e o posto dizem a MESMA coisa: a sessão
/// não é mais o que foi escrito no dia, e quem a mudou tem nome e hora. A versão anterior
/// continua guardada em <see cref="VersaoEvolucao"/> (art. 3º da Lei 13.787/2018); esta
/// frase é o aviso de que ela existe.
/// </summary>
public static class MarcaDeCorrecao
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// A frase a partir das versões guardadas (qualquer ordem). Nulo quando a sessão nunca
    /// foi corrigida.
    /// </summary>
    public static string? Texto(IReadOnlyCollection<VersaoEvolucao> versoes)
    {
        if (versoes.Count == 0) return null;
        var ultima = versoes.OrderBy(v => v.Versao).Last();
        return Texto(versoes.Count, ultima.SubstituidaPor, ultima.SubstituidaEm);
    }

    /// <summary>A mesma frase a partir do que a consulta do posto já projeta.</summary>
    public static string? Texto(int correcoes, string? por, DateTime? em)
    {
        if (correcoes <= 0) return null;
        var quem = string.IsNullOrWhiteSpace(por) ? "operador não registrado" : por.Trim();
        var quando = em is { } d ? $" em {d.ToString("dd/MM/yyyy HH:mm", PtBr)}" : string.Empty;
        var vezes = correcoes > 1 ? $" ({correcoes} correções)" : string.Empty;
        return $"corrigida por {quem}{quando}{vezes}";
    }
}
