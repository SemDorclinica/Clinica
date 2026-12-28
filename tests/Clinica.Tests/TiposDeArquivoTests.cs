using Clinica.Domain.Regras;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A lista FECHADA de tipos de arquivo (D186, dez/2026): um .exe anexado à ficha rodava no posto de
/// quem clicasse em "Abrir". A regra confere o nome e o conteúdo; estes testes são a prova negativa
/// (o que é recusado) e a positiva (o PDF e a foto de verdade passam).
/// </summary>
public class TiposDeArquivoTests
{
    private static readonly TiposAceitos Documentos = TiposDeArquivo.Documentos;

    [Fact]
    public void A_assinatura_diz_o_que_o_conteudo_e()
    {
        TiposDeArquivo.Detectar(ArquivosDeTeste.Pdf()).Should().Be(ConteudoDeArquivo.Pdf);
        TiposDeArquivo.Detectar(ArquivosDeTeste.Png()).Should().Be(ConteudoDeArquivo.Png);
        TiposDeArquivo.Detectar(ArquivosDeTeste.Jpeg()).Should().Be(ConteudoDeArquivo.Jpeg);
        TiposDeArquivo.Detectar(ArquivosDeTeste.Mp4()).Should().Be(ConteudoDeArquivo.MidiaIso);
        TiposDeArquivo.Detectar("ID3\u0004"u8).Should().Be(ConteudoDeArquivo.Mp3);
        TiposDeArquivo.Detectar(ArquivosDeTeste.Exe()).Should().Be(ConteudoDeArquivo.Desconhecido);
        TiposDeArquivo.Detectar([]).Should().Be(ConteudoDeArquivo.Desconhecido);
        TiposDeArquivo.Detectar("%PD"u8).Should().Be(ConteudoDeArquivo.Desconhecido, "três bytes não são assinatura de PDF");
    }

    [Theory]
    [InlineData("programa.exe")]
    [InlineData("exame.pdf.exe")]
    [InlineData("EXAME.PDF.EXE")]
    [InlineData("atalho.lnk")]
    [InlineData("pagina.html")]
    [InlineData("desenho.svg")]
    [InlineData("carta.docx")]
    [InlineData("sem-extensao")]
    [InlineData("exame.pdf.")]
    public void Extensao_fora_da_lista_e_RECUSADA_pelo_nome(string nome)
    {
        // O conteúdo é um PDF de verdade: o que derruba é o NOME, que decide o programa no Windows.
        var recusa = Documentos.Recusa(nome, ArquivosDeTeste.Pdf());

        recusa.Should().NotBeNull();
        recusa.Should().Contain("só valem PDF, JPG ou PNG");
        Assert.Throws<InvalidOperationException>(() => Documentos.Exigir(nome, ArquivosDeTeste.Pdf()));
        Documentos.Mime(nome, ArquivosDeTeste.Pdf()).Should().BeNull();
    }

    [Fact]
    public void PDF_com_conteudo_de_executavel_e_RECUSADO_pela_assinatura()
    {
        var recusa = Documentos.Recusa("exame.pdf", ArquivosDeTeste.Exe());

        recusa.Should().Contain("termina em .pdf").And.Contain("não é de um PDF");
        Documentos.MotivoCurto("exame.pdf", ArquivosDeTeste.Exe()).Should().Contain("não é de um PDF");
        Documentos.Recusa("foto.png", ArquivosDeTeste.Exe()).Should().Contain("não é de uma imagem");
        Documentos.Recusa("foto.jpg", ArquivosDeTeste.Pdf()).Should().NotBeNull("PDF com nome de foto também não combina");
    }

    [Fact]
    public void PDF_PNG_e_JPG_validos_PASSAM_e_o_MIME_sai_do_conteudo()
    {
        Documentos.Recusa("exame.pdf", ArquivosDeTeste.Pdf()).Should().BeNull();
        Documentos.Recusa("Exame.PDF", ArquivosDeTeste.Pdf()).Should().BeNull("maiúscula não muda o tipo");
        Documentos.Recusa("foto.png", ArquivosDeTeste.Png()).Should().BeNull();
        Documentos.Recusa("foto.jpeg", ArquivosDeTeste.Jpeg()).Should().BeNull();
        Documentos.Recusa("foto.png", ArquivosDeTeste.Jpeg()).Should().BeNull(
            "o celular que salva JPEG com nome .png não é ameaça: imagem é imagem");

        Documentos.Mime("exame.pdf", ArquivosDeTeste.Pdf()).Should().Be("application/pdf");
        Documentos.Mime("foto.png", ArquivosDeTeste.Png()).Should().Be("image/png");
        Documentos.Mime("foto.png", ArquivosDeTeste.Jpeg()).Should().Be("image/jpeg", "o MIME sai do conteúdo, não do nome");
    }

    [Fact]
    public void Nome_e_conteudo_vazios_ficam_com_a_frase_de_cada_servico()
    {
        Documentos.Recusa("  ", ArquivosDeTeste.Exe()).Should().BeNull();
        Documentos.Recusa("x.exe", []).Should().BeNull();
    }

    [Fact]
    public void A_sessao_aceita_tambem_o_video_e_o_audio_mas_nao_o_executavel()
    {
        var sessao = TiposDeArquivo.DocumentosEMidia;

        sessao.Recusa("marcha.mp4", ArquivosDeTeste.Mp4()).Should().BeNull();
        sessao.Recusa("ausculta.m4a", ArquivosDeTeste.Mp4()).Should().BeNull();
        sessao.Recusa("ausculta.mp3", "ID3\u0004\0\0"u8).Should().BeNull();
        sessao.Recusa("laudo.pdf", ArquivosDeTeste.Pdf()).Should().BeNull();
        sessao.Recusa("marcha.mp4", ArquivosDeTeste.Exe()).Should().Contain("não é de um vídeo ou áudio");
        sessao.Recusa("marcha.mp4.exe", ArquivosDeTeste.Mp4()).Should().NotBeNull();
        Documentos.Recusa("marcha.mp4", ArquivosDeTeste.Mp4()).Should().NotBeNull("a ficha é só documento");
    }

    [Fact]
    public void A_frase_e_o_filtro_da_tela_saem_da_mesma_lista_e_sem_Todos_os_arquivos()
    {
        Documentos.Frase.Should().Be("Tipos aceitos: PDF, JPG ou PNG.");
        Documentos.Filtro.Should().Be("PDF, JPG ou PNG (*.pdf;*.jpg;*.jpeg;*.png)|*.pdf;*.jpg;*.jpeg;*.png");
        TiposDeArquivo.DocumentosEMidia.Filtro.Should().NotContain("*.*");
        Documentos.Filtro.Should().NotContain("*.*");
    }

    [Theory]
    [InlineData(@"C:\Users\recepcao\Downloads\exame.pdf", true)]
    [InlineData("foto.PNG", true)]
    [InlineData("foto.jpg", true)]
    [InlineData("marcha.mp4", true)]
    [InlineData("guias.csv", true)]
    [InlineData("pendencias.xlsx", true)]
    [InlineData("lote-tiss.xml", true)]
    [InlineData("programa.exe", false)]
    [InlineData("exame.pdf.exe", false)]
    [InlineData("exame.pdf.", false)]
    [InlineData("atalho.lnk", false)]
    [InlineData("script.bat", false)]
    [InlineData("script.ps1", false)]
    [InlineData("pagina.html", false)]
    [InlineData("desenho.svg", false)]
    [InlineData("planilha.xlsm", false)]
    [InlineData("carta.docm", false)]
    [InlineData("sem-extensao", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void O_app_so_abre_sozinho_o_que_e_para_ler(string? caminho, bool abre)
        => TiposDeArquivo.AbreNoLeitor(caminho).Should().Be(abre);
}
