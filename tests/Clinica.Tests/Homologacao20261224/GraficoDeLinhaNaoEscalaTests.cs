using System.Text.RegularExpressions;
using Bunit;
using Clinica.Application.Servicos;
using Clinica.Tests.Homologacao20261222;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D282 (homologação do PR 112): em Medidas e Avaliações o gráfico de linha ocupava o cartão inteiro e a letra do
/// eixo crescia com ele, porque o SVG tinha viewBox. Agora a altura é fixa, o x vai em porcentagem e a letra fica
/// no tamanho do clinica.css em qualquer largura.
/// </summary>
public sealed class GraficoDeLinhaNaoEscalaTests : IDisposable
{
    private readonly TestContext _ctx = new();

    private IRenderedComponent<GraficoLinha> Desenhar(params PontoDaSerie[] pontos)
        => _ctx.RenderComponent<GraficoLinha>(p => p.Add(g => g.Pontos, pontos).Add(g => g.Descricao, "Teste"));

    [Fact]
    public void O_desenho_tem_altura_fixa_e_ocupa_a_largura_em_porcentagem()
    {
        var g = Desenhar(new("01/12", 2), new("08/12", 6), new("15/12", 4));
        var svg = g.Find("svg");
        svg.HasAttribute("viewBox").Should().BeFalse();
        svg.GetAttribute("style").Should().Be("height:176px");
        g.FindAll("circle").Select(c => c.GetAttribute("cx")).Should().Equal("0%", "50%", "100%");
        g.FindAll(".grade line").Should().OnlyContain(l => l.GetAttribute("x1") == "0" && l.GetAttribute("x2") == "100%");
    }

    [Fact]
    public void O_mes_sem_valor_interrompe_a_linha()
    {
        var g = Desenhar(new("jan", 2), new("fev", 3), new("mar", null), new("abr", 4), new("mai", 5));
        g.FindAll("line.grafico-linha-traco").Select(l => (l.GetAttribute("x1"), l.GetAttribute("x2")))
            .Should().Equal(("0%", "25%"), ("75%", "100%"));
        g.FindAll("circle").Should().HaveCount(4);
    }

    [Fact]
    public void Um_ponto_so_fica_no_meio_e_sem_traco()
    {
        var g = Desenhar(new PontoDaSerie("23/12", 5));
        g.Find("circle").GetAttribute("cx").Should().Be("50%");
        g.FindAll("line.grafico-linha-traco").Should().BeEmpty();
        g.FindAll("text.rotulo-mes").Should().ContainSingle();
    }

    [Fact]
    public void No_cartao_estreito_saem_menos_rotulos_e_o_ultimo_sempre_se_le()
    {
        var g = Desenhar([.. Enumerable.Range(1, 7).Select(i => new PontoDaSerie($"0{i}/12 14:30", i))]);
        var rotulos = g.FindAll("text.rotulo-mes");
        // Largo: os sete. Estreito: só os que não levam "so-largo".
        rotulos.Where(r => !r.ClassList.Contains("so-estreito")).Should().HaveCount(7);
        rotulos.Where(r => !r.ClassList.Contains("so-largo")).Select(r => r.TextContent).Should().Equal("01/12 14:30", "03/12 14:30", "05/12 14:30", "07/12 14:30");
    }

    [Fact]
    public void Doze_meses_contam_do_ultimo_para_tras_e_o_penultimo_nao_cola_nele()
    {
        var g = Desenhar([.. Enumerable.Range(1, 12).Select(i => new PontoDaSerie($"m{i}", i))]);
        g.FindAll("text.rotulo-mes").Where(r => !r.ClassList.Contains("so-estreito")).Select(r => r.TextContent)
            .Should().Equal("m2", "m4", "m6", "m8", "m10", "m12");
    }

    [Fact]
    public void O_valor_em_reais_ganha_a_margem_larga()
    {
        var reais = _ctx.RenderComponent<GraficoLinha>(p => p.Add(g => g.Pontos, [new PontoDaSerie("dez", 8997.9)])
            .Add(g => g.Formatar, v => v.ToString("'R$ '#,##0.00", Formato.PtBr)).Add(g => g.Descricao, "Teste"));
        reais.Find(".grafico-linha").ClassList.Should().Contain("eixo-largo");
        Desenhar(new PontoDaSerie("dez", 12)).Find(".grafico-linha").ClassList.Should().NotContain("eixo-largo");
    }

    [Fact]
    public void Nenhuma_tela_volta_a_mexer_no_tamanho_do_grafico()
    {
        var css = Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/telas");
        foreach (var arquivo in Directory.GetFiles(css, "*.css"))
            Regex.IsMatch(File.ReadAllText(arquivo), @"\.grafico-linha( svg)?\{").Should().BeFalse(Path.GetFileName(arquivo));
    }

    public void Dispose() => _ctx.Dispose();
}
