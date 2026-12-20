namespace Clinica.Tests;

/// <summary>
/// Conteúdos FICTÍCIOS com a assinatura de cada formato (D186, dez/2026): o serviço agora confere
/// os primeiros bytes, e um teste que anexa "laudo.pdf" com bytes zerados passa a ser recusado.
/// Cada ajudante devolve a assinatura do formato seguida de enchimento até <c>tamanho</c> bytes.
/// </summary>
internal static class ArquivosDeTeste
{
    public static byte[] Pdf(int tamanho = 32) => Encher("%PDF-1.4\n"u8, tamanho);

    public static byte[] Png(int tamanho = 32) => Encher([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], tamanho);

    public static byte[] Jpeg(int tamanho = 32) => Encher([0xFF, 0xD8, 0xFF, 0xE0], tamanho);

    /// <summary>A caixa ISO de MP4, MOV e M4A: o tamanho do átomo e o "ftyp".</summary>
    public static byte[] Mp4(int tamanho = 32) => Encher([0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D], tamanho); // ....ftypisom

    /// <summary>Um executável do Windows: começa com "MZ".</summary>
    public static byte[] Exe(int tamanho = 32) => Encher([0x4D, 0x5A, 0x90, 0x00], tamanho);

    /// <summary>O conteúdo certo para o nome: o que os testes de mídia usam para gerar o arquivo pela extensão.</summary>
    public static byte[] Para(string nomeArquivo, int tamanho = 32) =>
        Path.GetExtension(nomeArquivo).ToLowerInvariant() switch
        {
            ".pdf" => Pdf(tamanho),
            ".png" => Png(tamanho),
            ".jpg" or ".jpeg" => Jpeg(tamanho),
            ".mp4" or ".mov" or ".m4a" => Mp4(tamanho),
            _ => throw new ArgumentException($"Sem conteúdo de teste para {nomeArquivo}.", nameof(nomeArquivo))
        };

    private static byte[] Encher(ReadOnlySpan<byte> assinatura, int tamanho)
    {
        var bytes = new byte[Math.Max(tamanho, assinatura.Length)];
        assinatura.CopyTo(bytes);
        for (var i = assinatura.Length; i < bytes.Length; i++) bytes[i] = (byte)'x';
        return bytes;
    }
}
