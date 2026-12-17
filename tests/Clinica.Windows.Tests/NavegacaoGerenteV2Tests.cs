using Clinica.Desktop.Shell.Modulos;
using Xunit;

namespace Clinica.Windows.Tests;

/// <summary>
/// A navegação do Gerente v2 (#15) sobre os cinco módulos REAIS que o app Gerente carrega, na
/// mesma ordem de <c>Clinica.Gerente/App.xaml.cs</c>. Tudo o que o menu promete tem de existir.
/// </summary>
public class NavegacaoGerenteV2Tests
{
    private static List<ItemMenuModulo> ItensDoGerente()
    {
        IModuloApp[] modulos =
        [
            new Clinica.Recepcao.Modulo.ModuloRecepcao(), new Clinica.Clinico.Modulo.ModuloClinico(),
            new Clinica.Financeiro.Modulo.ModuloFinanceiro(), new Clinica.Faturamento.Modulo.ModuloFaturamento(),
            new Clinica.Gerente.Modulo.ModuloGerente()
        ];
        var itens = new List<ItemMenuModulo>();
        foreach (var m in modulos)
            foreach (var i in m.Itens.Select(OrganizacaoNavegacao.Aplicar))
                if (itens.All(x => x.Chave != i.Chave)) { i.ModuloNome = m.Nome; itens.Add(i); }
        return itens;
    }

    [Fact]
    public void Toda_aba_do_mapa_e_uma_tela_que_existe_no_Gerente()
    {
        var chaves = ItensDoGerente().Select(i => i.Chave).ToHashSet();
        var faltam = NavegacaoGerenteV2.Mapa.SelectMany(d => d.Abas).Where(a => !chaves.Contains(a.Chave)).Select(a => a.Chave).ToList();
        Assert.True(faltam.Count == 0, "Abas sem tela: " + string.Join(", ", faltam));
    }

    [Fact]
    public void Cada_tela_tem_uma_porta_so_e_a_Inteligencia_saiu()
    {
        var reorganizados = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var abas = reorganizados.Where(i => !i.Oculto).SelectMany(i => i.Abas.Select(a => a.Chave)).ToList();
        var repetidas = abas.GroupBy(a => a).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(repetidas.Count == 0, "Tela em duas portas: " + string.Join(", ", repetidas));

        var reivindicadas = abas.ToHashSet();
        var visiveis = reorganizados.Where(i => !i.Oculto && !reivindicadas.Contains(i.Chave) && i.Chave != "consultorio-agenda").ToList();
        Assert.DoesNotContain(visiveis, i => i.Grupo == GrupoSidebar.Inteligencia);
    }

    [Fact]
    public void Direcao_gestao_e_financeiro_sao_um_grupo_so_com_a_Mesa_primeiro()
    {
        var reorganizados = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var visiveis = reorganizados.Where(i => !i.Oculto).ToList();

        // Nenhum item visível sobra no grupo da Direção: tudo o que era dela mora no FINANCEIRO.
        Assert.DoesNotContain(visiveis, i => i.Grupo == GrupoSidebar.Direcao);
        var doGrupo = visiveis.Where(i => i.Grupo == GrupoSidebar.Financeiro).ToList();
        Assert.Equal(NavegacaoGerenteV2.ChaveDaMesa, doGrupo[0].Chave);
        Assert.Contains(doGrupo, i => i.Chave == "v2-resultado");
        Assert.Contains(doGrupo, i => i.Chave == "financeiro-caixa");
        Assert.Contains(doGrupo, i => i.Chave == "conformidade");
    }

    [Fact]
    public void Recepcao_e_area_clinica_ficam_como_estao_hoje()
    {
        var antes = ItensDoGerente();
        var depois = NavegacaoGerenteV2.Aplicar(antes).ToDictionary(i => i.Chave);
        // Gestão (agenda, equipe), Paciente e Atendimento: mesmo grupo, rótulo e sub-abas, na mesma ordem.
        foreach (var a in antes.Where(i => i.Grupo is GrupoSidebar.Paciente or GrupoSidebar.Atendimento or GrupoSidebar.Gestao))
        {
            var d = depois[a.Chave];
            Assert.Equal(a.Grupo, d.Grupo);
            Assert.Equal(a.Rotulo, d.Rotulo);
            Assert.Equal(a.Oculto, d.Oculto);
            Assert.Equal(a.Abas.Select(x => (x.Rotulo, x.Chave)), d.Abas.Select(x => (x.Rotulo, x.Chave)));
        }
    }

    [Fact]
    public void Todo_item_do_menu_de_hoje_continua_navegavel_por_chave()
    {
        var antes = ItensDoGerente().Select(i => i.Chave).ToHashSet();
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente()).Select(i => i.Chave).ToHashSet();
        Assert.Empty(antes.Where(c => !depois.Contains(c)));
    }

    [Theory]
    [InlineData(null, "ana", false)]
    [InlineData("", "ana", false)]
    [InlineData("todos", "ana", true)]
    [InlineData("TODOS", null, true)]
    [InlineData("ana; bia", "BIA", true)]
    [InlineData("ana,bia", "caio", false)]
    [InlineData("ana", null, false)]
    public void A_chave_vale_para_quem_a_clinica_ligou(string? valor, string? login, bool esperado)
        => Assert.Equal(esperado, NavegacaoGerenteV2.ValeParaUsuario(valor, login));
}
