using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O menu do Gerente Geral, lido do catálogo GERADO dos módulos (o mesmo que a gestão web e a
/// prévia leem; o <c>verificar-suite</c> garante que ele está em dia com o código). Fixa a
/// consolidação de dez/2026: a Gestão em cinco telas, o que saiu do menu e a regra
/// "uma porta por pergunta" nas áreas Gestão e Financeiro — nenhuma tela é aba de dois itens delas.
/// </summary>
public sealed class MenuDaGestaoTests
{
    private sealed record Item(string Chave, string Rotulo, bool Oculto, IReadOnlyList<string> Abas, IReadOnlyList<string> RotulosDasAbas);

    private static readonly (IReadOnlyList<string> Gestao, IReadOnlyList<string> Financeiro, Dictionary<string, Item> Itens) Catalogo = Ler();

    private static (IReadOnlyList<string>, IReadOnlyList<string>, Dictionary<string, Item>) Ler()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Gestao.Web/catalogo-gestao.json")));
        var app = doc.RootElement[0];
        var itens = app.GetProperty("itens").EnumerateArray().Select(i => new Item(
            i.GetProperty("chave").GetString()!, i.GetProperty("rotulo").GetString()!, i.GetProperty("oculto").GetBoolean(),
            i.GetProperty("abas").EnumerateArray().Select(a => a.GetProperty("chave").GetString()!).ToList(),
            i.GetProperty("abas").EnumerateArray().Select(a => a.GetProperty("rotulo").GetString()!).ToList()))
            .ToDictionary(i => i.Chave);
        List<string> Area(string nome) => app.GetProperty("barra").EnumerateArray().First(b => b.GetProperty("rotulo").GetString() == nome)
            .GetProperty("itens").EnumerateArray().Select(k => k.GetString()!).ToList();
        return (Area("Gestão"), Area("Financeiro"), itens);
    }

    [Fact]
    public void A_gestao_abre_com_as_cinco_telas_na_ordem_do_mes()
    {
        Catalogo.Gestao.Take(5).Select(k => Catalogo.Itens[k].Rotulo).Should().Equal(
            "Mesa da direção", "Demonstrativo do mês", "Dinheiro", "Resultado do mês", "Repasse");
    }

    [Fact]
    public void Dinheiro_reune_as_abas_dos_tres_grupos_do_financeiro_e_eles_cedem_o_lugar()
    {
        Catalogo.Itens["direcao-dinheiro"].RotulosDasAbas.Should().Equal(
            "Caixa", "Contas", "Quem me deve", "Cartão", "Conciliação", "Banco", "Fluxo", "Próximos 90 dias", "Taxas e impostos");
        new[] { "financeiro-caixa", "financeiro-contas", "financeiro-recebimentos" }
            .Should().OnlyContain(k => Catalogo.Itens[k].Oculto);
    }

    [Theory]
    [InlineData("fechamento-caixa")]
    [InlineData("metas")]
    [InlineData("comissao-recuperacao")]
    public void O_que_saiu_do_menu_nao_e_linha_nem_aba_mas_continua_navegavel(string chave)
    {
        Catalogo.Itens.Should().ContainKey(chave, "a rota por chave continua valendo (a Mesa leva às metas e ao fechamento)");
        Catalogo.Itens[chave].Oculto.Should().BeTrue();
        Catalogo.Itens.Values.Where(i => !i.Oculto).SelectMany(i => i.Abas).Should().NotContain(chave);
    }

    [Fact]
    public void Tabela_de_precos_e_plano_de_contas_moram_na_administracao()
    {
        Catalogo.Itens["direcao-administracao"].Abas.Should().Contain(["precos-convenio", "precos-particular", "plano-contas"]);
        Catalogo.Itens.Should().NotContainKey("precos");
    }

    [Fact]
    public void Uma_porta_por_pergunta_na_gestao_e_no_financeiro_nenhuma_tela_e_aba_de_dois_itens()
    {
        // Só as áreas Gestão e Financeiro, que é o que a consolidação tocou. O catálogo não aplica a
        // OrganizacaoNavegacao do shell, então a área Clínica tem um par ("Agenda" e "Minha agenda")
        // que o app resolve em runtime — esta rede não fala dele.
        var repetidas = Catalogo.Gestao.Concat(Catalogo.Financeiro).Select(k => Catalogo.Itens[k])
            .SelectMany(i => i.Abas.Select(a => (Aba: a, Pai: i.Rotulo)))
            .GroupBy(x => x.Aba).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(" e ", g.Select(x => x.Pai))}");
        repetidas.Should().BeEmpty();
    }
}
