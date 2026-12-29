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

    /// <summary>A Fila 360 saiu do sistema (22/12/2026): nem item, nem aba, na navegação de hoje e na v2; a chave abre as Confirmações.</summary>
    [Fact]
    public void A_Fila_360_saiu_e_a_chave_antiga_abre_as_Confirmacoes()
    {
        var itens = ItensDoGerente();
        foreach (var lista in new[] { itens, NavegacaoGerenteV2.Aplicar(itens).ToList() })
        {
            Assert.DoesNotContain(lista, i => i.Chave == "retorno-pacientes");
            Assert.DoesNotContain(lista.SelectMany(i => i.Abas), a => a.Chave == "retorno-pacientes");
            Assert.Contains(lista, i => i.Chave == ChavesSuite.ConfirmacoesAgenda);
        }
        Assert.Equal(ChavesSuite.ConfirmacoesAgenda, NavegacaoGerenteV2.Destino("retorno-pacientes"));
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
    public void O_mapa_tem_oito_setores_e_vinte_abas_com_chaves_unicas()
    {
        // 21/12/2026: o setor Guias saiu ("Guias não é baseamento para nada"); eram dez. À tarde, Entradas e
        // Saídas viraram um setor só, "Contas a pagar/receber"; eram nove.
        Assert.Equal(8, NavegacaoGerenteV2.Mapa.Count);
        Assert.DoesNotContain(NavegacaoGerenteV2.Mapa, d => d.Chave == "v2-guias");
        Assert.All(NavegacaoGerenteV2.Mapa, d => Assert.InRange(d.Abas.Length, 1, 3));
        Assert.Equal(20, NavegacaoGerenteV2.Mapa.Where(d => d.Abas.Length > 1).Sum(d => d.Abas.Length)); // a Visão geral não tem abas à vista
        var todas = NavegacaoGerenteV2.Mapa.Select(d => d.Chave).Concat(NavegacaoGerenteV2.Mapa.SelectMany(d => d.Abas.Select(a => a.Chave))).ToList();
        Assert.Empty(todas.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key));
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        Assert.Equal(8, depois.Count(i => !i.Oculto && i.Grupo == GrupoSidebar.Gestao && i.Chave.StartsWith("v2-", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 21/12/2026 (Lucas: "Entradas e saidas poderia se tornar uma só chamada: Contas a Pagar/Receber ... não precisa
    /// de Quem me deve, custo de receber, caixa do dia também não precisa", e "retirando aquilo de taxas e impostos"):
    /// um setor, três abas, e a do meio é a tela inteira de Contas (pagar e receber juntos, com o filtro). As telas
    /// que saíram do menu seguem abrindo pela chave, sem linha própria; os cadastros são Atalhos do setor.
    /// </summary>
    [Fact]
    public void Entradas_e_Saidas_viraram_um_setor_so_de_contas_a_pagar_e_receber()
    {
        Assert.DoesNotContain(NavegacaoGerenteV2.Mapa, d => d.Chave is "v2-entradas" or "v2-saidas");
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var contas = depois.Single(i => i.Chave == NavegacaoGerenteV2.ChaveDasContas);
        Assert.Equal("Contas a pagar/receber", contas.Rotulo);
        Assert.False(contas.Oculto);
        Assert.Equal([("Hoje", "contas-hoje"), ("Contas", ChavesSuite.Contas), ("Conferir", "contas-conferir")],
            contas.Abas.Select(a => (a.Rotulo, a.Chave)));
        Assert.Equal(NavegacaoGerenteV2.ChaveDasContas, Clinica.Application.Servicos.ContadoresDosSetoresService.SetorContas);

        var abas = depois.Where(i => !i.Oculto).SelectMany(i => i.Abas.Select(a => a.Chave)).ToHashSet();
        foreach (var saiu in new[] { "contas-receber", "contas-pagar", "plano-contas", "fornecedores" })
        {
            Assert.DoesNotContain(saiu, abas);
            var item = depois.Single(i => i.Chave == saiu); // continua navegável pela chave
            Assert.True(item.Oculto, $"{saiu} ganhou linha própria no menu.");
        }
        // Homologação de 21/12/2026: estas saíram de vez (nem linha, nem aba, nem busca), e a chave antiga — a do
        // link "Ver quem deve" da Mesa, a de um favorito — abre Contas a pagar/receber › Contas.
        foreach (var saiu in new[] { ChavesSuite.Inadimplencia, "custo-transacao", "caixa-do-dia", ChavesSuite.FechamentoCaixa })
        {
            Assert.DoesNotContain(saiu, abas);
            Assert.DoesNotContain(depois, i => i.Chave == saiu || i.Abas.Any(a => a.Chave == saiu));
            Assert.Equal(ChavesSuite.Contas, NavegacaoGerenteV2.Destino(saiu));
        }
        // As Taxas também saíram do menu, e a chave abre as Configurações, onde se cadastra a maquininha (22/12/2026).
        Assert.DoesNotContain(depois, i => i.Chave == "taxas" || i.Abas.Any(a => a.Chave == "taxas"));
        Assert.Equal("configuracoes", NavegacaoGerenteV2.Destino("taxas"));
        Assert.Equal(ChavesSuite.Caixa, NavegacaoGerenteV2.Destino(ChavesSuite.Caixa));
        // O Caixa segue existindo (a Central de documentos pergunta por ele), sem linha.
        Assert.True(depois.Single(i => i.Chave == ChavesSuite.Caixa).Oculto);
        // Os cadastros e a consulta de vez em quando se acham pela busca com o setor aceso.
        Assert.Equal(["plano-contas", "fornecedores", "contas-receber", "contas-pagar"],
            NavegacaoGerenteV2.Atalhos.Where(a => a.Setor == NavegacaoGerenteV2.ChaveDasContas).Select(a => a.Chave));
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
        // Menos a tela que virou parte de outra (Substituidas: a chave abre o destino).
        foreach (var a in antes.Where(i => i.Grupo is GrupoSidebar.Paciente or GrupoSidebar.Atendimento && !NavegacaoGerenteV2.Substituidas.ContainsKey(i.Chave)))
        {
            var d = depois[a.Chave];
            Assert.Equal(a.Grupo, d.Grupo);
            // Só o rótulo que a v2 troca de propósito ("Marcar" → "Marcar atendimento", 18/12/2026).
            Assert.Equal(NavegacaoGerenteV2.Rotulos.GetValueOrDefault(a.Chave, a.Rotulo), d.Rotulo);
            Assert.Equal(a.Oculto, d.Oculto);
            Assert.Equal(AbasQueFicam(a), d.Abas.Select(x => (x.Rotulo, x.Chave)));
        }
        // As telas da Agenda e da Minha agenda mantêm rótulo, permissão e sub-abas (só mudam de porta).
        foreach (var a in antes.Where(i => i.Grupo == GrupoSidebar.Gestao && i.Chave != "agenda" && !NavegacaoGerenteV2.Substituidas.ContainsKey(i.Chave)))
        {
            var d = depois[a.Chave];
            Assert.Equal(a.Rotulo, d.Rotulo);
            Assert.Equal(a.Requer, d.Requer);
            Assert.Equal(AbasQueFicam(a), d.Abas.Select(x => (x.Rotulo, x.Chave)));
        }
        // 21/12/2026 (nova Gestão): o setor Agenda é a leitura da direção; o dia e a grade do balcão ficam no grupo
        // Paciente do app, numa linha própria, com a mesma permissão de antes.
        var agenda = depois["agenda"];
        Assert.False(agenda.Oculto);
        Assert.Equal(GrupoSidebar.Paciente, agenda.Grupo);
        Assert.Equal("Agenda do dia", agenda.Rotulo);
        Assert.Equal(antes.Single(i => i.Chave == "agenda").Requer, agenda.Requer);
        Assert.Equal([("Dia", "fila"), ("Grade", ChavesSuite.AgendaRecepcao)], agenda.Abas.Select(x => (x.Rotulo, x.Chave)));
    }

    /// <summary>As abas de hoje menos as que viraram parte de outra tela (as sessões sem evolução, na Minha agenda).</summary>
    private static IEnumerable<(string, string)> AbasQueFicam(ItemMenuModulo i) => i.Abas
        .Where(x => !NavegacaoGerenteV2.Substituidas.ContainsKey(x.Chave) && !NavegacaoGerenteV2.ForaDaV2.Contains(x.Chave))
        .Select(x => (x.Rotulo, x.Chave));

    /// <summary>
    /// Nenhum item da v2 fica vazio: o composto em que toda aba saiu (Conformidade, Rentabilidade, Recebimentos) também saiu,
    /// e a chave dele abre a tela que ficou com o assunto.
    /// </summary>
    [Fact]
    public void O_composto_que_perdeu_todas_as_abas_abre_o_destino_em_vez_de_ficar_vazio()
    {
        var antes = ItensDoGerente().Where(i => i.Abas.Count > 0).Select(i => i.Chave).ToHashSet();
        var vazios = NavegacaoGerenteV2.Aplicar(ItensDoGerente()).Where(i => antes.Contains(i.Chave) && i.Abas.Count == 0).Select(i => i.Chave);
        Assert.Empty(vazios);
        Assert.Equal("registros", NavegacaoGerenteV2.Destino("conformidade"));
        Assert.Equal("resultado", NavegacaoGerenteV2.Destino("direcao-rentabilidade"));
        Assert.Equal("contas-conferir", NavegacaoGerenteV2.Destino("financeiro-recebimentos"));
    }

    /// <summary>O atalho é de uma tela que existe na v2, sem linha e sem aba de setor: a busca do app a acha pelo setor.</summary>
    [Fact]
    public void Todo_atalho_e_uma_tela_sem_linha_num_setor_do_mapa()
    {
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var abas = NavegacaoGerenteV2.Mapa.SelectMany(d => d.Abas).Select(a => a.Chave).ToHashSet();
        foreach (var (setor, chave) in NavegacaoGerenteV2.Atalhos)
        {
            Assert.Contains(NavegacaoGerenteV2.Mapa, d => d.Chave == setor);
            Assert.True(depois.Single(i => i.Chave == chave).Oculto, chave);
            Assert.DoesNotContain(chave, abas);
        }
    }

    /// <summary>Nova Gestão (21/12/2026): os três setores da Operação com no máximo três abas, nas chaves combinadas.</summary>
    [Theory]
    [InlineData("v2-agenda", "ocupacao-agenda", "agenda-semana-equipe", "agenda-pendencias")]
    [InlineData("v2-estoque", "estoque-saldos", "estoque-movimentos", "estoque-compras")]
    [InlineData("v2-administracao", "pessoas-acessos", "configuracoes", "registros")]
    public void Os_setores_da_Operacao_tem_tres_abas(string setor, string primeira, string segunda, string terceira)
    {
        string[] abas = [primeira, segunda, terceira];
        Assert.Equal(abas, NavegacaoGerenteV2.Mapa.Single(d => d.Chave == setor).Abas.Select(a => a.Chave));
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        Assert.Equal(abas, depois.Single(i => i.Chave == setor).Abas.Select(a => a.Chave));
    }

    /// <summary>As colunas do menu não são uma segunda lista: cada setor do mapa está numa coluna, uma vez só.</summary>
    [Fact]
    public void As_quatro_colunas_cobrem_cada_setor_uma_vez()
    {
        Assert.Equal(["Direção", "Dinheiro", "Convênios e repasse", "Operação"], NavegacaoGerenteV2.Colunas.Select(c => c.Coluna).Distinct());
        Assert.Equal(NavegacaoGerenteV2.Mapa.Select(d => d.Chave).Order(), NavegacaoGerenteV2.Colunas.Select(c => c.Setor).Order());
        Assert.All(NavegacaoGerenteV2.Colunas, c => Assert.False(string.IsNullOrWhiteSpace(c.Descricao)));
        Assert.Null(NavegacaoGerenteV2.ColunaDe("agenda"));
    }

    [Fact]
    public void Toda_acao_do_Ctrl_K_abre_uma_tela_da_v2_e_todo_destino_existe()
    {
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente()).Select(i => i.Chave).ToHashSet();
        Assert.All(NavegacaoGerenteV2.Acoes, a => Assert.Contains(a.Tela, depois));
        Assert.Empty(NavegacaoGerenteV2.Acoes.GroupBy(a => a.Id).Where(g => g.Count() > 1));
        Assert.All(NavegacaoGerenteV2.Substituidas.Values, destino => Assert.Contains(destino, depois));
        // Destino nunca é outra tela que saiu (a chave antiga abre de uma vez só).
        Assert.All(NavegacaoGerenteV2.Substituidas.Values, destino => Assert.False(NavegacaoGerenteV2.Substituidas.ContainsKey(destino)));
    }

    [Fact]
    public void Todo_item_do_menu_de_hoje_continua_navegavel_por_chave()
    {
        var antes = ItensDoGerente().Select(i => i.Chave).ToHashSet();
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente()).Select(i => i.Chave).ToHashSet();
        // Só sai o que a direção tirou da v2 de propósito (ForaDaV2: a produção por guia, dez/2026, e o
        // faturamento TISS, 21/12/2026, que segue no app Faturamento). A tela substituída (Quem me deve, Caixa do
        // dia…) também sai, mas a chave dela não morre: abre o destino, que tem de existir no menu.
        Assert.Empty(antes.Where(c => !depois.Contains(NavegacaoGerenteV2.Destino(c)) && !NavegacaoGerenteV2.ForaDaV2.Contains(c)));
    }

    /// <summary>
    /// 21/12/2026 (Lucas: "Guias não é baseamento para nada"): o faturamento de guias não existe na v2,
    /// nem como linha, aba, busca ou endereço, e nenhum item visível fica no grupo Financeiro. O app Faturamento segue com tudo (o módulo continua declarando os itens).
    /// </summary>
    [Fact]
    public void O_faturamento_de_guias_nao_existe_na_v2_e_nada_sobra_no_Financeiro()
    {
        var itens = ItensDoGerente();
        Assert.Contains(itens, i => i.Chave == ChavesSuite.FaturamentoTiss);
        var depois = NavegacaoGerenteV2.Aplicar(itens);
        foreach (var chave in new[] { ChavesSuite.FaturamentoTiss, "faturamento-resumo", "faturamento-pendencias", "faturamento-guias",
                     "faturamento-faturados", "faturamento-glosas", "faturamento-nc", "faturamento-tiss", "faturamento-relatorios" })
        {
            Assert.Contains(chave, NavegacaoGerenteV2.ForaDaV2);
            Assert.DoesNotContain(depois, i => i.Chave == chave);
            Assert.DoesNotContain(depois.SelectMany(i => i.Abas), a => a.Chave == chave);
        }
        Assert.DoesNotContain(depois, i => !i.Oculto && i.Rotulo == "Faturamento de guias");
        Assert.DoesNotContain(depois, i => !i.Oculto && i.Grupo == GrupoSidebar.Financeiro);
        // A Pendências (guias a pedir ao paciente) saiu da Visão geral.
        Assert.DoesNotContain(depois.SelectMany(i => i.Abas), a => a.Chave == "gestao-pendencias");
    }

    /// <summary>
    /// Nova Gestão (21/12/2026): fechar o repasse é uma aba, e os valores (as "Regras de repasse" de antes) são outra. A
    /// chave antiga <c>repasse-medico</c> saiu e abre os Valores do repasse.
    /// </summary>
    [Fact]
    public void O_repasse_tem_o_mes_e_os_valores_e_a_chave_antiga_abre_os_valores()
    {
        var depois = NavegacaoGerenteV2.Aplicar(ItensDoGerente());
        var equipe = depois.Single(i => i.Chave == "v2-equipe-repasse");
        Assert.Equal([("Repasse do mês", "repasse-do-mes"), ("Valores do repasse", "valores-do-repasse"), ("Profissionais", "profissionais")],
            equipe.Abas.Select(a => (a.Rotulo, a.Chave)));
        Assert.DoesNotContain(depois, i => i.Chave == "repasse-medico");
        Assert.Equal("valores-do-repasse", NavegacaoGerenteV2.Destino("repasse-medico"));
        Assert.DoesNotContain(depois.SelectMany(i => i.Abas), a => a.Chave == "repasse-medico");
    }

    [Theory]
    // 21/12/2026: a v2 é o PADRÃO. Sem chave (ou vazia) vale para todos; só "desligado" (ou "v1", "nao") volta ao menu antigo.
    [InlineData(null, "ana", true)]
    [InlineData("", "ana", true)]
    [InlineData("desligado", "ana", false)]
    [InlineData("v1", "ana", false)]
    [InlineData("nao", null, false)]
    [InlineData("todos", "ana", true)]
    [InlineData("TODOS", null, true)]
    [InlineData("ana; bia", "BIA", true)]
    [InlineData("ana,bia", "caio", false)]
    [InlineData("ana", null, false)]
    public void A_chave_vale_para_quem_a_clinica_ligou(string? valor, string? login, bool esperado)
        => Assert.Equal(esperado, NavegacaoGerenteV2.ValeParaUsuario(valor, login));
}
