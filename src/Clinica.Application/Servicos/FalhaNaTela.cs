namespace Clinica.Application.Servicos;

/// <summary>
/// A falha como FRASE para quem atende (homologação de dez/2026, item D10 do financeiro): a tela
/// escrevia "Não foi possível ler o arquivo: {ex.Message}", e quando a exceção era técnica (banco,
/// rede, navegador, defeito) a pessoa no balcão lia inglês de biblioteca.
/// <list type="bullet">
/// <item><b>Recusa de regra</b> (o que os serviços da casa lançam com frase em português) passa
/// como está — é ela que diz o que corrigir. <see cref="ArgumentException"/> perde o
/// "(Parameter 'x')" que o .NET acrescenta.</item>
/// <item><b>Falha técnica</b> vira <see cref="Tecnica"/>. O texto cru continua no
/// <c>Diagnostico</c>, que a tela já registra antes de avisar.</item>
/// </list>
/// Técnica é o TIPO (rede, tempo, disco, defeito, cancelamento) ou a ORIGEM: exceção lançada fora
/// do código da casa (EF, Npgsql, JSInterop, a própria BCL) não fala com quem atende, mesmo
/// quando é um <see cref="InvalidOperationException"/>.
/// </summary>
public static class FalhaNaTela
{
    public const string Tecnica = "O sistema não respondeu como devia. Tente de novo; se repetir, avise o suporte.";

    /// <summary>Arquivo ou texto que a biblioteca não conseguiu ler (XML, JSON, codificação): o problema é o conteúdo, não o sistema.</summary>
    public const string FormatoInvalido = "O conteúdo não está no formato esperado. Confira se é o arquivo certo.";

    /// <summary>Certificado que não abriu (senha errada, arquivo que não é .pfx).</summary>
    public const string CertificadoInvalido = "O certificado não abriu. Confira o arquivo e a senha.";

    public static string Frase(Exception ex)
    {
        if (ex is AggregateException { InnerExceptions.Count: 1 } agregada) ex = agregada.InnerExceptions[0];
        if (!DaCasa(ex))
        {
            if (ex is System.Xml.XmlException or FormatException or System.Text.DecoderFallbackException
                or System.Text.Json.JsonException or InvalidDataException)
                return FormatoInvalido;
            if (ex is System.Security.Cryptography.CryptographicException) return CertificadoInvalido;
        }
        if (EhTecnica(ex) || string.IsNullOrWhiteSpace(ex.Message)) return Tecnica;
        var texto = ex is ArgumentException { ParamName: { } nome }
            ? ex.Message.Replace($" (Parameter '{nome}')", string.Empty, StringComparison.Ordinal)
            : ex.Message;
        return texto.Trim();
    }

    private static bool EhTecnica(Exception ex)
    {
        if (ex is OperationCanceledException or TimeoutException or IOException or System.Net.Http.HttpRequestException
            or System.Net.Sockets.SocketException or NullReferenceException or ObjectDisposedException
            or ArgumentNullException or IndexOutOfRangeException or KeyNotFoundException or InvalidCastException
            or NotImplementedException or AggregateException or OutOfMemoryException)
            return true;

        var tipo = ex.GetType().FullName ?? string.Empty;
        if (tipo.StartsWith("Microsoft.", StringComparison.Ordinal) || tipo.StartsWith("Npgsql", StringComparison.Ordinal)
            || tipo.StartsWith("System.Data", StringComparison.Ordinal) || tipo.StartsWith("System.Net", StringComparison.Ordinal)
            || tipo.StartsWith("System.Text.Json", StringComparison.Ordinal))
            return true;

        // Lançada pela biblioteca (o EF lança InvalidOperationException em inglês). Sem origem (não
        // foi lançada, ou foi montada à mão) vale o tipo: a recusa da casa é a regra.
        return !DaCasa(ex);
    }

    private static bool DaCasa(Exception ex)
        => string.IsNullOrEmpty(ex.Source) || ex.Source.StartsWith("Clinica", StringComparison.Ordinal);
}
