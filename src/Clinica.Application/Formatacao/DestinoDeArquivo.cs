namespace Clinica.Application.Formatacao;

/// <summary>
/// ONDE UM ARQUIVO FOI PARAR, como o hospedeiro da tela responde. No aplicativo é um caminho do disco; na web
/// gravar é BAIXAR, e o destino é "download:&lt;nome&gt;". A marca é um recado entre a tela e o hospedeiro: quem
/// escreve uma frase para a pessoa usa <see cref="NaTela"/> (D37, D269 e D278).
/// </summary>
public static class DestinoDeArquivo
{
    public const string MarcaDeDownload = "download:";

    public static bool EhDownload(string destino) => destino.StartsWith(MarcaDeDownload, StringComparison.Ordinal);

    /// <summary>O caminho no aplicativo; na web, só o nome do arquivo que baixou.</summary>
    public static string NaTela(string destino) => EhDownload(destino) ? destino[MarcaDeDownload.Length..] : destino;
}
