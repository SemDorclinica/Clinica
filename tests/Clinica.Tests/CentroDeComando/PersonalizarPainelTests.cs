using AngleSharp.Dom;
using Bunit;
using Clinica.Ui.Blazor.Telas.CentroDeComando;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// A janela "Personalizar painel" (SemDor OS, dez/2026): recebe o catálogo autorizado e as
/// preferências por parâmetro e devolve só chaves e ordem. Não lê banco, não grava e não calcula.
/// Catálogo e chaves são fictícios.
/// </summary>
public sealed class PersonalizarPainelTests : IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly List<PreferenciasDoPainel> _salvos = [];
    private int _cancelou;

    private static readonly OpcaoDoPainel[] Catalogo =
    [
        new(GrupoDoPainel.Indicadores, "produzido", "Produzido", true),
        new(GrupoDoPainel.Indicadores, "projetado", "Projetado", true),
        new(GrupoDoPainel.Indicadores, "recebido", "Recebido", true),
        new(GrupoDoPainel.Indicadores, "repasse", "Repasse devido"),
        new(GrupoDoPainel.Favoritos, "agenda-dia", "Agenda do dia", true),
        new(GrupoDoPainel.Favoritos, "guias-abertas", "Guias em aberto"),
        new(GrupoDoPainel.Favoritos, "deposito", "Depósitos a identificar"),
        new(GrupoDoPainel.Atalhos, "agendar", "Agendar", true),
        new(GrupoDoPainel.Atalhos, "receber", "Receber", true),
        new(GrupoDoPainel.Atalhos, "repasse-atalho", "Repasse"),
    ];

    public PersonalizarPainelTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<PersonalizarPainel> Abrir(
        IReadOnlyList<OpcaoDoPainel>? catalogo = null, PreferenciasDoPainel? prefs = null, bool falhar = false)
        => _ctx.RenderComponent<PersonalizarPainel>(p => p
            .Add(c => c.CatalogoAutorizado, catalogo ?? Catalogo)
            .Add(c => c.Preferencias, prefs)
            .Add(c => c.Confirmar, EventCallback.Factory.Create<PreferenciasDoPainel>(this, v =>
            {
                if (falhar) throw new InvalidOperationException("falha fictícia de gravação");
                _salvos.Add(v);
            }))
            .Add(c => c.AoCancelar, EventCallback.Factory.Create(this, () => _cancelou++)));

    private static IElement Botao(IRenderedComponent<PersonalizarPainel> j, string rotulo)
        => j.FindAll("button").Single(b => (b.GetAttribute("aria-label") ?? b.TextContent.Trim()) == rotulo);

    private static void Clique(IRenderedComponent<PersonalizarPainel> j, string rotulo, long detalhe = 1)
        => Botao(j, rotulo).Click(new MouseEventArgs { Detail = detalhe });

    private static void Grupo(IRenderedComponent<PersonalizarPainel> j, string nome)
        => j.FindAll(".segmentado button").Single(b => b.TextContent.Trim() == nome).Click();

    private static IReadOnlyList<string> Linhas(IRenderedComponent<PersonalizarPainel> j)
        => j.FindAll(".cc-grupos li .cc-grupo-origem").Select(d => d.TextContent.Trim()).ToList();

    [Fact]
    public void Sem_preferencias_abre_no_padrao_e_mostra_os_tres_grupos()
    {
        var j = Abrir();
        j.FindAll(".segmentado button").Select(b => b.TextContent.Trim()).Should().Equal("Indicadores", "Favoritos", "Atalhos");
        Linhas(j).Should().Equal("1. Produzido", "2. Projetado", "3. Recebido", "Repasse devido");
        j.Find(".modal").ClassList.Should().Contain("largo");
    }

    [Fact]
    public void Inclui_remove_e_reordena_e_devolve_so_chaves_na_ordem()
    {
        var j = Abrir();
        Clique(j, "Incluir Repasse devido");
        Clique(j, "Subir Repasse devido");
        Clique(j, "Remover Projetado");
        Grupo(j, "Atalhos");
        Clique(j, "Descer Agendar");
        Clique(j, "Salvar");

        _salvos.Should().ContainSingle();
        _salvos[0].Indicadores.Should().Equal("produzido", "repasse", "recebido");
        _salvos[0].Favoritos.Should().Equal("agenda-dia");
        _salvos[0].Atalhos.Should().Equal("receber", "agendar");
    }

    [Fact]
    public void Duplo_clique_conta_uma_vez_e_salvar_duplo_grava_uma_vez()
    {
        var j = Abrir();
        Clique(j, "Incluir Repasse devido");
        Clique(j, "Remover Repasse devido", detalhe: 2);
        Clique(j, "Subir Repasse devido");
        Clique(j, "Subir Repasse devido", detalhe: 2);
        Clique(j, "Salvar");
        Botao(j, "Salvando…").HasAttribute("disabled").Should().BeTrue();

        _salvos.Should().ContainSingle();
        _salvos[0].Indicadores.Should().Equal("produzido", "projetado", "repasse", "recebido");
    }

    [Fact]
    public void Toques_rapidos_em_itens_diferentes_valem_todos()
    {
        // No celular, a lista sobe ao remover e o toque seguinte, no mesmo lugar, chega com Detail 2.
        var j = Abrir();
        Clique(j, "Remover Produzido");
        Clique(j, "Remover Projetado", detalhe: 2);
        Clique(j, "Remover Recebido", detalhe: 3);
        Clique(j, "Salvar");
        _salvos[0].Indicadores.Should().BeEmpty();
    }

    [Fact]
    public void Clique_errado_no_limite_nao_muda_a_ordem()
    {
        var j = Abrir();
        Clique(j, "Subir Produzido");
        Clique(j, "Descer Recebido");
        Botao(j, "Subir Produzido").GetAttribute("aria-disabled").Should().Be("true");
        Clique(j, "Salvar");
        _salvos[0].Indicadores.Should().Equal("produzido", "projetado", "recebido");
    }

    [Fact]
    public void Selecao_vazia_e_uma_escolha_valida()
    {
        var j = Abrir();
        foreach (var r in new[] { "Produzido", "Projetado", "Recebido" }) Clique(j, $"Remover {r}");
        j.Find(".cc-caminho[role=status]").TextContent.Should().Contain("0 em destaque").And.Contain("Ver todos");
        Clique(j, "Salvar");
        _salvos[0].Indicadores.Should().BeEmpty();
        _salvos[0].Atalhos.Should().Equal("agendar", "receber");
    }

    [Fact]
    public void Restaurar_padrao_prepara_e_so_grava_ao_salvar()
    {
        var j = Abrir(prefs: new(["recebido"], [], ["repasse-atalho"]));
        Clique(j, "Restaurar padrão");
        _salvos.Should().BeEmpty();
        Clique(j, "Salvar");
        _salvos[0].Should().BeEquivalentTo(new PreferenciasDoPainel(
            ["produzido", "projetado", "recebido"], ["agenda-dia"], ["agendar", "receber"]));
    }

    [Fact]
    public void Cancelar_sem_mudanca_fecha_e_com_mudanca_pergunta_antes()
    {
        var j = Abrir();
        Clique(j, "Cancelar");
        _cancelou.Should().Be(1);

        var k = Abrir();
        Clique(k, "Incluir Repasse devido");
        Clique(k, "Cancelar");
        _cancelou.Should().Be(1);
        k.Find("h3").TextContent.Should().Be("Descartar as alterações do painel?");
        Clique(k, "Continuar editando");
        Linhas(k).Should().Contain("4. Repasse devido");
        Clique(k, "Cancelar");
        Clique(k, "Descartar");
        _cancelou.Should().Be(2);
        _salvos.Should().BeEmpty();
    }

    [Fact]
    public void Esc_volta_da_pergunta_para_a_edicao()
    {
        var k = Abrir();
        Clique(k, "Incluir Repasse devido");
        k.Find(".modal-fundo").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        k.FindAll("h3").Should().ContainSingle();
        k.Find(".modal-fundo").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        k.FindAll("h3").Should().BeEmpty();
        _cancelou.Should().Be(0);
        // Foco na pergunta e, ao voltar, no grupo ativo: sem isso ele cai no fundo da página.
        k.WaitForAssertion(() => _ctx.JSInterop.Invocations
            .Count(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)).Should().BeGreaterOrEqualTo(2));
    }

    [Fact]
    public void Chave_sem_permissao_repetida_ou_vazia_nao_entra()
    {
        var catalogo = Catalogo.Where(o => o.Chave != "recebido")
            .Append(new(GrupoDoPainel.Indicadores, "produzido", "Produzido de novo"))
            .Append(new(GrupoDoPainel.Indicadores, " ", "Sem chave")).ToArray();
        var j = Abrir(catalogo, new(["recebido", "produzido", "produzido", "desconhecida"], [], []));

        Linhas(j).Should().Equal("1. Produzido", "Projetado", "Repasse devido");
        Clique(j, "Salvar");
        _salvos[0].Indicadores.Should().Equal("produzido");
    }

    [Fact]
    public void Permissao_reduzida_com_a_janela_aberta_tira_a_chave_e_avisa()
    {
        var j = Abrir();
        Clique(j, "Incluir Repasse devido");
        j.SetParametersAndRender(p => p.Add(c => c.CatalogoAutorizado,
            Catalogo.Where(o => o.Chave is not ("repasse" or "projetado")).ToArray()));

        Linhas(j).Should().Equal("1. Produzido", "2. Recebido");
        j.Find(".cc-caminho[role=status]").TextContent.Should().Be("A lista foi atualizada conforme o seu acesso.");
        Clique(j, "Salvar");
        _salvos[0].Indicadores.Should().Equal("produzido", "recebido");
    }

    [Fact]
    public void Grupo_sem_opcao_autorizada_mostra_estado_vazio()
    {
        var j = Abrir(Catalogo.Where(o => o.Grupo != GrupoDoPainel.Atalhos).ToArray());
        Grupo(j, "Atalhos");
        j.Find(".vazio-estado").TextContent.Should().Contain("Nenhuma opção disponível neste grupo");
        Clique(j, "Salvar");
        _salvos[0].Atalhos.Should().BeEmpty();
    }

    [Fact]
    public void Filtro_de_favoritos_sem_resultado_oferece_limpar()
    {
        var j = Abrir();
        Grupo(j, "Favoritos");
        j.Find("input[type=search]").Input("zzz");
        j.Find(".vazio-estado").TextContent.Should().Contain("Nenhuma função encontrada");
        Clique(j, "Limpar filtro");
        Linhas(j).Should().HaveCount(3);
        j.Find("input[type=search]").Input("guia");
        Linhas(j).Should().Equal("Guias em aberto");
    }

    [Fact]
    public void Erro_ao_salvar_mantem_o_rascunho_e_permite_tentar_de_novo()
    {
        var j = Abrir(falhar: true);
        Clique(j, "Incluir Repasse devido");
        Clique(j, "Salvar");
        j.Markup.Should().Contain("Não foi possível salvar. Suas escolhas continuam aqui.");
        Linhas(j).Should().Contain("4. Repasse devido");
        Botao(j, "Salvar").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Sem_callback_de_confirmar_o_salvar_fica_desligado()
    {
        var j = _ctx.RenderComponent<PersonalizarPainel>(p => p
            .Add(c => c.CatalogoAutorizado, Catalogo)
            .Add(c => c.AoCancelar, EventCallback.Factory.Create(this, () => _cancelou++)));
        Botao(j, "Salvar").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void A_marcacao_usa_so_tokens_e_componentes_do_sistema()
    {
        var fonte = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/CentroDeComando/PersonalizarPainel.razor"));
        fonte.Should().NotMatchRegex("#[0-9A-Fa-f]{3,8}\\b", "cor sai de token");
        fonte.Should().NotMatchRegex("\\d+px", "medida sai de token");
        fonte.Should().NotContain("azul-700").And.NotContain("azul-900");
        fonte.Should().Contain("<Modal").And.Contain("<EstadoVazio").And.Contain("<Aviso");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("Clinica.sln");
    }
}
