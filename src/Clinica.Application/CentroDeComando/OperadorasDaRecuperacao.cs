using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Regras;

namespace Clinica.Application.CentroDeComando;

/// <summary>As quatro operadoras da recuperação por competência (dez/2026).</summary>
public enum OperadoraRecuperacao
{
    UnimedCostaDoSol,
    SulAmerica,
    SaudePetrobras,
    Amil
}

/// <summary>
/// Que operadora é esta guia? A família de regra resolve três delas; a SulAmérica é um
/// convênio PERSONALIZADO e só o registro ANS do cadastro (ou o nome) a distingue — o mesmo
/// critério de <see cref="OperadorasTiss.DoCadastro"/>. Convênio que não é nenhuma das quatro
/// fica de fora (null): a tela não chuta.
/// </summary>
public static class OperadorasDaRecuperacao
{
    /// <summary>Registro ANS da Unimed Costa do Sol (público, o destino dos lotes dela).</summary>
    public const string RegistroAnsUnimedCostaDoSol = "302953";

    /// <summary>Registro ANS que a SulAmérica usa nas guias (o webservice responde com outro, 000043).</summary>
    public const string RegistroAnsSulAmericaNasGuias = "006246";

    public static IReadOnlyList<OperadoraRecuperacao> Todas { get; } =
        [OperadoraRecuperacao.UnimedCostaDoSol, OperadoraRecuperacao.SulAmerica, OperadoraRecuperacao.SaudePetrobras, OperadoraRecuperacao.Amil];

    public static string Nome(OperadoraRecuperacao operadora) => operadora switch
    {
        OperadoraRecuperacao.UnimedCostaDoSol => "Unimed Costa do Sol",
        OperadoraRecuperacao.SulAmerica => "SulAmérica",
        OperadoraRecuperacao.SaudePetrobras => "Saúde Petrobras",
        OperadoraRecuperacao.Amil => "Amil",
        _ => operadora.ToString()
    };

    /// <summary>
    /// De onde vem o demonstrativo desta operadora e se o leitor está confirmado. Nenhum dos
    /// três layouts foi visto num arquivo real da clínica: a tela diz isso em vez de prometer.
    /// </summary>
    public static string FonteDoDemonstrativo(OperadoraRecuperacao operadora) => operadora switch
    {
        OperadoraRecuperacao.Amil => "XML TISS do demonstrativo, por lote (layout a confirmar com um arquivo da Amil).",
        OperadoraRecuperacao.SaudePetrobras => "Exportação do APS em planilha CSV (colunas a confirmar com um arquivo do APS).",
        OperadoraRecuperacao.SulAmerica => "Demonstrativo em XML TISS ou planilha CSV (layout a confirmar com um arquivo da SulAmérica).",
        OperadoraRecuperacao.UnimedCostaDoSol => "Sem importação por enquanto: digite o que o demonstrativo da Unimed mostra.",
        _ => string.Empty
    };

    /// <summary>A Unimed fica só no lançamento manual até haver um arquivo para conferir.</summary>
    public static bool AceitaArquivo(OperadoraRecuperacao operadora) => operadora != OperadoraRecuperacao.UnimedCostaDoSol;

    /// <summary>A operadora do convênio de uma guia (família + código de catálogo).</summary>
    public static OperadoraRecuperacao? Classificar(Convenio familia, string? convenioCodigo)
    {
        switch (familia)
        {
            case Convenio.UnimedPadrao:
            case Convenio.UnimedIntercambio:
                return OperadoraRecuperacao.UnimedCostaDoSol;
            case Convenio.Amil:
                return OperadoraRecuperacao.Amil;
            case Convenio.Petrobras:
                return OperadoraRecuperacao.SaudePetrobras;
        }

        if (familia != Convenio.Personalizado) return null;
        if (DoRegistroAns(CatalogoConvenios.RegistroAns(convenioCodigo)) is { } peloRegistro) return peloRegistro;

        // NomeOuCodigo, não Nome: o Nome devolve "Unimed (Padrão)" para código desconhecido, o que
        // classificaria qualquer convênio sem cadastro como Unimed.
        var nome = Normalizar(CatalogoConvenios.NomeOuCodigo(convenioCodigo) + " " + convenioCodigo);
        if (nome.Contains("sulamerica")) return OperadoraRecuperacao.SulAmerica;
        if (nome.Contains("unimed") && nome.Contains("costa")) return OperadoraRecuperacao.UnimedCostaDoSol;
        if (nome.Contains("petrobras")) return OperadoraRecuperacao.SaudePetrobras;
        if (nome.Contains("amil")) return OperadoraRecuperacao.Amil;
        return null;
    }

    /// <summary>A operadora de um registro ANS (cabeçalho do demonstrativo, lote TISS).</summary>
    public static OperadoraRecuperacao? DoRegistroAns(string? registroAns)
    {
        var r = registroAns?.Trim();
        if (string.IsNullOrEmpty(r)) return null;
        if (r == RegistroAnsUnimedCostaDoSol) return OperadoraRecuperacao.UnimedCostaDoSol;
        if (r == RegistroAnsSulAmericaNasGuias || OperadorasTiss.SulAmerica.Reconhece(r)) return OperadoraRecuperacao.SulAmerica;
        if (OperadorasTiss.SaudePetrobras.Reconhece(r)) return OperadoraRecuperacao.SaudePetrobras;
        if (OperadorasTiss.Amil.Reconhece(r)) return OperadoraRecuperacao.Amil;
        return null;
    }

    internal static string Normalizar(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return string.Empty;
        var decomposto = texto.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
