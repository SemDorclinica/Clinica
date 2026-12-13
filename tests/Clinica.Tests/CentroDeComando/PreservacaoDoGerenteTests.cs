using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Clinica.Domain.Entities;
using FluentAssertions;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Preservação do Gerente Geral durante a reformulação do Centro de comando (dez/2026).
/// A base, <c>preservacao-do-gerente.json</c>, foi tirada da main bbdadee: o catálogo da gestão
/// (que o <c>tools/gerar-catalogo-gestao-web.py</c> gera das declarações dos módulos e o
/// <c>verificar-suite</c> confere), os comandos do §5 do inventário (gerente-1312/inventario.md)
/// e as permissões padrão de cada perfil.
///
/// Reprova se alguma chave, aba, item de barra, comando ou permissão SUMIR, ou se o acesso for
/// AMPLIADO (requisito retirado, alternativa nova, exclusividade removida, rota oculta exposta,
/// perfil com bit novo). Chave nova pode entrar. Mudança aprovada atualiza a base no mesmo PR,
/// com a razão na mensagem do commit.
/// </summary>
public class PreservacaoDoGerenteTests
{
    private static readonly string Raiz = AcharRaiz();
    private static readonly JsonNode Base = JsonNode.Parse(File.ReadAllText(
        Path.Combine(Raiz, "tests", "Clinica.Tests", "CentroDeComando", "preservacao-do-gerente.json")))!;

    [Fact]
    public void Nenhuma_chave_aba_ou_item_de_barra_sumiu_e_nenhum_acesso_foi_ampliado()
    {
        var atual = JsonNode.Parse(File.ReadAllText(Path.Combine(Raiz, "src", "Clinica.Gestao.Web", "catalogo-gestao.json")))!;

        CompararCatalogo(Base["catalogo"]!.AsArray(), atual.AsArray()).Should().BeEmpty();
    }

    [Fact]
    public void Todo_comando_do_inventario_continua_no_arquivo_da_tela()
    {
        var faltas = new List<string>();
        foreach (var op in Base["operacoes"]!.AsArray())
        {
            var arquivo = (string)op!["arquivo"]!;
            var caminho = Path.Combine(Raiz, arquivo);
            if (!File.Exists(caminho)) { faltas.Add($"{arquivo}: arquivo sumiu"); continue; }
            var texto = File.ReadAllText(caminho);
            faltas.AddRange(op["metodos"]!.AsArray().Select(m => (string)m!)
                .Where(m => !Regex.IsMatch(texto, $@"\b{Regex.Escape(m)}\b"))
                .Select(m => $"{arquivo}: comando {m} sumiu"));
        }

        Base["operacoes"]!.AsArray().Should().HaveCountGreaterThan(60, "a base cobre as telas do §5");
        faltas.Should().BeEmpty();
    }

    [Fact]
    public void Permissoes_padrao_nao_sumiram_nem_foram_ampliadas()
    {
        var baseline = Base["permissoesPadrao"]!.AsObject();
        var problemas = new List<string>();

        foreach (var (nome, lista) in baseline)
        {
            var perfil = Enum.Parse<PerfilAcesso>(nome);
            var esperadas = lista!.AsArray().Select(x => (string)x!).ToHashSet();
            var atuais = Bits(PerfisAcesso.Padrao(perfil)).ToHashSet();

            problemas.AddRange(esperadas.Except(atuais).Select(p => $"{nome}: perdeu {p}"));
            if (perfil != PerfilAcesso.Gerente)
                problemas.AddRange(atuais.Except(esperadas).Select(p => $"{nome}: ampliado com {p}"));
        }

        PerfisAcesso.Padrao(PerfilAcesso.Gerente).Should().Be(PerfisAcesso.Todas, "o Gerente Geral continua com todas");
        Enum.GetValues<PerfilAcesso>().Select(p => p.ToString()).Should().BeEquivalentTo(baseline.Select(kv => kv.Key),
            "perfil novo ou removido muda quem entra no Gerente");
        problemas.Should().BeEmpty();
    }

    // ── A rede nasce provada: cada tipo de regressão é pego ──

    [Theory]
    [InlineData("sumiu", "chave sumiu")]
    [InlineData("requer", "requisito retirado")]
    [InlineData("requerAlgum", "alternativa nova")]
    [InlineData("exclusivo", "exclusividade mudou")]
    [InlineData("oculto", "visibilidade mudou")]
    [InlineData("aba", "aba sumiu")]
    [InlineData("barra", "item de barra sumiu")]
    [InlineData("componente", "componente mudou")]
    public void A_comparacao_reprova_cada_tipo_de_perda_ou_ampliacao(string mutacao, string esperado)
    {
        var baseline = Base["catalogo"]!.AsArray();
        var atual = Catalogo(baseline);
        var itens = atual[0]!["itens"]!.AsArray();
        var alvo = itens.First(i => i!["requer"]!.AsArray().Count > 0 && i["abas"]!.AsArray().Count > 0)!;

        switch (mutacao)
        {
            case "sumiu": itens.Remove(alvo); break;
            case "requer": alvo["requer"] = new JsonArray(); break;
            case "requerAlgum": itens.First(i => i!["requerAlgum"]!.AsArray().Count > 0)!["requerAlgum"]!.AsArray().Add("Nova"); break;
            case "exclusivo": itens.First(i => i!["perfilExclusivo"] is not null)!["perfilExclusivo"] = null; break;
            case "oculto": itens.First(i => (bool)i!["oculto"]!)!["oculto"] = false; break;
            case "aba": alvo["abas"]!.AsArray().RemoveAt(0); break;
            case "barra": atual[0]!["barra"]![0]!["itens"]!.AsArray().RemoveAt(0); break;
            case "componente": alvo["componente"] = "Outra"; break;
        }

        CompararCatalogo(baseline, atual).Should().Contain(p => p.Contains(esperado));
    }

    [Fact]
    public void Chave_nova_e_requisito_a_mais_nao_reprovam()
    {
        var baseline = Base["catalogo"]!.AsArray();
        var atual = Catalogo(baseline);
        var itens = atual[0]!["itens"]!.AsArray();
        itens.Add(JsonNode.Parse("""{"chave":"centro-de-comando","componente":"CentroDeComando","oculto":false,"requer":["VerIndicadores"],"requerAlgum":[],"perfilExclusivo":null,"abas":[]}"""));
        itens.First(i => i!["requer"]!.AsArray().Count > 0)!["requer"]!.AsArray().Add("VerAuditoria");

        CompararCatalogo(baseline, atual).Should().BeEmpty();
    }

    // ───────────────────────────── Peças ─────────────────────────────

    /// <summary>Cópia independente da base, para mutar sem tocar no original.</summary>
    private static JsonArray Catalogo(JsonArray origem) => JsonNode.Parse(origem.ToJsonString())!.AsArray();

    private static IEnumerable<string> Bits(Permissao valor) =>
        Enum.GetValues<Permissao>()
            .Where(p => p != Permissao.Nenhuma && System.Numerics.BitOperations.PopCount((ulong)Convert.ToInt64(p)) == 1 && valor.HasFlag(p))
            .Select(p => p.ToString());

    private static List<string> Textos(JsonNode? lista) =>
        lista?.AsArray().Select(x => x is JsonObject o ? (string)o["chave"]! : (string)x!).ToList() ?? [];

    internal static List<string> CompararCatalogo(JsonArray baseline, JsonArray atual)
    {
        var problemas = new List<string>();
        foreach (var appBase in baseline)
        {
            var nomeApp = (string)appBase!["app"]!;
            var appAtual = atual.FirstOrDefault(a => (string)a!["app"]! == nomeApp);
            if (appAtual is null) { problemas.Add($"{nomeApp}: app sumiu"); continue; }

            var itensAtuais = appAtual["itens"]!.AsArray().ToDictionary(i => (string)i!["chave"]!, i => i!);
            foreach (var b in appBase["itens"]!.AsArray())
            {
                var chave = (string)b!["chave"]!;
                if (!itensAtuais.TryGetValue(chave, out var a)) { problemas.Add($"{chave}: chave sumiu"); continue; }

                var requerBase = Textos(b["requer"]);
                var requerAtual = Textos(a["requer"]);
                problemas.AddRange(requerBase.Except(requerAtual).Select(p => $"{chave}: requisito retirado ({p})"));

                var algumBase = Textos(b["requerAlgum"]);
                var algumAtual = Textos(a["requerAlgum"]);
                if (algumBase.Count > 0)
                {
                    if (algumAtual.Count == 0 && !algumBase.All(requerAtual.Contains))
                        problemas.Add($"{chave}: alternativa nova (requerAlgum esvaziado)");
                    problemas.AddRange(algumAtual.Except(algumBase).Select(p => $"{chave}: alternativa nova ({p})"));
                }

                if ((string?)b["perfilExclusivo"] != (string?)a["perfilExclusivo"])
                    problemas.Add($"{chave}: exclusividade mudou ({(string?)b["perfilExclusivo"] ?? "nenhuma"} → {(string?)a["perfilExclusivo"] ?? "nenhuma"})");
                if ((bool)b["oculto"]! != (bool)a["oculto"]!)
                    problemas.Add($"{chave}: visibilidade mudou (oculto {(bool)b["oculto"]!} → {(bool)a["oculto"]!})");
                if ((string?)b["componente"] != (string?)a["componente"])
                    problemas.Add($"{chave}: componente mudou ({(string?)b["componente"]} → {(string?)a["componente"]})");
                problemas.AddRange(Textos(b["abas"]).Except(Textos(a["abas"])).Select(x => $"{chave}: aba sumiu ({x})"));
            }

            var barraAtual = appAtual["barra"]!.AsArray().ToDictionary(g => (string)g!["rotulo"]!, g => Textos(g!["itens"]));
            foreach (var g in appBase["barra"]!.AsArray())
            {
                var rotulo = (string)g!["rotulo"]!;
                if (!barraAtual.TryGetValue(rotulo, out var itens)) { problemas.Add($"barra {rotulo}: grupo sumiu"); continue; }
                problemas.AddRange(Textos(g["itens"]).Except(itens).Select(x => $"barra {rotulo}: item de barra sumiu ({x})"));
            }
        }
        return problemas;
    }

    private static string AcharRaiz()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Clinica.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado acima de " + AppContext.BaseDirectory);
    }
}
