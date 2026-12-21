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
                if (itens.All(x => x.Chave != i.Chave)) itens.Add(i);
        return itens;
    }

    [Fact]
    public void Toda_aba_do_mapa_e_uma_tela_que_existe_no_Gerente()
    {
        var chaves = ItensDoGerente().Select(i => i.Chave).ToHashSet();
        var faltam = NavegacaoGerenteV2.Mapa.SelectMany(d => d.Abas).Where(a => !chaves.Contains(a.Chave)).Select(a => a.Chave).ToList();
        Assert.True(faltam.Count == 0, "Abas sem tela: " + string.Join(", ", faltam));
    }

    /// <summary>
    /// Direção, dez/2026: na Gestão "nada se baseia por guia". A produção por guias baixadas
    /// (<c>producao</c>) não existe na v2 — nem como item oculto, que ainda abriria pela chave e pela
    /// busca. O app Faturamento a mantém (o módulo do Financeiro segue declarando o item).
    /// </summary>
    [Fact]
    public void A_producao_por_guias_nao_existe_na_v2_nem_pela_chave()
    {
        var itens = ItensDoGerente();
        Assert.Contains(itens, i => i.Chave == ChavesSuite.Producao);
        var reorganizados = NavegacaoGerenteV2.Aplicar(itens);
        Assert.DoesNotContain(reorganizados, i => i.Chave == ChavesSuite.Producao);
        Assert.DoesNotContain(reorganizados.SelectMany(i => i.Abas), a => a.Chave == ChavesSuite.Producao);
    }

    [Fact]
    public void Os_contadores_de_pendencia_apontam_para_setores_do_mapa()
    {
        var setores = NavegacaoGerenteV2.Mapa.Select(d => d.Chave).ToHashSet();
        foreach (var setor in Clinica.Application.Servicos.ContadoresDosSetoresService.Setores)
            Assert.Contains(setor, setores);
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
    public void Direcao_gestao_e_financeiro_sao_um_grupo_so_chamado_Gestao_com_a_Mesa_primeiro()
    {
        var reorganizados = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var visiveis = reorganizados.Where(i => !i.Oculto).ToList();

        // Nenhum item visível sobra na Direção nem no FINANCEIRO: tudo mora em GESTÃO (um grupo só, um nome só).
        Assert.DoesNotContain(visiveis, i => i.Grupo == GrupoSidebar.Direcao);
        Assert.DoesNotContain(visiveis, i => i.Grupo == GrupoSidebar.Financeiro);
        var doGrupo = visiveis.Where(i => i.Grupo == GrupoSidebar.Gestao).ToList();
        Assert.Equal("v2-visao-geral", doGrupo[0].Chave);
        Assert.Equal(NavegacaoGerenteV2.ChaveDaMesa, doGrupo[0].Abas[0].Chave);
    }

    [Fact]
    public void O_mapa_tem_dez_setores_de_ate_seis_abas_com_chaves_unicas()
    {
        Assert.Equal(10, NavegacaoGerenteV2.Mapa.Count);
        Assert.All(NavegacaoGerenteV2.Mapa, d => Assert.InRange(d.Abas.Length, 1, 6));
        var todas = NavegacaoGerenteV2.Mapa.Select(d => d.Chave).Concat(NavegacaoGerenteV2.Mapa.SelectMany(d => d.Abas.Select(a => a.Chave))).ToList();
        Assert.Empty(todas.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key));
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        Assert.Equal(10, depois.Count(i => !i.Oculto && i.Grupo == GrupoSidebar.Gestao && i.Chave.StartsWith("v2-", StringComparison.Ordinal)));
    }

    [Fact]
    public void Campanhas_e_as_telas_que_sairam_da_Gestao_viram_abas_do_Relacionamento()
    {
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var rel = depois.Single(i => i.Chave == "relacionamento");
        foreach (var c in new[] { "campanhas", "origens-pacientes", "comissao-recuperacao" })
            Assert.Contains(rel.Abas, a => a.Chave == c);
        // Início da recepção e Meu dia saem da Gestão (continuam navegáveis por chave).
        var gestao = depois.Where(i => i.Grupo == GrupoSidebar.Gestao && !i.Oculto).SelectMany(i => i.Abas.Select(a => a.Chave)).ToHashSet();
        Assert.DoesNotContain("painel-recepcao", gestao);
        Assert.DoesNotContain("consultorio-meu-dia", gestao);
    }

    [Fact]
    public void Paciente_e_Atendimento_ficam_como_estao_hoje()
    {
        var antes = ItensDoGerente();
        var depois = NavegacaoGerenteV2.Aplicar(antes).ToDictionary(i => i.Chave);
        // Paciente e Atendimento: mesmo grupo, rótulo e sub-abas, na mesma ordem.
        foreach (var a in antes.Where(i => i.Grupo is GrupoSidebar.Paciente or GrupoSidebar.Atendimento))
        {
            var d = depois[a.Chave];
            Assert.Equal(a.Grupo, d.Grupo);
            // Só o rótulo que a v2 troca de propósito ("Marcar" → "Marcar atendimento", 18/12/2026).
            Assert.Equal(NavegacaoGerenteV2.Rotulos.GetValueOrDefault(a.Chave, a.Rotulo), d.Rotulo);
            Assert.Equal(a.Oculto, d.Oculto);
            Assert.Equal(a.Abas.Select(x => (x.Rotulo, x.Chave)), d.Abas.Select(x => (x.Rotulo, x.Chave)));
        }
        // As telas da Agenda e da Minha agenda mantêm rótulo, permissão e sub-abas (só mudam de porta).
        foreach (var a in antes.Where(i => i.Grupo == GrupoSidebar.Gestao))
        {
            var d = depois[a.Chave];
            Assert.Equal(a.Rotulo, d.Rotulo);
            Assert.Equal(a.Requer, d.Requer);
            Assert.Equal(a.Abas.Select(x => (x.Rotulo, x.Chave)), d.Abas.Select(x => (x.Rotulo, x.Chave)));
        }
    }

    [Fact]
    public void Todo_item_do_menu_de_hoje_continua_navegavel_por_chave()
    {
        var antes = ItensDoGerente().Select(i => i.Chave).ToHashSet();
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente()).Select(i => i.Chave).ToHashSet();
        // Só sai o que a direção tirou da v2 de propósito (ForaDaV2: a produção por guia, dez/2026).
        Assert.Empty(antes.Where(c => !depois.Contains(c) && !NavegacaoGerenteV2.ForaDaV2.Contains(c)));
    }

    [Fact]
    public void Relatorios_de_guias_so_aparece_para_quem_tem_VerIndicadores()
    {
        // A régua do shell monta as abas só com o que a pessoa alcança (`AbasDisponiveis`): a aba some
        // inteira, sem abrir "sem acesso" nem deixar buraco. Isso depende de a tela exigir a permissão.
        var itens = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var relatorio = itens.Single(i => i.Chave == "faturamento-relatorios");
        Assert.Equal(Clinica.Domain.Entities.Permissao.VerIndicadores, relatorio.Requer);
        var convenios = itens.Single(i => i.Chave == "v2-convenios");
        Assert.Contains(convenios.Abas, a => a.Chave == "faturamento-relatorios");
        // As outras abas do setor não dependem dela: quem não vê Relatórios segue com as demais.
        Assert.True(convenios.Abas.Count > 1);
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
