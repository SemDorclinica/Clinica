using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Clinica.Atualizacao;

/// <summary>
/// De onde os cinco apps se atualizam (dez/2026, decisão do dono: a conta antiga do GitHub vai ser
/// cortada). A fonte PRINCIPAL é o domínio da clínica, <see cref="Endereco"/>: um bucket do Cloudflare
/// R2, lido como um site estático. O layout é o do <c>vpk upload s3</c>, sem prefixo: tudo na raiz do
/// bucket, um índice por canal (<c>releases.&lt;canal&gt;.json</c>) e, ao lado, os pacotes
/// (<c>&lt;PackId&gt;-&lt;versão&gt;[-&lt;canal&gt;]-full.nupkg</c>, deltas) e os instaladores
/// (<c>&lt;PackId&gt;-&lt;canal&gt;-Setup.exe</c>). Os nomes não colidem entre os apps porque levam o
/// PackId. Detalhes em <c>docs/atualizacoes.md</c>.
///
/// <para><b>A reserva</b> é o GitHub de antes (<see cref="FonteAtualizacaoGithub"/>): vale quando o
/// domínio falha (rede, DNS, 404) ou não tem versão nenhuma do canal. Quando o download de um pacote
/// listado pelo domínio falha, ele é buscado no GitHub (o mesmo arquivo, conferido pelo SHA-256 que o
/// próprio Velopack confere). Nenhum token vai no app: o domínio e a reserva são públicos.</para>
///
/// <para>Com o domínio respondendo, o GitHub NÃO é consultado: a API sem login dá 60 consultas por
/// hora por endereço, e todas as máquinas da clínica saem pelo mesmo. Que o domínio não fique para
/// trás do GitHub é trabalho do <c>release.yml</c>: ele publica no R2 ANTES do GitHub, e falha (em vez
/// de seguir) se o R2 já estiver em uso e o envio não acontecer.</para>
/// </summary>
public sealed class FonteAtualizacao : IUpdateSource
{
    /// <summary>O domínio de atualização da clínica (bucket R2 público, arquivos na raiz).</summary>
    public const string Endereco = "https://atualizacoes.clinicasemdormacae.com.br/";

    private readonly IUpdateSource web;
    private readonly IUpdateSource reserva;
    private IUpdateSource? listou;
    private (string? PacoteId, string Canal, Guid? Preparo, VelopackAsset? Instalada)? consulta;

    public FonteAtualizacao(IFileDownloader? downloader = null)
        : this(new SimpleWebSource(Endereco, downloader), new FonteAtualizacaoGithub(downloader)) { }

    /// <summary>Para os testes: as duas fontes explícitas.</summary>
    public FonteAtualizacao(IUpdateSource web, IUpdateSource reserva)
    {
        this.web = web;
        this.reserva = reserva;
    }

    /// <summary>De onde veio a última lista ("dominio" ou "github"); nulo antes da primeira consulta.</summary>
    public string? Origem => listou is null ? null : ReferenceEquals(listou, web) ? "dominio" : "github";

    public async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel,
        Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
    {
        consulta = (appId, channel, stagingId, latestLocalRelease);
        try
        {
            var feed = await web.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease).ConfigureAwait(false);
            if (feed.Assets.Any(a => appId is null || string.Equals(a.PackageId, appId, StringComparison.OrdinalIgnoreCase)))
            {
                listou = web;
                return feed;
            }
            logger.Warn($"Atualização: o domínio não tem versão do canal {channel}; lendo do GitHub.");
        }
        catch (Exception ex)
        {
            logger.Warn(ex, $"Atualização: o domínio falhou no canal {channel}; lendo do GitHub.");
        }
        listou = reserva;
        return await reserva.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease).ConfigureAwait(false);
    }

    public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile,
        Action<int> progress, CancellationToken cancelToken = default)
    {
        var fonte = listou ?? web;
        try
        {
            await fonte.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken).ConfigureAwait(false);
            return;
        }
        catch (Exception ex) when (ReferenceEquals(fonte, web) && consulta is not null && !cancelToken.IsCancellationRequested)
        {
            logger.Warn(ex, $"Atualização: o domínio falhou ao baixar {releaseEntry.FileName}; tentando o GitHub.");
        }
        // O GitHub entrega o asset do PRÓPRIO feed (ele carrega a release de onde veio): o mesmo
        // arquivo, achado pelo nome. Se o GitHub não o tiver, a falha sobe e a atualização fica
        // para a próxima tentativa — nunca um pacote diferente do que foi listado.
        var (pacote, canal, preparo, instalada) = consulta!.Value;
        var feed = await reserva.GetReleaseFeed(logger, pacote, canal, preparo, instalada).ConfigureAwait(false);
        var igual = feed.Assets.FirstOrDefault(a => a.FileName == releaseEntry.FileName && a.SHA256 == releaseEntry.SHA256)
            ?? throw new InvalidOperationException($"O pacote {releaseEntry.FileName} não está na reserva do GitHub.");
        await reserva.DownloadReleaseEntry(logger, igual, localFile, progress, cancelToken).ConfigureAwait(false);
    }
}
