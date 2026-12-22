using System.Reflection;
using System.Text.Json;
using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>
/// O menu da gestão web: as quatro áreas (Gestão, Financeiro, Recepção, Clínico) com os itens,
/// as abas e a tela de cada chave — lido do <c>catalogo-gestao.json</c>, que
/// <c>tools/gerar-catalogo-gestao-web.py</c> GERA a partir dos módulos do Gerente Geral (e o
/// <c>verificar-suite</c> confere a cada PR). Não há lista de telas escrita à mão aqui.
/// </summary>
public sealed class CatalogoDaGestao
{
    public sealed record Aba(string Rotulo, string Chave);

    /// <param name="Atalhos">
    /// As telas do setor que não cabem nas abas (Gerente v2, D23): a busca as acha com o setor no caminho e elas
    /// abrem com o setor aceso. Só os setores do v2 têm.
    /// </param>
    /// <param name="Coluna">A área do setor no menu Gestão em colunas (NavegacaoGerenteV2.Colunas); nulo fora dos setores.</param>
    public sealed record Item(string Chave, string Rotulo, string? Descricao, bool Oculto,
        Permissao Requer, Permissao RequerAlgum, PerfilAcesso? PerfilExclusivo, Aba[] Abas, Type? Tela, Aba[] Atalhos, string? Coluna = null);

    /// <summary>
    /// Uma ação do Ctrl K ("Receber compra"): abre a <paramref name="Tela"/> já no formulário. Aparece para quem tem
    /// um dos bits (NavegacaoGerenteV2.Acoes) E alcança a tela; a tela confere de novo.
    /// </summary>
    public sealed record Acao(string Id, string Rotulo, string Tela, Permissao RequerAlgum, string[] Palavras);
    
    /// <param name="DoApp">
    /// D156: os itens que o app desta área também publica, mas que a dedupe do Gerente pôs noutra área (o
    /// "Prontuário" e os "Pacientes" do Consultório moram na Recepção). Só quem vê APENAS esta área os recebe
    /// na barra, com as abas que o app dá a eles.
    /// </param>
    public sealed record Area(string Rotulo, string[] Itens, ItemDoApp[] DoApp);

    /// <summary>Um item do app da área que mora noutra área do catálogo, com as abas do app (D156).</summary>
    public sealed record ItemDoApp(string Chave, string[] Abas);

    public IReadOnlyList<Area> Areas { get; }
    private readonly Dictionary<string, Item> _itens;

    public CatalogoDaGestao(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var app = doc.RootElement[0];
        Areas = app.GetProperty("barra").EnumerateArray()
            .Select(g => new Area(g.GetProperty("rotulo").GetString()!, g.GetProperty("itens").EnumerateArray().Select(x => x.GetString()!).ToArray(),
                g.TryGetProperty("doApp", out var doApp)
                    ? doApp.EnumerateArray().Select(d => new ItemDoApp(d.GetProperty("chave").GetString()!,
                        d.GetProperty("abas").EnumerateArray().Select(x => x.GetString()!).ToArray())).ToArray()
                    : []))
            .ToList();
        _itens = app.GetProperty("itens").EnumerateArray().Select(i => new Item(
                i.GetProperty("chave").GetString()!,
                i.GetProperty("rotulo").GetString()!,
                i.GetProperty("descricao").ValueKind == JsonValueKind.String ? i.GetProperty("descricao").GetString() : null,
                i.GetProperty("oculto").GetBoolean(),
                Bits(i.GetProperty("requer")),
                Bits(i.GetProperty("requerAlgum")),
                i.GetProperty("perfilExclusivo").ValueKind == JsonValueKind.String
                    ? Enum.Parse<PerfilAcesso>(i.GetProperty("perfilExclusivo").GetString()!) : null,
                ListaDeAbas(i.GetProperty("abas")),
                Tipo(i.GetProperty("componente").ValueKind == JsonValueKind.String ? i.GetProperty("componente").GetString() : null),
                i.TryGetProperty("atalhos", out var atalhos) ? ListaDeAbas(atalhos) : [],
                i.TryGetProperty("coluna", out var coluna) ? coluna.GetString() : null))
            .ToDictionary(i => i.Chave);
        _substituidas = app.TryGetProperty("substituidas", out var sub)
            ? sub.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!)
            : [];
        _retiradas = app.TryGetProperty("retiradas", out var ret) ? ret.EnumerateArray().Select(x => x.GetString()!).ToHashSet() : [];
        Acoes = app.TryGetProperty("acoes", out var acoes)
            ? acoes.EnumerateArray().Select(a => new Acao(a.GetProperty("id").GetString()!, a.GetProperty("rotulo").GetString()!,
                a.GetProperty("tela").GetString()!, Bits(a.GetProperty("requerAlgum")),
                a.GetProperty("palavras").EnumerateArray().Select(x => x.GetString()!).ToArray())).ToList()
            : [];
    }

    /// <summary>As ações da busca "Ir para ou fazer" (só o catálogo v2 as tem).</summary>
    public IReadOnlyList<Acao> Acoes { get; }

    private readonly Dictionary<string, string> _substituidas;
    private readonly HashSet<string> _retiradas;

    /// <summary>
    /// As telas que saíram (NavegacaoGerenteV2.Substituidas, só na v2, e TelasRetiradas, nos dois catálogos): a chave antiga, de um favorito ou de um
    /// link da Visão geral, abre o destino, a tela que ficou com o assunto. A própria chave, se não saiu.
    /// </summary>
    public string Destino(string chave) => _substituidas.GetValueOrDefault(chave, chave);

    /// <summary>A chave é de uma tela que saiu e abre outra no lugar.</summary>
    public bool Saiu(string chave) => _substituidas.ContainsKey(chave);

    /// <summary>A tela saiu do sistema inteiro (TelasRetiradas): o destino é o lugar mais próximo, e não onde a função foi morar.</summary>
    public bool Retirada(string chave) => _retiradas.Contains(chave);

    private static Aba[] ListaDeAbas(JsonElement lista)
        => lista.EnumerateArray().Select(a => new Aba(a.GetProperty("rotulo").GetString()!, a.GetProperty("chave").GetString()!)).ToArray();

    /// <summary>O catálogo de sempre, embutido na DLL.</summary>
    public static CatalogoDaGestao Embutido() => Ler("catalogo-gestao.json");

    /// <summary>
    /// O catálogo do Gerente v2 (#15): Direção, gestão e finanças num grupo só. Só vale para quem a
    /// chave <see cref="Clinica.Application.Servicos.ChaveDoGerenteV2"/> da clínica alcança.
    /// </summary>
    public static CatalogoDaGestao EmbutidoV2() => Ler("catalogo-gestao-v2.json");

    private static CatalogoDaGestao Ler(string nome)
    {
        using var s = typeof(CatalogoDaGestao).Assembly.GetManifestResourceStream(nome)
                      ?? throw new InvalidOperationException($"{nome} não está embutido.");
        using var r = new StreamReader(s);
        return new CatalogoDaGestao(r.ReadToEnd());
    }

    public IEnumerable<Item> Todos => _itens.Values;

    public Item? ItemDe(string chave) => _itens.GetValueOrDefault(chave);

    /// <summary>
    /// A pessoa alcança o item? A MESMA régua do menu do app (ShellViewModel): o bit exigido, um
    /// dos bits de <c>RequerAlgum</c> e o perfil exclusivo. A tela ainda confere de novo (Exigir).
    /// </summary>
    public static bool Alcanca(Item i, SessaoUsuario s)
        => s.Pode(i.Requer)
           && (i.RequerAlgum == Permissao.Nenhuma || s.PodeAlgum(i.RequerAlgum))
           && (i.PerfilExclusivo is null || s.Perfil == i.PerfilExclusivo);

    private static Permissao Bits(JsonElement lista)
        => lista.EnumerateArray().Aggregate(Permissao.Nenhuma, (acc, x) => acc | Enum.Parse<Permissao>(x.GetString()!));

    /// <summary>O componente Razor pelo nome da classe (as telas moram em Clinica.Ui.Blazor.Telas).</summary>
    public static Type? Tipo(string? nome)
    {
        if (string.IsNullOrEmpty(nome)) return null;
        var t = typeof(IHostDaTela).Assembly.GetType("Clinica.Ui.Blazor.Telas." + nome);
        return t is not null && typeof(IComponent).IsAssignableFrom(t) ? t : null;
    }
}

/// <summary>O catálogo do Gerente v2, embrulhado para a injeção (o de sempre é o <see cref="CatalogoDaGestao"/> direto).</summary>
public sealed record CatalogoDaGestaoV2(CatalogoDaGestao Catalogo);
