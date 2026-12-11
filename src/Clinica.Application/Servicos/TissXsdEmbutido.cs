using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Clinica.Application.Servicos;

/// <summary>
/// Os XSD oficiais do TISS 4.01.00, embutidos na DLL (Homologação 11/12/2026, B8).
/// Antes, a validação contra o schema só rodava se alguém tivesse copiado os .xsd para
/// <c>%APPDATA%\ClinicaFaturamento\tiss</c> — no servidor web não havia, e o lote saía com
/// 33 erros de estrutura sem aviso nenhum. Agora todo XML gerado passa pelo schema.
/// </summary>
public static class TissXsdEmbutido
{
    private const string Prefixo = "TissXsd401.";
    private static readonly Lazy<XmlSchemaSet> Schemas = new(Carregar, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Valida o XML contra o tissV4_01_00.xsd. Lista vazia = passa no padrão.</summary>
    public static IReadOnlyList<string> Validar(string xml)
    {
        var problemas = new List<string>();
        try
        {
            var doc = XDocument.Parse(xml);
            doc.Validate(Schemas.Value, (_, e) => problemas.Add(e.Message));
        }
        catch (Exception ex)
        {
            problemas.Add($"XML malformado: {ex.Message}");
        }
        return problemas;
    }

    private static XmlSchemaSet Carregar()
    {
        var resolver = new ResolverDeRecursos();
        var set = new XmlSchemaSet { XmlResolver = resolver };
        using var principal = Abrir("tissV4_01_00.xsd");
        using var leitor = XmlReader.Create(principal, new XmlReaderSettings { XmlResolver = resolver },
            "res:///tissV4_01_00.xsd");
        set.Add(null, leitor);
        set.Compile();
        return set;
    }

    private static Stream Abrir(string arquivo)
        => typeof(TissXsdEmbutido).Assembly.GetManifestResourceStream(Prefixo + arquivo)
           ?? throw new FileNotFoundException($"XSD TISS embutido não encontrado: {arquivo}");

    private sealed class ResolverDeRecursos : XmlResolver
    {
        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
            => new("res:///" + Path.GetFileName(relativeUri ?? string.Empty));

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
            => Abrir(Path.GetFileName(absoluteUri.AbsolutePath));
    }
}
