namespace Clinica.Domain.Regras;

/// <summary>
/// Os TIPOS DE ARQUIVO que entram no registro do paciente e os que o app instalado abre sozinho
/// (D186, dez/2026).
/// <para>
/// O que a homologação achou: a ficha aceitava "Todos os arquivos", o serviço não conferia o tipo e
/// o "Abrir" entregava o arquivo ao Windows — um .exe anexado à ficha RODAVA no posto de quem
/// clicasse. A regra mora aqui, num lugar só: a tela, o WhatsApp, o tablet e a importação do Smart
/// Clinic chegam ao mesmo serviço, e o serviço chama esta conferência.
/// </para>
/// <para>
/// A lista é FECHADA e confere duas coisas: a EXTENSÃO do nome (é ela que decide qual programa o
/// Windows chama) e a ASSINATURA do conteúdo (os primeiros bytes). Um "exame.pdf.exe" cai pela
/// extensão; um "exame.pdf" que por dentro é um executável cai pela assinatura. Na produção
/// (20/12/2026) a ficha tem 757 PDFs e 1 JPG e nada mais — por isso documento é PDF, JPG ou PNG, e
/// nenhum outro formato entra sem a clínica precisar dele.
/// </para>
/// </summary>
public static class TiposDeArquivo
{
    /// <summary>A ficha do paciente e o laudo do exame: a folha que o paciente trouxe ou o exame que chegou.</summary>
    public static TiposAceitos Documentos { get; } = new("PDF, JPG ou PNG", [".pdf", ".jpg", ".jpeg", ".png"]);

    /// <summary>
    /// O anexo da SESSÃO: o documento e também o vídeo da marcha e o áudio da ausculta
    /// (<see cref="MidiaClinica"/>) — os quatro formatos que a tela da sessão já oferecia.
    /// </summary>
    public static TiposAceitos DocumentosEMidia { get; } = new(
        "PDF, JPG, PNG, MP4, MOV, M4A ou MP3", [".pdf", ".jpg", ".jpeg", ".png", ".mp4", ".mov", ".m4a", ".mp3"]);

    /// <summary>
    /// O que o app instalado entrega ao Windows para ABRIR depois de salvar: PDF, imagem, a mídia do
    /// prontuário e o que o próprio sistema exporta (planilha, CSV, XML TISS, texto). Lista BRANCA —
    /// executável, atalho, script, página HTML, SVG e documento do Office com macro só são salvos.
    /// Decide pela extensão do caminho GRAVADO, que é a que o Windows usa para escolher o programa;
    /// o nome que a pessoa digitou na janela de salvar conta, não o sugerido.
    /// </summary>
    public static bool AbreNoLeitor(string? caminho)
        => !string.IsNullOrWhiteSpace(caminho)
           && AbremNoLeitor.Contains(Path.GetExtension(caminho), StringComparer.OrdinalIgnoreCase);

    private static readonly string[] AbremNoLeitor =
    [
        ".pdf",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic",
        ".mp4", ".mov", ".m4a", ".mp3",
        ".csv", ".txt", ".xml", ".xlsx",
    ];

    /// <summary>O que os primeiros bytes dizem que o arquivo é. Não lê além de 12 bytes.</summary>
    public static ConteudoDeArquivo Detectar(ReadOnlySpan<byte> c)
    {
        if (c.StartsWith("%PDF"u8)) return ConteudoDeArquivo.Pdf;
        if (c.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ConteudoDeArquivo.Png;
        if (c.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return ConteudoDeArquivo.Jpeg;
        // MP4, MOV e M4A são a mesma caixa (ISO/QuickTime): o primeiro átomo depois do tamanho.
        // O "ftyp" é o de todo celular; "moov", "mdat", "wide" e "free" são de QuickTime antigo.
        if (c.Length >= 8 && (c[4..8].SequenceEqual("ftyp"u8) || c[4..8].SequenceEqual("moov"u8)
                              || c[4..8].SequenceEqual("mdat"u8) || c[4..8].SequenceEqual("wide"u8)
                              || c[4..8].SequenceEqual("free"u8)))
            return ConteudoDeArquivo.MidiaIso;
        // MP3: com etiqueta ID3, ou começando direto num quadro (11 bits de sincronia).
        if (c.StartsWith("ID3"u8) || c.Length >= 2 && c[0] == 0xFF && (c[1] & 0xE0) == 0xE0)
            return ConteudoDeArquivo.Mp3;
        return ConteudoDeArquivo.Desconhecido;
    }
}

/// <summary>O que o conteúdo de um arquivo é, pela assinatura (<see cref="TiposDeArquivo.Detectar"/>).</summary>
public enum ConteudoDeArquivo
{
    Desconhecido,
    Pdf,
    Png,
    Jpeg,
    /// <summary>MP4, MOV ou M4A — a assinatura não separa vídeo de áudio; quem separa é a extensão.</summary>
    MidiaIso,
    Mp3
}

/// <summary>
/// Uma lista fechada de tipos (<see cref="TiposDeArquivo"/>): a frase da tela, o filtro do seletor e a
/// conferência do serviço saem do MESMO objeto, para a tela nunca prometer o que o serviço recusa.
/// </summary>
public sealed class TiposAceitos
{
    internal TiposAceitos(string nomes, IReadOnlyList<string> extensoes)
    {
        Nomes = nomes;
        Extensoes = extensoes;
        var padrao = string.Join(';', extensoes.Select(e => "*" + e));
        Filtro = $"{nomes} ({padrao})|{padrao}";
    }

    /// <summary>Como a tela escreve a lista: "PDF, JPG ou PNG".</summary>
    public string Nomes { get; }

    /// <summary>As extensões aceitas, com o ponto e em minúsculas.</summary>
    public IReadOnlyList<string> Extensoes { get; }

    /// <summary>A frase ao lado do botão de escolher o arquivo.</summary>
    public string Frase => $"Tipos aceitos: {Nomes}.";

    /// <summary>O filtro do seletor de arquivos — sem "Todos os arquivos".</summary>
    public string Filtro { get; }

    /// <summary>
    /// Por que o arquivo NÃO entra, na frase da tela; nulo quando entra. Nome vazio e arquivo vazio
    /// não são assunto daqui: cada serviço já os recusa com a frase dele, antes desta conferência.
    /// </summary>
    public string? Recusa(string? nomeArquivo, ReadOnlySpan<byte> conteudo)
    {
        if (string.IsNullOrWhiteSpace(nomeArquivo) || conteudo.IsEmpty) return null;
        var nome = nomeArquivo.Trim();
        var extensao = Path.GetExtension(nome).ToLowerInvariant();
        if (!Extensoes.Contains(extensao))
            return $"O arquivo \"{nome}\" não pode ser anexado: só valem {Nomes}.";
        if (!Combina(extensao, TiposDeArquivo.Detectar(conteudo)))
            return $"O arquivo \"{nome}\" não pode ser anexado: o nome termina em {extensao}, mas o conteúdo "
                   + $"não é de {Familia(extensao)}. Gere o arquivo de novo a partir do original.";
        return null;
    }

    /// <summary>A mesma conferência em poucas palavras, para a linha da prévia da importação.</summary>
    public string? MotivoCurto(string? nomeArquivo, ReadOnlySpan<byte> conteudo)
    {
        if (string.IsNullOrWhiteSpace(nomeArquivo) || conteudo.IsEmpty) return null;
        var extensao = Path.GetExtension(nomeArquivo.Trim()).ToLowerInvariant();
        if (!Extensoes.Contains(extensao))
            return $"tipo {(extensao.Length == 0 ? "sem extensão" : extensao)} não aceito (só {Nomes})";
        return Combina(extensao, TiposDeArquivo.Detectar(conteudo))
            ? null
            : $"o nome diz {extensao}, mas o conteúdo não é de {Familia(extensao)}";
    }

    /// <summary>Recusa com <see cref="InvalidOperationException"/> e a frase de <see cref="Recusa"/>.</summary>
    public void Exigir(string? nomeArquivo, ReadOnlySpan<byte> conteudo)
    {
        if (Recusa(nomeArquivo, conteudo) is { } recusa) throw new InvalidOperationException(recusa);
    }

    /// <summary>
    /// O MIME do arquivo aceito: o da imagem sai do CONTEÚDO (o JPG salvo como .png é JPEG), o resto
    /// da extensão. Nulo quando o arquivo não é aceito.
    /// </summary>
    public string? Mime(string? nomeArquivo, ReadOnlySpan<byte> conteudo)
    {
        if (string.IsNullOrWhiteSpace(nomeArquivo) || conteudo.IsEmpty || Recusa(nomeArquivo, conteudo) is not null)
            return null;
        return TiposDeArquivo.Detectar(conteudo) switch
        {
            ConteudoDeArquivo.Png => "image/png",
            ConteudoDeArquivo.Jpeg => "image/jpeg",
            _ => MidiaClinica.MimeDe(nomeArquivo)
        };
    }

    // A extensão e o conteúdo são da mesma FAMÍLIA: PDF com PDF, imagem com imagem (o celular que
    // salva JPEG com nome .png não é ameaça), vídeo/áudio com a caixa ISO, MP3 com MP3.
    private static bool Combina(string extensao, ConteudoDeArquivo conteudo) => extensao switch
    {
        ".pdf" => conteudo == ConteudoDeArquivo.Pdf,
        ".jpg" or ".jpeg" or ".png" => conteudo is ConteudoDeArquivo.Jpeg or ConteudoDeArquivo.Png,
        ".mp4" or ".mov" or ".m4a" => conteudo == ConteudoDeArquivo.MidiaIso,
        ".mp3" => conteudo == ConteudoDeArquivo.Mp3,
        _ => false
    };

    private static string Familia(string extensao) => extensao switch
    {
        ".pdf" => "um PDF",
        ".jpg" or ".jpeg" or ".png" => "uma imagem",
        ".mp3" => "um áudio MP3",
        _ => "um vídeo ou áudio"
    };
}
