using FluentAssertions;
using Xunit;
using static Clinica.Tests.Homologacao20261222.ClassesSoCompactoTests;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// As correções de desenho da homologação do PR 112 (22/12/2026) que moram no CSS. O leiaute em si se confere nas fotos a
/// 390, 768, 1024 e 1366; aqui fica a regra que não pode voltar atrás.
/// </summary>
public class DesignDoPr112Tests
{
    [Fact]
    public void D221_o_repasse_do_mes_e_as_tabelas_do_estoque_ficam_em_dois_andares_na_janela_media()
    {
        Css("clinica.css").Should().Contain(":is(.tabela-media,.repasse-do-mes .tabela-rolagem){container:tabela / inline-size}");
        Css("clinica.css").Should().Contain("@media (min-width:901px){.tabela-media.so-estreita{container-name:none}}");
        var tela = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/Estoque.razor"));
        tela.Should().Contain("tabela-media estoque-movimentos").And.Contain("tabela-media so-estreita estoque-itens")
            .And.Contain("tabela-media so-estreita estoque-compras");
        tela.Should().NotContain("style=\"width:", "a largura da coluna mora no CSS, em múltiplo de 8");
        Css("telas/repasses.css").Should().Contain(
            ".pagina.repasse-do-mes .repasse-detalhe table.lista :is(th,td){padding-left:var(--space-2);padding-right:var(--space-2)}",
            "a 768 px a coluna Repasse das sessões abertas saía cortada");
    }

    [Fact]
    public void D233_o_que_ja_saiu_mostra_a_segunda_via_e_o_menu_inteiros_na_janela_media()
    {
        File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/Recepcao/DocumentosDaRecepcao.razor"))
            .Should().Contain("<div class=\"tabela-rolagem tabela-media so-estreita dc-saidas\">");
        Css("telas/rec-documentos.css").Should().Contain(
            ".pagina.rec-docs .dc-saidas > table.lista > tbody > tr > td:nth-child(2){grid-area:1 / 1 / auto / span 6}",
            "o papel fica em cima, ao lado das ações, e a data desce");
    }

    [Fact]
    public void D222_a_reserva_da_bolinha_na_pagina_so_vale_na_janela_larga()
        => Css("telas/gestao-v2.css").Should().Contain(
            "@media (min-width:1025px){body:has(.navegacao-v2):has(.chat-flutuante) .pagina{padding-right:calc(48px + var(--space-4))}}");

    [Fact]
    public void D228_o_selo_do_atraso_nao_parte_no_cartao_do_celular()
    {
        var css = Css("telas/con-pendentes.css");
        css.Should().Contain("@media (min-width:641px){.con-pendentes .cp-col-atraso{width:calc(var(--space-12) * 3)}}");
        css.Should().NotContain("width:140px");
    }

    [Fact]
    public void D229_no_celular_o_periodo_fica_com_uma_data_por_linha()
        => Css("telas/rec-lancamentos.css").Should().Contain(".rec-lancamentos .rec-lanc-periodo label{flex:1 1 100%;min-width:0}");
}
