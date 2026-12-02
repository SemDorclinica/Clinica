using System.Net;
using System.Text;
using System.Text.Json;
using Clinica.Atualizacao;
using Velopack.Logging;
using Velopack.Sources;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Dez/2026: os apps leem do domínio da clínica (R2) e só caem no GitHub de antes quando o domínio
/// falha ou não tem o canal (<see cref="FonteAtualizacao"/>). Rede falsa: nada sai da máquina.
/// </summary>
public class FonteAtualizacaoDominioTests
{
    private const string Dominio = "https://atualizacoes.clinicasemdormacae.com.br/";

    private static string Feed(string pacote, string versao, string canal) => JsonSerializer.Serialize(new
    {
        Assets = new[] { new { PackageId = pacote, Version = versao, Type = "Full",
            FileName = $"{pacote}-{versao}-{canal}-full.nupkg", SHA256 = new string('b', 64), SHA1 = new string('b', 40), Size = 10L } }
    });

    private static object Release(string tag, string canal) => new
    {
        tag_name = tag, name = tag, draft = false, prerelease = false, published_at = "2026-12-02T19:00:00Z",
        assets = new object[]
        {
            new { name = $"releases.{canal}.json", browser_download_url = $"https://github.test/{tag}/releases.{canal}.json" },
            new { name = $"Clinica.Recepcao-{tag.Split("-v")[1]}-{canal}-full.nupkg", browser_download_url = $"https://github.test/{tag}/pacote.nupkg" },
        }
    };

    /// <summary>O domínio responde com <paramref name="dominio"/> (nulo = 404; "rede" = sem rede); o GitHub, com a recepção 1.2.115.</summary>
    private sealed class Rede(string? dominio, bool pacoteNoDominio = true) : IFileDownloader
    {
        public List<string> Consultados { get; } = [];
        public List<string> Baixados { get; } = [];

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30)
        {
            Consultados.Add(url);
            if (url.StartsWith(Dominio))
            {
                Assert.StartsWith(Dominio + "releases.recepcao.json", url); // arquivos na raiz, um índice por canal
                if (dominio == "rede") throw new HttpRequestException("Sem rede");
                if (dominio is null) throw new HttpRequestException("Not Found", null, HttpStatusCode.NotFound);
                return Task.FromResult(dominio);
            }
            if (url.Contains("/repos/lucaszaous-creator/clinica-atualizacoes/"))
                return Task.FromResult(JsonSerializer.Serialize(new[] { Release("recepcao-v1.2.115", "recepcao") }));
            throw new HttpRequestException("Not Found", null, HttpStatusCode.NotFound);
        }

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30)
        {
            Consultados.Add(url);
            if (url.StartsWith(Dominio)) return DownloadString(url, headers, timeout).ContinueWith(t => Encoding.UTF8.GetBytes(t.Result));
            Assert.StartsWith("https://github.test/", url);
            return Task.FromResult(Encoding.UTF8.GetBytes(Feed("Clinica.Recepcao", "1.2.115", "recepcao")));
        }

        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers = null,
            double timeout = 30, CancellationToken cancelToken = default)
        {
            if (url.StartsWith(Dominio) && !pacoteNoDominio) throw new HttpRequestException("Not Found", null, HttpStatusCode.NotFound);
            Baixados.Add(url);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Com_o_dominio_respondendo_o_GitHub_nem_e_consultado()
    {
        var rede = new Rede(Feed("Clinica.Recepcao", "1.2.116", "recepcao"));
        var fonte = new FonteAtualizacao(rede);
        var feed = await fonte.GetReleaseFeed(new NullVelopackLogger(), "Clinica.Recepcao", "recepcao");
        Assert.Equal("1.2.116", Assert.Single(feed.Assets).Version.ToString());
        Assert.Equal("dominio", fonte.Origem);
        Assert.All(rede.Consultados, u => Assert.StartsWith(Dominio, u));

        await fonte.DownloadReleaseEntry(new NullVelopackLogger(), feed.Assets[0], Path.GetTempFileName(), _ => { });
        Assert.Equal(Dominio + "Clinica.Recepcao-1.2.116-recepcao-full.nupkg", Assert.Single(rede.Baixados));
    }

    [Theory]
    [InlineData(null)]   // 404: o bucket ainda não tem o canal
    [InlineData("rede")] // domínio fora do ar / sem DNS
    public async Task Dominio_que_falha_cai_no_GitHub_de_antes(string? dominio)
    {
        var rede = new Rede(dominio);
        var fonte = new FonteAtualizacao(rede);
        var feed = await fonte.GetReleaseFeed(new NullVelopackLogger(), "Clinica.Recepcao", "recepcao");
        Assert.Equal("1.2.115", Assert.Single(feed.Assets).Version.ToString());
        Assert.Equal("github", fonte.Origem);
        Assert.Contains(rede.Consultados, u => u.Contains("/repos/lucaszaous-creator/clinica-atualizacoes/"));

        await fonte.DownloadReleaseEntry(new NullVelopackLogger(), feed.Assets[0], Path.GetTempFileName(), _ => { });
        Assert.Equal("https://github.test/recepcao-v1.2.115/pacote.nupkg", Assert.Single(rede.Baixados));
    }

    [Fact]
    public async Task Indice_do_dominio_sem_versao_do_app_cai_no_GitHub()
    {
        var rede = new Rede("""{"Assets":[]}""");
        var fonte = new FonteAtualizacao(rede);
        var feed = await fonte.GetReleaseFeed(new NullVelopackLogger(), "Clinica.Recepcao", "recepcao");
        Assert.Equal("1.2.115", Assert.Single(feed.Assets).Version.ToString());
        Assert.Equal("github", fonte.Origem);
    }

    [Fact]
    public async Task Pacote_que_falta_no_dominio_vem_do_GitHub_so_se_for_o_mesmo_arquivo()
    {
        // O mesmo pacote (nome e SHA-256) nos dois lugares: o download falha no domínio e sai do GitHub.
        var rede = new Rede(Feed("Clinica.Recepcao", "1.2.115", "recepcao"), pacoteNoDominio: false);
        var fonte = new FonteAtualizacao(rede);
        var feed = await fonte.GetReleaseFeed(new NullVelopackLogger(), "Clinica.Recepcao", "recepcao");
        await fonte.DownloadReleaseEntry(new NullVelopackLogger(), feed.Assets[0], Path.GetTempFileName(), _ => { });
        Assert.Equal("https://github.test/recepcao-v1.2.115/pacote.nupkg", Assert.Single(rede.Baixados));

        // Versão que o GitHub não tem: a falha sobe (fica para a próxima tentativa), nunca outro pacote.
        var outra = new Rede(Feed("Clinica.Recepcao", "1.2.116", "recepcao"), pacoteNoDominio: false);
        var fonte2 = new FonteAtualizacao(outra);
        var feed2 = await fonte2.GetReleaseFeed(new NullVelopackLogger(), "Clinica.Recepcao", "recepcao");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fonte2.DownloadReleaseEntry(new NullVelopackLogger(), feed2.Assets[0], Path.GetTempFileName(), _ => { }));
        Assert.Empty(outra.Baixados);
    }

    [Fact]
    public void Endereco_e_o_dominio_da_clinica_com_barra_final()
    {
        Assert.Equal(Dominio, FonteAtualizacao.Endereco);
    }
}
