using Clinica.Application.Grd;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Clinica.Infrastructure;

/// <summary>
/// O texto de cada página de um PDF, na ordem de leitura (PdfPig). Usado pelo "Conferir GRD" para
/// ler o "Protocolo de Remessa de Contas" da SulAmérica: rótulo numa linha, valor na seguinte.
/// </summary>
public sealed class ExtratorTextoPdf : IExtratorTextoPdf
{
    public IReadOnlyList<string> Paginas(byte[] pdf)
    {
        using var documento = PdfDocument.Open(pdf);
        return documento.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)).ToList();
    }
}
