using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// A GUARDA do centro de comando (dez/2026): o pedido do dono foi "NÃO PODEMOS AFETAR OS OUTROS
/// MÓDULOS". Este teste refaz, sobre a árvore testada, a impressão digital de cada pasta de
/// <c>src/</c>, <c>tests/</c> e <c>.github/</c> — Recepção, Consultório, Financeiro, Faturamento,
/// os componentes compartilhados, a Application, os workflows — e compara com a da main
/// (<c>guarda-base.txt</c>, gravada por <c>tools/guarda-centro-de-comando.py</c>). Fora da conta só
/// ficam as pastas próprias do centro e os arquivos de <c>guarda-permitidos.txt</c>, cada um com a
/// justificativa.
///
/// Só vale no branch do centro (<c>GITHUB_HEAD_REF</c> = gerente/centro-de-comando…, ou
/// <c>CLINICA_GUARDA_CENTRO=1</c> localmente): depois do merge a main muda de propósito e a guarda
/// não tem o que guardar. Reprovou porque OUTRO PR entrou na main? Traga a main para o branch e
/// rode <c>python3 tools/guarda-centro-de-comando.py</c> — a base tem de ser a main de agora.
/// </summary>
public class GuardaDoCentroDeComandoTests
{
    private static readonly string[] Raizes = ["src/", "tests/", ".github/"];
    private static readonly HashSet<string> Fora = ["bin", "obj", "TestResults", "node_modules", ".vs"];

    private static bool Ativa()
        => (Environment.GetEnvironmentVariable("GITHUB_HEAD_REF") ?? "").StartsWith("gerente/centro-de-comando", StringComparison.Ordinal)
           || Environment.GetEnvironmentVariable("CLINICA_GUARDA_CENTRO") == "1";

    [Fact]
    public void Nenhum_outro_modulo_mudou_em_relacao_a_main()
    {
        if (!Ativa()) return;
        var raiz = Raiz();
        var (pastas, arquivos) = Permitidos(raiz);
        var esperado = LerBase(raiz);
        var atual = Resumir(Disco(raiz, pastas, arquivos));

        var mudou = esperado.Keys.Union(atual.Keys)
            .Where(g => !esperado.TryGetValue(g, out var e) || !atual.TryGetValue(g, out var a) || e != a)
            .OrderBy(g => g, StringComparer.Ordinal)
            .ToList();

        mudou.Should().BeEmpty(
            "o PR do centro de comando só mexe nas pastas próprias e na lista justificada (guarda-permitidos.txt). " +
            "Confira com `git diff --stat origin/main -- <pasta>`; se a main andou, traga-a e rode tools/guarda-centro-de-comando.py");
    }

    [Fact]
    public void A_conta_enxerga_arquivo_mudado_e_arquivo_novo()
    {
        // A guarda nasce provada: a mesma conta, sobre uma árvore inventada, muda quando um byte muda.
        var antes = Resumir([("src/Clinica.Modulo.Recepcao/A.cs", Hash("x\r\n"u8.ToArray()))]);
        var crlf = Resumir([("src/Clinica.Modulo.Recepcao/A.cs", Hash("x\n"u8.ToArray()))]);
        var mudado = Resumir([("src/Clinica.Modulo.Recepcao/A.cs", Hash("y\n"u8.ToArray()))]);
        var novo = Resumir([("src/Clinica.Modulo.Recepcao/A.cs", Hash("x\n"u8.ToArray())), ("src/Clinica.Modulo.Recepcao/B.cs", Hash([]))]);

        crlf.Should().Equal(antes, "o CRLF do checkout do Windows não é mudança");
        mudado.Should().NotEqual(antes);
        novo.Should().NotEqual(antes);
    }

    [Fact]
    public void Toda_excecao_da_guarda_tem_justificativa_e_existe()
    {
        var raiz = Raiz();
        foreach (var linha in File.ReadAllLines(Path.Combine(raiz, "tests/Clinica.Tests/CentroDeComando/guarda-permitidos.txt")))
        {
            if (string.IsNullOrWhiteSpace(linha) || linha.TrimStart().StartsWith('#')) continue;
            var partes = linha.Split('|', 2);
            partes.Should().HaveCount(2, $"a linha '{linha}' precisa de justificativa");
            partes[1].Trim().Should().NotBeEmpty($"a linha '{linha}' precisa de justificativa");
            var caminho = partes[0].Trim();
            caminho.Should().MatchRegex("^(src|tests|\\.github)/", "a guarda só cobre src/, tests/ e .github/");
            if (!caminho.EndsWith('/'))
                File.Exists(Path.Combine(raiz, caminho)).Should().BeTrue($"'{caminho}' não existe — tire-o da lista");
        }
    }

    // ===== a conta (a mesma de tools/guarda-centro-de-comando.py) =====

    private static (List<string> Pastas, HashSet<string> Arquivos) Permitidos(string raiz)
    {
        var pastas = new List<string>();
        var arquivos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var linha in File.ReadAllLines(Path.Combine(raiz, "tests/Clinica.Tests/CentroDeComando/guarda-permitidos.txt")))
        {
            if (string.IsNullOrWhiteSpace(linha) || linha.TrimStart().StartsWith('#')) continue;
            var caminho = linha.Split('|', 2)[0].Trim();
            if (caminho.EndsWith('/')) pastas.Add(caminho); else arquivos.Add(caminho);
        }
        return (pastas, arquivos);
    }

    private static Dictionary<string, string> LerBase(string raiz)
        => File.ReadAllLines(Path.Combine(raiz, "tests/Clinica.Tests/CentroDeComando/guarda-base.txt"))
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#'))
            .Select(l => l.Split('\t'))
            .ToDictionary(p => p[0], p => $"{p[1]} {p[2]}", StringComparer.Ordinal);

    private static IEnumerable<(string Caminho, string Hash)> Disco(string raiz, List<string> pastas, HashSet<string> arquivos)
    {
        foreach (var r in Raizes)
        {
            var dir = Path.Combine(raiz, r);
            if (!Directory.Exists(dir)) continue;
            foreach (var cheio in Arquivos(dir))
            {
                var caminho = Path.GetRelativePath(raiz, cheio).Replace(Path.DirectorySeparatorChar, '/');
                if (arquivos.Contains(caminho) || pastas.Any(p => caminho.StartsWith(p, StringComparison.Ordinal))) continue;
                yield return (caminho, Hash(File.ReadAllBytes(cheio)));
            }
        }
    }

    private static IEnumerable<string> Arquivos(string dir)
    {
        foreach (var f in Directory.EnumerateFiles(dir))
            if (!new FileInfo(f).Attributes.HasFlag(FileAttributes.ReparsePoint)) yield return f;
        foreach (var d in Directory.EnumerateDirectories(dir))
        {
            if (Fora.Contains(Path.GetFileName(d)) || new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var f in Arquivos(d)) yield return f;
        }
    }

    private static string Hash(byte[] dados)
        => Convert.ToHexString(SHA256.HashData(dados.Where(b => b != (byte)'\r').ToArray())).ToLowerInvariant();

    private static string Grupo(string caminho)
    {
        var partes = caminho.Split('/');
        return partes.Length > 3 ? string.Join('/', partes[..3]) : string.Join('/', partes[..^1]);
    }

    private static Dictionary<string, string> Resumir(IEnumerable<(string Caminho, string Hash)> itens)
        => itens.GroupBy(i => Grupo(i.Caminho), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g =>
            {
                var texto = string.Concat(g.OrderBy(i => i.Caminho, StringComparer.Ordinal).Select(i => $"{i.Caminho}\0{i.Hash}\n"));
                return $"{g.Count()} {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto))).ToLowerInvariant()}";
            }, StringComparer.Ordinal);

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
