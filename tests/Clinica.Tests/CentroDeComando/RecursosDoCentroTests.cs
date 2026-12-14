using System.Text.Json;
using Clinica.Application.CentroDeComando;
using Clinica.Ui.Blazor.Telas.CentroDeComando;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// "SEM DEIXAR DE TER AS FUNÇÕES USADAS HOJE": todo item do menu da gestão (o catálogo gerado de
/// ModuloGerente e dos outros módulos, catalogo-gestao.json) tem lugar em "Todos os recursos", e
/// toda porta das áreas aponta para uma tela que existe. Item novo no menu sem lugar no centro
/// reprova aqui — o catálogo do centro é escrito à mão e não pode ficar para trás.
/// </summary>
public class RecursosDoCentroTests
{
    private static IReadOnlyList<(string Chave, string Rotulo)> ItensDoMenu()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var caminho = Path.Combine(d!.FullName, "src", "Clinica.Gestao.Web", "catalogo-gestao.json");
        using var json = JsonDocument.Parse(File.ReadAllText(caminho));
        return json.RootElement.EnumerateArray()
            .SelectMany(app => app.GetProperty("itens").EnumerateArray())
            .Select(i => (i.GetProperty("chave").GetString()!, i.GetProperty("rotulo").GetString()!))
            .ToList();
    }

    [Fact]
    public void Todo_item_do_menu_de_hoje_esta_em_todos_os_recursos()
    {
        var chaves = CatalogoDeRecursosDoGerente.Todos.Select(r => r.Chave).ToHashSet(StringComparer.Ordinal);
        var faltando = ItensDoMenu()
            .Where(i => i.Chave != CatalogoDeRecursosDoGerente.ChaveDoCentro && !chaves.Contains(i.Chave))
            .Select(i => $"{i.Chave} ({i.Rotulo})")
            .ToList();

        faltando.Should().BeEmpty("cada função de hoje precisa de uma porta em Todos os recursos (CatalogoDeRecursosDoGerente.Todos)");
    }

    [Fact]
    public void Todos_os_recursos_nao_tem_porta_para_tela_que_nao_existe()
    {
        var menu = ItensDoMenu().Select(i => i.Chave).ToHashSet(StringComparer.Ordinal);
        CatalogoDeRecursosDoGerente.Todos.Select(r => r.Chave).Where(c => !menu.Contains(c))
            .Should().BeEmpty("porta para função morta é resquício (regra 6 das telas)");
        CatalogoDeRecursosDoGerente.Todos.Select(r => r.Chave).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void As_areas_sao_as_oito_pedidas_e_cada_porta_existe()
    {
        CatalogoDeRecursosDoGerente.Areas.Select(a => a.Rotulo).Should().Equal(
            "Visão geral", "Pendências", "Produção", "Convênios", "Financeiro", "Repasses", "Desempenho", "Todos os recursos");
        foreach (var area in CatalogoDeRecursosDoGerente.Areas)
        foreach (var chave in area.Recursos)
            CatalogoDeRecursosDoGerente.Buscar(chave).Should().NotBeNull($"a área {area.Rotulo} aponta para '{chave}'");
    }

    [Fact]
    public void Todo_destino_de_um_numero_e_uma_tela_do_catalogo()
    {
        string[] destinos =
        [
            VisaoExecutivaCalculo.DestinoProducao, VisaoExecutivaCalculo.DestinoAgenda, VisaoExecutivaCalculo.DestinoConciliacao,
            VisaoExecutivaCalculo.DestinoContas, VisaoExecutivaCalculo.DestinoPendencias, VisaoExecutivaCalculo.DestinoGlosas,
            VisaoExecutivaCalculo.DestinoNaoConformidades, VisaoExecutivaCalculo.DestinoRepasses,
        ];
        foreach (var d in destinos)
            CatalogoDeRecursosDoGerente.Buscar(d).Should().NotBeNull($"o número leva a '{d}', que precisa existir no menu");
    }

    [Fact]
    public void A_mesa_continua_existindo_para_voltar()
        => CatalogoDeRecursosDoGerente.Buscar(CatalogoDeRecursosDoGerente.ChaveDaMesa).Should().NotBeNull();

    [Theory]
    [InlineData("conciliacao", "conciliacao")]
    [InlineData("CONCILIAÇÃO", "conciliacao")]
    [InlineData("pendencias", "faturamento-pendencias")]
    public void A_busca_ignora_acento_e_caixa(string termo, string chave)
        => CatalogoDeRecursosDoGerente.Filtrar(CatalogoDeRecursosDoGerente.Todos, termo).Select(r => r.Chave).Should().Contain(chave);

    [Fact]
    public void Busca_vazia_devolve_tudo_e_sem_resultado_devolve_nada()
    {
        CatalogoDeRecursosDoGerente.Filtrar(CatalogoDeRecursosDoGerente.Todos, "  ").Should().HaveCount(CatalogoDeRecursosDoGerente.Todos.Count);
        CatalogoDeRecursosDoGerente.Filtrar(CatalogoDeRecursosDoGerente.Todos, "zzzz-nada").Should().BeEmpty();
    }

    [Fact]
    public void A_area_mostra_so_o_que_este_aplicativo_tem()
    {
        var area = CatalogoDeRecursosDoGerente.Areas.Single(a => a.Chave == "repasses");
        CentroDeComandoNaTela.RecursosDaArea(area, c => c == "repasses").Select(r => r.Chave).Should().Equal("repasses");
    }

    [Fact]
    public void Numero_sem_nada_apurado_diz_nao_apurado_e_nunca_zero()
    {
        var a = new IndicadorApurado(IndicadorExecutivo.Projetado, 0m, 2, 2, []);
        CentroDeComandoNaTela.Valor(a).Should().Be("não apurado");
        CentroDeComandoNaTela.Nota(a).Should().Be("2 sessões no mês · 2 partes sem preço");

        var completo = new IndicadorApurado(IndicadorExecutivo.Recebido, 150m, 1, 0, []);
        CentroDeComandoNaTela.Valor(completo).Should().Contain("150,00");
        CentroDeComandoNaTela.Nota(completo).Should().Be("1 entrada");
    }

    [Fact]
    public void Grupos_somam_por_origem_e_contam_o_sem_preco()
    {
        var dia = new DateOnly(2026, 12, 1);
        var grupos = CentroDeComandoNaTela.Grupos(
        [
            new LinhaDaOrigem(dia, "Horário agendado", "a", "Unimed", 80m, null, "agenda-recepcao"),
            new LinhaDaOrigem(dia, "Horário agendado", "b", "Unimed", null, "sem preço", "agenda-recepcao"),
            new LinhaDaOrigem(dia, "Sessão realizada", "c", "Unimed", 30m, null, "producao"),
        ]);
        grupos.Should().Equal(("Horário agendado", 2, 80m, 1, "agenda-recepcao"), ("Sessão realizada", 1, 30m, 0, "producao"));
    }

    [Fact]
    public void Nivel1_agrupa_pelo_pagador_quando_o_numero_tem_uma_origem_so()
    {
        var dia = new DateOnly(2026, 11, 4);
        LinhaDaOrigem[] linhas =
        [
            new(dia, "Sessão realizada", "a", "Unimed", 148m, null, "producao"),
            new(dia, "Sessão realizada", "b", "SulAmérica", null, "sem preço na tabela", "producao"),
            new(dia, "Sessão realizada", "c", "Unimed", 52m, null, "producao"),
        ];
        var grupos = CentroDeComandoNaTela.Nivel1(linhas);
        grupos.Select(g => (g.Rotulo, g.PorPagador, g.Quantidade, g.Conhecido, g.SemPreco)).Should().Equal(
            ("Unimed", true, 2, 200m, 0), ("SulAmérica", true, 1, 0m, 1));
        CentroDeComandoNaTela.LinhasDoGrupo(linhas, grupos[0]).Select(l => l.Detalhe).Should().Equal("a", "c");
        CentroDeComandoNaTela.ValorDoGrupo(grupos[1]).Should().Be("não apurado", "sem preço nenhum não vira R$ 0,00");
    }

    [Fact]
    public void Nivel1_agrupa_pela_origem_quando_ha_mais_de_uma()
    {
        var dia = new DateOnly(2026, 11, 4);
        LinhaDaOrigem[] linhas =
        [
            new(dia, "Horário sem desfecho", "a", "Unimed", null, null, "agenda-recepcao"),
            new(dia, "Glosa sem recurso", "b", "Unimed", 30m, null, "glosas"),
            new(dia, "Glosa sem recurso", "c", "Particular", 20m, null, "glosas"),
        ];
        var grupos = CentroDeComandoNaTela.Nivel1(linhas);
        grupos.Select(g => (g.Rotulo, g.PorPagador, g.Quantidade, g.Destino)).Should().Equal(
            ("Horário sem desfecho", false, 1, "agenda-recepcao"), ("Glosa sem recurso", false, 2, "glosas"));
        CentroDeComandoNaTela.LinhasDoGrupo(linhas, grupos[1]).Should().HaveCount(2);
        CentroDeComandoNaTela.ValorDoGrupo(new GrupoDaOrigem("x", false, 3, 50m, 1, "d")).Should().Contain("+ 1 sem preço");
        CentroDeComandoNaTela.RotuloDaLinha(linhas[1]).Should().Be("04/11 · Glosa sem recurso");
    }
}
