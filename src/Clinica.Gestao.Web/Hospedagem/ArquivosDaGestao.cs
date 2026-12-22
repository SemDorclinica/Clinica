using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>
/// Os arquivos de estilo e de script da gestão (D73, #248). Cada carga pedia mais de cem arquivos, todos
/// com <c>no-store</c> e todos pela porta da sessão (uma ida ao banco cada um): bastava um <c>@import</c>
/// falhar para a tela abrir com a moldura sem estilo até recarregar. Agora o <c>clinica.css</c> chega
/// inteiro num pedido só e a página pede cada arquivo pelo endereço com a versão do conteúdo
/// (<c>?v=…</c>), que o navegador guarda. Mudou o arquivo, muda o endereço. A porta continua na frente, e
/// a página e tudo que tem dado de paciente continuam <c>no-store</c>.
/// </summary>
public sealed partial class ArquivosDaGestao
{
    public const string FolhaDeEstilo = "css/clinica.css";
    public const string ScriptDoBlazor = "_framework/blazor.web.js";

    /// <summary><c>private</c>: guarda o navegador de quem entrou, nunca o Cloudflare no meio do caminho.</summary>
    public const string CacheDoVersionado = "private, max-age=31536000, immutable";

    private readonly ConcurrentDictionary<string, (DateTimeOffset Mudou, long Tamanho, string Versao)> _versoes = new(StringComparer.Ordinal);

    // O script do Blazor não é arquivo nosso: vem de dentro do ASP.NET, e só muda quando o ASP.NET muda.
    private static readonly string VersaoDoBlazor = Resumo(Encoding.UTF8.GetBytes(
        typeof(RazorComponentsEndpointRouteBuilderExtensions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion));

    public ArquivosDaGestao(IFileProvider telas, IFileProvider daGestao)
    {
        Telas = new FolhaUnica(telas);
        Todos = new CompositeFileProvider(Telas, daGestao);
    }

    /// <summary>Os ativos embutidos das telas, com o <c>clinica.css</c> já inteiro.</summary>
    public IFileProvider Telas { get; }

    private IFileProvider Todos { get; }

    /// <summary>O endereço que a página usa: o caminho com a versão. Sem o arquivo, o caminho puro (404, como antes).</summary>
    public string Endereco(string caminho) => Versao(caminho) is { } v ? $"{caminho}?v={v}" : caminho;

    /// <summary>
    /// O pedido traz a versão DESTE processo? Só ele pode ser guardado: a aba aberta antes da publicação pede a
    /// versão antiga e recebe o arquivo novo, que não pode ficar guardado sob o endereço velho.
    /// </summary>
    public bool Versionado(HttpRequest pedido) =>
        (HttpMethods.IsGet(pedido.Method) || HttpMethods.IsHead(pedido.Method))
        && pedido.Query["v"] is [{ Length: > 0 } v]
        && Versao((pedido.Path.Value ?? "").TrimStart('/')) == v;

    private string? Versao(string caminho)
    {
        if (caminho == ScriptDoBlazor) return VersaoDoBlazor;
        var arquivo = Todos.GetFileInfo(caminho);
        if (!arquivo.Exists || arquivo.IsDirectory) return null;
        // Mudou no disco com o processo no ar (desenvolvimento): a versão acompanha, sem reiniciar.
        if (_versoes.TryGetValue(caminho, out var lida) && lida.Mudou == arquivo.LastModified && lida.Tamanho == arquivo.Length) return lida.Versao;
        using var s = arquivo.CreateReadStream();
        using var m = new MemoryStream();
        s.CopyTo(m);
        var versao = Resumo(m.ToArray());
        _versoes[caminho] = (arquivo.LastModified, arquivo.Length, versao);
        return versao;
    }

    private static string Resumo(byte[] conteudo) => Convert.ToHexString(SHA256.HashData(conteudo))[..16].ToLowerInvariant();

    /// <summary>
    /// Entrega o <c>clinica.css</c> com cada <c>@import</c> trocado pelo conteúdo do arquivo, na mesma ordem (a
    /// ordem decide quem vence no CSS). Os apps do computador seguem lendo os arquivos separados, de dentro da DLL.
    /// </summary>
    private sealed partial class FolhaUnica(IFileProvider origem) : IFileProvider
    {
        private readonly Lazy<IFileInfo> _folha = new(() => Juntar(origem));

        public IFileInfo GetFileInfo(string subpath) =>
            subpath.TrimStart('/') == FolhaDeEstilo ? _folha.Value : origem.GetFileInfo(subpath);
        public IDirectoryContents GetDirectoryContents(string subpath) => origem.GetDirectoryContents(subpath);
        public IChangeToken Watch(string filter) => origem.Watch(filter);

        private static IFileInfo Juntar(IFileProvider origem)
        {
            var folha = origem.GetFileInfo(FolhaDeEstilo);
            var junta = Import().Replace(Ler(folha), m =>
            {
                // "telas/x.css" e "../tokens/x.css", a partir de css/. Arquivo que falta para o serviço na subida,
                // antes de atender: melhor que uma tela sem estilo.
                var caminho = new Uri(new Uri("http://ativos/" + FolhaDeEstilo), m.Groups[1].Value).AbsolutePath;
                var parte = origem.GetFileInfo(caminho);
                if (!parte.Exists) throw new FileNotFoundException($"O clinica.css importa {m.Groups[1].Value}, que não está nos ativos das telas.");
                return Ler(parte) + "\n";
            });
            // Um @import que sobrou (escrito de outro jeito, ou dentro de um dos arquivos) o navegador ignora calado.
            if (Sobrou().Match(junta) is { Success: true } sobra)
                throw new InvalidOperationException($"O clinica.css ficou com um @import que a folha única não junta: {sobra.Value.Trim()}");
            return new EmMemoria(folha.Name, Encoding.UTF8.GetBytes(junta), folha.LastModified);
        }

        private static string Ler(IFileInfo arquivo)
        {
            using var leitor = new StreamReader(arquivo.CreateReadStream(), Encoding.UTF8);
            return leitor.ReadToEnd();
        }

        [GeneratedRegex("""^@import url\("([^"]+)"\);[ \t]*""", RegexOptions.Multiline)]
        private static partial Regex Import();

        [GeneratedRegex("""^[ \t]*@import[^\n]*""", RegexOptions.Multiline)]
        private static partial Regex Sobrou();
    }

    private sealed class EmMemoria(string nome, byte[] conteudo, DateTimeOffset mudou) : IFileInfo
    {
        public bool Exists => true;
        public long Length => conteudo.Length;
        public string? PhysicalPath => null;
        public string Name => nome;
        public DateTimeOffset LastModified => mudou;
        public bool IsDirectory => false;
        public Stream CreateReadStream() => new MemoryStream(conteudo, writable: false);
    }
}
