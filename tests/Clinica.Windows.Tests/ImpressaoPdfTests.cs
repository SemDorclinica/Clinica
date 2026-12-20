using System.IO;
using Clinica.Desktop.Shell.Componentes;
using Xunit;

namespace Clinica.Windows.Tests;

/// <summary>
/// O "Abrir" do app instalado (D186, dez/2026): grava o arquivo e só o entrega ao Windows quando é
/// para LER. Um .exe que chegou pela ficha, pelo chat ou pelo WhatsApp fica salvo, e a frase diz
/// onde — nunca roda. O Windows é trocado por um registro de quem teria sido aberto.
/// </summary>
public sealed class ImpressaoPdfTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("clinica-abrir-").FullName;
    private readonly List<string> _abertos = [];

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    [Theory]
    [InlineData("programa.exe")]
    [InlineData("exame.pdf.exe")]
    [InlineData("atalho.lnk")]
    [InlineData("script.bat")]
    [InlineData("pagina.html")]
    public async Task Executavel_e_SALVO_mas_nunca_aberto_e_a_frase_diz_onde(string nome)
    {
        var caminho = Path.Combine(_pasta, nome);
        var conteudo = new byte[] { 0x4D, 0x5A, 0x90, 0x00 }; // "MZ": executável fictício

        var erro = await ImpressaoPdf.GravarEAbrirAsync(conteudo, caminho, _abertos.Add);

        Assert.Empty(_abertos);
        Assert.Equal(conteudo, await File.ReadAllBytesAsync(caminho));
        Assert.NotNull(erro);
        Assert.Contains(caminho, erro);
        Assert.Contains("não foi aberto", erro);
    }

    [Theory]
    [InlineData("exame.pdf")]
    [InlineData("foto.PNG")]
    [InlineData("guias.csv")]
    public async Task PDF_imagem_e_exportacao_do_sistema_sao_abertos(string nome)
    {
        var caminho = Path.Combine(_pasta, nome);

        var erro = await ImpressaoPdf.GravarEAbrirAsync("%PDF-1.4"u8.ToArray(), caminho, _abertos.Add);

        Assert.Null(erro);
        Assert.Equal(new[] { caminho }, _abertos);
        Assert.True(File.Exists(caminho));
    }

    [Fact]
    public async Task Leitor_que_falha_diz_que_o_arquivo_esta_salvo()
    {
        var caminho = Path.Combine(_pasta, "exame.pdf");

        var erro = await ImpressaoPdf.GravarEAbrirAsync("%PDF-1.4"u8.ToArray(), caminho,
            _ => throw new InvalidOperationException("sem leitor de PDF"));

        Assert.Equal($"O arquivo foi salvo em {caminho}, mas não foi possível abri-lo.", erro);
        Assert.True(File.Exists(caminho));
    }
}
