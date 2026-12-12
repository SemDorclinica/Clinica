using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A RESPOSTA da conferência de um papel pelo código impresso no rodapé (out/2026, quando a tela
/// Documentos emitidos do Gerente saiu do WPF). É o ato de quem RECEBE um documento de fora — a
/// empresa que ligou, a escola, o convênio —, e o que este sistema oferece no lugar da
/// assinatura ICP-Brasil no papel que não a tem.
///
/// Mora aqui porque é FRASE que a tela afirma ("válido", "CANCELADO em …", "não saiu deste
/// sistema") e porque duas telas fazem a mesma conferência (a central da Recepção e a da
/// direção): duas redações divergiriam na primeira correção.
///
/// ⚠️ "Não confere" é RESPOSTA, não erro de sistema — e é a resposta que a conferência existe
/// para dar. Por isso ela tem o mesmo destaque do cancelado: os dois pedem atenção.
/// </summary>
public static class ConferenciaPeloCodigo
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string CodigoEmBranco = "Digite o código impresso no rodapé do documento.";

    public static string NaoEncontrado(string codigo)
        => PareceNumero(codigo)
            ? $"\"{codigo.Trim()}\" é o NÚMERO do documento, não o código de conferência. O código fica no rodapé do papel, ao lado de \"Conferência\" — digite-o aqui."
            : $"Nenhum documento com o código \"{codigo}\". Confira a digitação; se estiver certa, o papel não saiu deste sistema.";

    /// <summary>
    /// G10-D1 (rodada 2, dez/2026): a própria lista mostra o NÚMERO ("2026/0065"), e quem o digitava
    /// em "Conferir" lia "o papel não saiu deste sistema" — e concluía que o papel era falso. O
    /// formato AAAA/NNNN (com ou sem o prefixo "REC", "ORC"…) nunca é código de conferência.
    /// </summary>
    public static bool PareceNumero(string? texto)
        => !string.IsNullOrWhiteSpace(texto)
           && System.Text.RegularExpressions.Regex.IsMatch(texto.Trim(), @"^([A-Za-z]{2,4}\s*)?\d{4}\s*/\s*\d{1,6}$");

    /// <summary>G10-D2: o botão Conferir só liga com algo digitado — clicar no vazio era um clique à toa.</summary>
    public static bool PodeConferir(string? codigo, bool conferindo) => !conferindo && !string.IsNullOrWhiteSpace(codigo);

    /// <summary>
    /// "Receituário 2026/0012 · Maria Silva · emitido em 03/10/2026 · válido" — ou a
    /// situação de cancelado com a data e o motivo.
    /// </summary>
    public static string Achado(DocumentoClinico doc)
    {
        var quem = doc.Paciente?.Nome ?? "(paciente removido)";
        var situacao = Situacao(doc);
        return $"{CentralDocumentosService.RotularClinico(doc.Tipo)} {doc.Numero} · {quem} · "
               + $"emitido em {doc.Data.ToString("dd/MM/yyyy", PtBr)} · {situacao}";
    }

    /// <summary>A situação de quem não foi assinado digitalmente (dez/2026, R6-A3) — a mesma ressalva do rodapé do PDF.</summary>
    public const string NaoAssinado = "não assinado digitalmente — só vale com a assinatura à caneta no papel";

    /// <summary>
    /// A situação que a conferência afirma (dez/2026, R6-A3). "válido" só para quem foi assinado
    /// digitalmente (ou é um termo, que vale pela assinatura do PACIENTE): o papel sem assinatura digital
    /// existe no sistema, mas a conferência não pode chamá-lo de "válido" sem ressalva — quem confere não
    /// vê a caneta. Mesma regra do selo "SEM ASSINATURA DIGITAL" do PDF.
    /// </summary>
    public static string Situacao(DocumentoClinico doc)
    {
        if (doc.Cancelado)
            return $"CANCELADO em {doc.CanceladoEm?.ToString("dd/MM/yyyy", PtBr)} — {(string.IsNullOrWhiteSpace(doc.MotivoCancelamento) ? DocumentosEmitidosNaTela.SemMotivo : doc.MotivoCancelamento)}";
        return DocumentosClinicosPdfService.SemAssinaturaDigital(doc, paraAssinaturaEletronica: false, previa: false)
            ? NaoAssinado
            : "válido";
    }

    /// <summary>"Recibo REC 2026/0011 · Maria Silva · emitido em 11/12/2026 · válido" (B13).</summary>
    public static string Achado(DocumentoFinanceiro doc)
    {
        var quem = !string.IsNullOrWhiteSpace(doc.Destinatario) ? doc.Destinatario : doc.Paciente?.Nome ?? "—";
        var situacao = doc.Cancelado
            ? $"CANCELADO em {doc.CanceladoEm?.ToString("dd/MM/yyyy", PtBr)} — {(string.IsNullOrWhiteSpace(doc.MotivoCancelamento) ? DocumentosEmitidosNaTela.SemMotivo : doc.MotivoCancelamento)}"
            : "válido";
        return $"{TipoDocumentoFinanceiroInfo.Rotular(doc.Tipo)} {doc.Numero} · {quem} · "
               + $"emitido em {doc.Data.ToString("dd/MM/yyyy", PtBr)} · {situacao}";
    }
}
