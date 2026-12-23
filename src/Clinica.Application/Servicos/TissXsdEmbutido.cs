using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Clinica.Application.Servicos;

/// <summary>
/// Os XSD oficiais do TISS (4.01.00 e 4.03.00), embutidos na DLL (Homologação 11/12/2026, B8).
/// Antes, a validação contra o schema só rodava se alguém tivesse copiado os .xsd para
/// <c>%APPDATA%\ClinicaFaturamento\tiss</c> — no servidor web não havia, e o lote saía com
/// 33 erros de estrutura sem aviso nenhum. Agora todo XML gerado passa pelo schema.
/// D55: cada arquivo é conferido na versão que ELE declara (<c>cabecalho › Padrao</c>). O da
/// Saúde Petrobras sai em 4.03.00 e, conferido na 4.01.00, acusava erro num arquivo certo.
/// </summary>
public static class TissXsdEmbutido
{
    private static readonly XNamespace Ans = "http://www.ans.gov.br/padroes/tiss/schemas";

    /// <summary>Um conjunto por versão que o sistema escreve; cada um só carrega quando aparece arquivo dela.</summary>
    private static readonly IReadOnlyDictionary<string, Lazy<XmlSchemaSet>> Schemas =
        OperadorasTiss.VersoesConhecidas.ToDictionary(
            versao => versao,
            versao => new Lazy<XmlSchemaSet>(() => Carregar(versao), LazyThreadSafetyMode.ExecutionAndPublication));

    /// <summary>
    /// A versão em que o arquivo é conferido: a que ele declara. Sem versão, ou com uma que o
    /// sistema não escreve, vale a 4.01.00, e o próprio schema acusa a versão errada.
    /// </summary>
    public static string VersaoDaConferencia(string xml)
    {
        try { return VersaoDaConferencia(XDocument.Parse(xml)); }
        catch (XmlException) { return OperadorasTiss.VersaoPadrao; }
    }

    private static string VersaoDaConferencia(XDocument doc)
    {
        var declarada = doc.Root?.Element(Ans + "cabecalho")?.Element(Ans + "Padrao")?.Value.Trim();
        return declarada is not null && Schemas.ContainsKey(declarada) ? declarada : OperadorasTiss.VersaoPadrao;
    }

    /// <summary>"4.03.00" vira "4.03": como a versão aparece nas frases da tela.</summary>
    public static string VersaoCurta(string versao)
        => versao.EndsWith(".00", StringComparison.Ordinal) ? versao[..^3] : versao;

    /// <summary>O nome do schema das mensagens de uma versão, como a ANS o publica (tissV4_03_00.xsd).</summary>
    public static string ArquivoDaVersao(string versao) => $"tissV{versao.Replace('.', '_')}.xsd";

    /// <summary>Valida o XML contra o XSD da versão que ele declara. Lista vazia = passa no padrão.</summary>
    public static IReadOnlyList<string> Validar(string xml)
    {
        var problemas = new List<string>();
        try
        {
            var doc = XDocument.Parse(xml);
            doc.Validate(Schemas[VersaoDaConferencia(doc)].Value, (_, e) => problemas.Add(e.Message));
        }
        catch (Exception ex)
        {
            problemas.Add($"XML malformado: {ex.Message}");
        }
        return problemas;
    }

    private static XmlSchemaSet Carregar(string versao)
    {
        // "4.03.00" vira "TissXsd403.": o prefixo com que o csproj embute a pasta da versão.
        var prefixo = $"TissXsd{VersaoCurta(versao).Replace(".", string.Empty)}.";
        var arquivo = ArquivoDaVersao(versao);
        var resolver = new ResolverDeRecursos(prefixo);
        var set = new XmlSchemaSet { XmlResolver = resolver };
        using var principal = Abrir(prefixo, arquivo);
        using var leitor = XmlReader.Create(principal, new XmlReaderSettings { XmlResolver = resolver }, "res:///" + arquivo);
        set.Add(null, leitor);
        set.Compile();
        return set;
    }

    private static Stream Abrir(string prefixo, string arquivo)
        => typeof(TissXsdEmbutido).Assembly.GetManifestResourceStream(prefixo + arquivo)
           ?? throw new FileNotFoundException($"XSD TISS embutido não encontrado: {prefixo}{arquivo}");

    private sealed class ResolverDeRecursos(string prefixo) : XmlResolver
    {
        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
            => new("res:///" + Path.GetFileName(relativeUri ?? string.Empty));

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
            => Abrir(prefixo, Path.GetFileName(absoluteUri.AbsolutePath));
    }
}
