using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Clinica.Ui.Blazor.Moldura;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>O catálogo gerado e o filtro de acesso da moldura da gestão (nov/2026).</summary>
public sealed class CatalogoDaGestaoTests
{
    private static readonly CatalogoDaGestao Catalogo = CatalogoDaGestao.Embutido();

    private static SessaoUsuario Sessao(PerfilAcesso perfil)
        => SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = perfil });

    [Fact]
    public void As_quatro_areas_na_ordem_pedida_e_toda_chave_tem_tela()
    {
        Assert.Equal(["Gestão", "Financeiro", "Recepção", "Clínico"], Catalogo.Areas.Select(a => a.Rotulo));
        foreach (var i in Catalogo.Todos)
            Assert.True(i.Tela is not null || i.Abas.Length > 0, $"A chave {i.Chave} não tem tela nem abas.");
        foreach (var a in Catalogo.Todos.SelectMany(i => i.Abas))
            Assert.NotNull(Catalogo.ItemDe(a.Chave)?.Tela);
    }

    [Fact]
    public void O_faturamento_mora_no_financeiro()
    {
        var financeiro = Catalogo.Areas.Single(a => a.Rotulo == "Financeiro");
        Assert.Contains("faturamento-gerencial", financeiro.Itens);
        Assert.Contains("faturamento-pendencias", Catalogo.ItemDe("faturamento-gerencial")!.Abas.Select(a => a.Chave));
    }

    [Fact]
    public void Gerente_ve_as_quatro_areas_e_abre_a_mesa_da_direcao()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        Assert.Equal(4, m.Barra.Count);
        Assert.Equal("painel-direcao", m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.Equal("Sair", m.Saida.Botao);
    }

    /// <summary>
    /// D18 (dez/2026): o Sair da gestão pergunta o mesmo que o Sair do posto (clinica-site,
    /// portal/profissional/clinico.js: confirmar('Sair do portal', …, 'Sair'), com Voltar para desistir).
    /// </summary>
    [Fact]
    public void O_Sair_da_gestao_pergunta_como_o_Sair_do_posto()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        Assert.Equal(new TextosDeSaida("Sair", "Sair do portal",
            "Sua sessão no portal será encerrada. Salve o que estiver editando antes de continuar.", "Sair", "Voltar"), m.Saida);
    }

    /// <summary>
    /// Homologação dez/2026: o F5 levava de volta à primeira tela. Com ?tela= no endereço, a
    /// moldura reabre a MESMA tela (a aba, dentro do pai certo); chave que a pessoa não alcança
    /// não abre nada novo — fica a tela inicial de sempre, sem a recusa no lugar dela, e com o
    /// aviso dizendo por quê (G1-D6 / R1-D13).
    /// </summary>
    [Fact]
    public void A_tela_do_endereco_reabre_no_F5_so_para_quem_a_alcanca()
    {
        // A aba "Metas" de Desempenho (a Auditoria do atendimento, que era a aba daqui, tem linha própria desde 21/12/2026).
        var gerente = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { }, telaInicial: "metas");
        Assert.Equal("metas", gerente.ChaveAtual);
        Assert.Contains(gerente.Abas, a => a.Rotulo == "Metas");
        Assert.Null(gerente.FalhaDaTela);

        var recepcao = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { }, telaInicial: "acessos");
        var inicial = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { });
        Assert.Equal(inicial.ChaveAtual, recepcao.ChaveAtual);
        Assert.Null(recepcao.FalhaDaTela);
        Assert.NotNull(recepcao.AvisoDeAbertura);
        Assert.Null(inicial.AvisoDeAbertura);
        Assert.Null(gerente.AvisoDeAbertura);
    }

    [Fact]
    public void Quem_nao_tem_o_bit_nao_ve_o_item_nem_navega_por_chave()
    {
        // A recepção não tem VerIndicadores: nada da Gestão, e a chave da Mesa não abre.
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { });
        Assert.DoesNotContain(m.Barra, g => g.Rotulo == "Gestão" && g.Itens.Any(i => i.Chave == "painel-direcao"));
        Assert.False(m.Conhece("painel-direcao"));
        m.Navegar("painel-direcao");
        Assert.NotEqual("painel-direcao", m.ChaveAtual);
        Assert.NotNull(m.FalhaDaTela);
    }

    [Fact]
    public void A_recepcao_ve_so_o_menu_do_app_Recepcao_e_abre_na_Agenda_do_dia()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { });
        var area = Assert.Single(m.Barra);
        Assert.Equal("Recepção", area.Rotulo);
        Assert.Equal("fila", m.ChaveAtual);
        Assert.Equal("Agenda", m.TituloTela);
        Assert.Null(m.FalhaDaTela);
        // As cinco abas da Agenda, na ordem do app: Dia, Visão geral, Por tipo, Grade, Semana da equipe (R1-D24).
        Assert.Equal(["Dia", "Visão geral", "Por tipo de atendimento", "Grade", "Semana da equipe"], m.Abas.Select(a => a.Rotulo));
        Assert.True(m.Abas[0].Ativa);

        // O que os bits padrão da Recepção alcançam — sem lista escrita à mão no código, só aqui no teste.
        var itens = area.Itens.Select(i => i.Chave).ToList();
        foreach (var c in new[] { "painel-recepcao", "agenda", "atendimento", "relacionamento", "pacientes", "documentos", "particular", "whatsapp-crm", "ajuda", "pagamentos-recepcao" })
            Assert.Contains(c, itens);
        Assert.DoesNotContain("equipe", itens);            // GerenciarEquipe
        Assert.DoesNotContain("prontuario-geral", itens);  // VerProntuario: saúde, não balcão

        // Toda tela que a recepção alcança abre de fato (nenhuma "não disponível na gestão web").
        foreach (var chave in itens)
        {
            m.Navegar(chave);
            Assert.Null(m.FalhaDaTela);
            for (var i = 0; i < m.Abas.Count; i++)
            {
                m.SelecionarAba(i);
                Assert.Null(m.FalhaDaTela);
            }
        }
    }

    [Theory]
    [InlineData("painel-direcao")]        // Gestão: sem VerIndicadores
    [InlineData("acessos")]               // Gestão: sem GerenciarUsuarios
    [InlineData("caixa")]                 // Financeiro: sem VerFinanceiro
    [InlineData("faturamento-gerencial")] // Financeiro: sem VerFaturamento
    [InlineData("indicadores")]           // BI
    [InlineData("campanhas")]             // o bit ela tem (GerenciarCampanhas), mas a tela é do Gerente Geral, não do app Recepção
    [InlineData("importar-pacientes")]    // idem (EditarPaciente): no app Recepção a importação "fica no aplicativo do Gerente"
    [InlineData("consultorio-meu-dia")]   // Clínico: o "Minha agenda" é de quem atende
    [InlineData("consultorio-meus-numeros")]
    public void A_recepcao_nao_abre_tela_de_fora_do_app_Recepcao_nem_pela_chave(string chave)
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { });
        Assert.False(m.Conhece(chave));
        m.Navegar(chave);
        Assert.Equal("fila", m.ChaveAtual);
        Assert.NotNull(m.FalhaDaTela);
        m.TextoPesquisa = Catalogo.ItemDe(chave)!.Rotulo;
        Assert.DoesNotContain(m.ResultadosPesquisa, r => (string?)r.Alvo == chave);
    }

    [Fact]
    public void A_recepcao_abre_as_telas_que_o_app_Recepcao_abre_por_navegacao()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { });
        Assert.True(m.Conhece("ficha-balcao"));        // oculta: o "Ver ficha" da agenda
        Assert.True(m.Conhece("agenda-confirmacoes")); // o atalho das confirmações
        Assert.True(m.Conhece("precos-particular"));   // aba de Particular e pacotes
        Assert.False(m.Conhece("consultorio-paciente")); // oculta, mas exige VerProntuario
    }

    [Fact]
    public void A_recepcao_que_colhe_assinatura_tem_a_porta_do_posto()
    {
        var abriu = 0;
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { }, () => abriu++);
        Assert.Equal(["Recepção", "Abrir o consultório"], m.Barra.Select(g => g.Rotulo));
        m.Navegar(MolduraDaGestao.ChaveDoPosto);
        Assert.Equal(1, abriu);
    }

    [Theory]
    [InlineData(PerfilAcesso.Profissional)]
    [InlineData(PerfilAcesso.Psicologia)]
    public void Quem_atende_ve_so_a_area_do_app_Consultorio_e_abre_no_Hoje(PerfilAcesso perfil)
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(perfil), () => { });
        Assert.Equal(["Clínico"], m.Barra.Select(g => g.Rotulo));
        Assert.Equal("consultorio-meu-dia", m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.False(m.Conhece("fila"));
        Assert.False(m.Conhece("painel-direcao"));
    }

    // D156 (F10.11): o "Prontuário › Registros e pendências" do app Consultório não existia no Clínico da web —
    // a chave do composto é a da Recepção, e a dedupe do Gerente o punha só lá. Quem vê só o Clínico recebe o
    // item com as abas do app (sem o "Por paciente" da Recepção); o Gerente continua com uma linha só.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void D156_quem_atende_tem_o_Prontuario_do_app_Consultorio_com_as_abas_do_app(bool v2)
    {
        var catalogo = v2 ? CatalogoDaGestao.EmbutidoV2() : Catalogo;
        var m = new MolduraDaGestao(catalogo, Sessao(PerfilAcesso.Profissional), () => { });
        var clinico = Assert.Single(m.Barra);
        Assert.Contains(clinico.Itens, i => i.Chave == "prontuario-geral" && i.Rotulo == "Prontuário");
        Assert.True(m.Conhece("consultorio-prontuarios"));
        Assert.True(m.Conhece("consultorio-exames"));
        Assert.False(m.Conhece("prontuario"));
        m.Navegar("prontuario-geral");
        Assert.Null(m.FalhaDaTela);
        Assert.Equal(["Registros e pendências", "Exames"], m.Abas.Select(a => a.Rotulo));

        var gerente = new MolduraDaGestao(catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        Assert.Single(gerente.Barra.SelectMany(g => g.Itens), i => i.Chave == "prontuario-geral");
        gerente.Navegar("prontuario-geral");
        Assert.Contains("Por paciente", gerente.Abas.Select(a => a.Rotulo));
    }

    [Theory]
    [InlineData(PerfilAcesso.Enfermagem)]
    [InlineData(PerfilAcesso.Financeiro)]
    public void Perfil_que_a_gestao_nao_mostra_nao_ve_area_nenhuma(PerfilAcesso perfil)
    {
        // A porta já recusa (SessaoDoPortalNaGestao); esta é a segunda barreira, na moldura.
        var m = new MolduraDaGestao(Catalogo, Sessao(perfil), () => { });
        Assert.Empty(m.Barra);
        Assert.Equal("", m.ChaveAtual);
        Assert.NotNull(m.FalhaDaTela);
        Assert.False(m.Conhece("fila"));
    }

    [Fact]
    public void Quem_tambem_atende_tem_a_porta_Abrir_o_consultorio_no_fim_da_barra()
    {
        var abriu = 0;
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { }, () => abriu++);
        var porta = m.Barra[^1];
        Assert.Equal("Abrir o consultório", porta.Rotulo);
        Assert.Equal(MolduraDaGestao.ChaveDoPosto, porta.Direto?.Chave);
        Assert.Empty(porta.Itens);
        Assert.Equal("painel-direcao", m.ChaveAtual);   // a gestão continua abrindo na Mesa da direção
        m.Navegar(MolduraDaGestao.ChaveDoPosto);
        Assert.Equal(1, abriu);
        Assert.Equal("painel-direcao", m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        // D70: "Meu dia" é a tela do Clínico ("Hoje" de Minha agenda), e não mais o nome da porta.
        m.TextoPesquisa = "meu dia";
        Assert.Equal("consultorio-meu-dia", Assert.Single(m.ResultadosPesquisa).Alvo);
    }

    [Fact]
    public void Sem_posto_nao_ha_porta_e_a_chave_nao_navega()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        Assert.Equal(4, m.Barra.Count);
        Assert.DoesNotContain(m.Barra, g => g.Direto?.Chave == MolduraDaGestao.ChaveDoPosto);
        m.Navegar(MolduraDaGestao.ChaveDoPosto);
        Assert.NotNull(m.FalhaDaTela);
    }

        /// <summary>
    /// D47 (homologação 11/12/2026): as palavras de quem não é técnico, uma por vez, e sem acento.
    /// </summary>
    [Theory]
    [InlineData("categoria", "plano-contas")]
    [InlineData("pix", "caixa")]
    [InlineData("maquininha", "taxas")]
    [InlineData("ofx", "extrato-banco")]
    [InlineData("recibo", "pagamentos-recepcao")]
    [InlineData("despesa", "caixa")]
    [InlineData("receita", "caixa")]
    [InlineData("inadimplência", "inadimplencia")]
    [InlineData("inadimplencia", "inadimplencia")]
    [InlineData("boleto", "contas")]
    [InlineData("comissao", "comissao-recuperacao")]
    [InlineData("PIX", "caixa")]
    public void D47_a_busca_acha_pela_palavra_do_dia_a_dia_e_sem_acento(string termo, string chave)
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        m.TextoPesquisa = termo;
        Assert.Contains(m.ResultadosPesquisa, r => (string?)r.Alvo == chave);
    }

    [Fact]
    public void D47_o_nome_da_tela_vem_antes_da_palavra_e_sem_resultado_a_frase_nao_fala_de_acesso()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        m.TextoPesquisa = "comissao";
        Assert.Equal("comissao-recuperacao", m.ResultadosPesquisa.First().Alvo);
        Assert.Contains(m.ResultadosPesquisa, r => (string?)r.Alvo == "repasse-do-mes");
        m.TextoPesquisa = "zzqx";
        Assert.Empty(m.ResultadosPesquisa);
        Assert.DoesNotContain("acesso", Clinica.Application.Modelos.BuscaDeTelas.NadaEncontrado);
    }

    [Fact]
    public void D47_a_palavra_so_leva_a_tela_que_a_pessoa_alcanca()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { });
        m.TextoPesquisa = "ofx";
        Assert.DoesNotContain(m.ResultadosPesquisa, r => (string?)r.Alvo == "extrato-banco");
    }

    [Fact]
    public void A_busca_acha_aba_pelo_nome_e_abre_no_pai()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        m.TextoPesquisa = "glosas";
        var r = m.ResultadosPesquisa.First();
        m.AbrirResultado(r);
        Assert.Equal("faturamento-glosas", m.ChaveAtual);
        Assert.Contains(m.Abas, a => a.Ativa && a.Rotulo.Contains("Glosas"));
    }

    /// <summary>
    /// Homologação dez/2026 (Gestão A3): "Auditoria do atendimento" não achava nada (a aba se
    /// chama "Atendimento") e "Auditoria" listava a mesma tela duas vezes.
    /// </summary>
    [Fact]
    public void A_busca_acha_a_aba_pelo_nome_da_tela_e_nao_repete_resultado()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        m.TextoPesquisa = "Auditoria do atendimento";
        var r = Assert.Single(m.ResultadosPesquisa);
        Assert.Equal("auditoria-atendimento", r.Alvo);
        // 21/12/2026: a Auditoria do atendimento saiu de dentro de Desempenho (que ficou com três abas) e tem
        // linha própria na Gestão; o resultado tem o nome do MENU, sem caminho.
        Assert.Equal("Auditoria do atendimento", r.Rotulo);

        m.TextoPesquisa = "auditoria";
        var alvos = m.ResultadosPesquisa.Select(x => (string)x.Alvo).ToList();
        Assert.Equal(alvos.Distinct().Count(), alvos.Count);
        Assert.Contains("auditoria", alvos);
        Assert.Contains("auditoria-atendimento", alvos);
        Assert.Equal(alvos.Count, m.ResultadosPesquisa.Select(x => (x.Rotulo, x.Caminho)).Distinct().Count());
    }

    // ----- o catálogo do Gerente v2 (#15): atrás da chave GerenteV2Navegacao -----

    private static readonly CatalogoDaGestao CatalogoV2 = CatalogoDaGestao.EmbutidoV2();

    [Fact]
    public void O_catalogo_v2_tem_tres_areas_com_a_Mesa_primeiro_e_toda_chave_tem_tela()
    {
        Assert.Equal(["Gestão", "Recepção", "Clínico"], CatalogoV2.Areas.Select(a => a.Rotulo));
        // A Visão geral abre o grupo.
        Assert.Equal("v2-visao-geral", CatalogoV2.Areas[0].Itens[0]);
        Assert.Equal("painel-direcao", CatalogoV2.ItemDe("v2-visao-geral")!.Abas[0].Chave);
        foreach (var i in CatalogoV2.Todos)
            Assert.True(i.Tela is not null || i.Abas.Length > 0, $"A chave {i.Chave} não tem tela nem abas.");
        foreach (var a in CatalogoV2.Todos.SelectMany(i => i.Abas))
            Assert.NotNull(CatalogoV2.ItemDe(a.Chave)?.Tela);
    }

    [Fact]
    public void Os_dois_catalogos_tem_as_mesmas_telas_so_a_barra_muda()
    {
        // Menos o que a v2 não carrega: a produção por GUIAS baixadas (dez/2026: "nada se baseia por guia") e o
        // faturamento de guias inteiro (21/12/2026: "Guias não é baseamento para nada"; segue no app Faturamento).
        var foraDaV2 = new HashSet<string> { "producao", "faturamento-gerencial", "faturamento-resumo", "faturamento-pendencias",
            "faturamento-guias", "faturamento-faturados", "faturamento-glosas", "faturamento-nc", "faturamento-tiss", "faturamento-relatorios" };
        // Nem as telas que viraram parte de outra: a chave delas abre o destino, que existe na v2 (21/12/2026).
        Assert.All(Catalogo.Todos.Where(i => CatalogoV2.Saiu(i.Chave)), i => Assert.NotNull(CatalogoV2.ItemDe(CatalogoV2.Destino(i.Chave))));
        Assert.Equal(Catalogo.Todos.Select(i => i.Chave).Where(c => !foraDaV2.Contains(c) && !CatalogoV2.Saiu(c)).OrderBy(c => c),
            CatalogoV2.Todos.Select(i => i.Chave).Where(c => !c.StartsWith("v2-")).OrderBy(c => c));
        // Quem não liga a chave segue com a Gestão e o Financeiro de sempre.
        Assert.Equal(["Gestão", "Financeiro", "Recepção", "Clínico"], Catalogo.Areas.Select(a => a.Rotulo));
    }

    [Fact]
    public void O_catalogo_v2_tem_as_telas_novas_como_abas_e_cada_tela_numa_porta_so()
    {
        // A Agenda da Recepção é a única segunda porta, e é pedida (Lucas, 18/12/2026: "Volte a agenda para o
        // grupo recepção também"): a ocupação e a semana da equipe aparecem na Recepção e no setor Agenda da Gestão.
        var abas = CatalogoV2.Todos.Where(i => !i.Oculto && i.Chave != "agenda").SelectMany(i => i.Abas.Select(a => a.Chave)).ToList();
        foreach (var nova in new[] { "contas-hoje", "contas-conferir", "convenios-a-receber", "precos-e-prazos", "repasse-do-mes",
                     "valores-do-repasse", "profissionais", "previsao-recebimento", "indicadores-metas" })
            Assert.Contains(nova, abas);
        // O circuito, a apuração e a previsão por convênio são partes da aba A receber de Convênios.
        foreach (var antiga in new[] { "gestao-circuito", "gestao-apuracao", "gestao-previsao-convenio" })
        {
            Assert.DoesNotContain(antiga, abas);
            Assert.Equal("convenios-a-receber", CatalogoV2.Destino(antiga));
        }
        // 21/12/2026: a Pendências (guias a pedir ao paciente) saiu da Gestão, nas duas barras.
        Assert.Null(CatalogoV2.ItemDe("gestao-pendencias"));
        Assert.Null(Catalogo.ItemDe("gestao-pendencias"));
        Assert.Empty(abas.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.DoesNotContain(CatalogoV2.Areas.SelectMany(a => a.Itens), c => c is "direcao-dinheiro" or "faturamento-resumo" or "precos");
    }

    [Fact]
    public void Endereco_de_tela_que_nao_existe_abre_a_inicial_e_diz_Tela_nao_encontrada()
    {
        foreach (var errado in new[] { "tela-que-nao-existe", "TELA_ERRADA!" })
        {
            var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { }, telaInicial: errado);
            Assert.NotNull(m.AvisoDeAbertura);
            Assert.StartsWith("Tela não encontrada.", m.AvisoDeAbertura);
        }
        // Sem endereço pedido, ou com uma tela que existe e é alcançada, não há aviso.
        Assert.Null(new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { }).AvisoDeAbertura);
    }

    [Fact]
    public void Busca_sem_resultado_mantem_o_texto_digitado_e_nao_abre_tela()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { });
        var antes = m.ChaveAtual;
        m.TextoPesquisa = "xyzxyz";
        Assert.Empty(m.ResultadosPesquisa);
        m.AbrirResultado(null);
        Assert.Equal("xyzxyz", m.TextoPesquisa);
        Assert.True(m.PesquisaAberta);
        Assert.Equal(antes, m.ChaveAtual);
    }

    [Fact]
    public void O_v2_tem_oito_setores_e_vinte_abas_e_os_rotulos_dizem_o_que_tem_dentro()
    {
        // Nova Gestão (21/12/2026): oito telas, no máximo três abas em cada, vinte à vista.
        // 21/12/2026: o setor Guias saiu (eram dez), e Entradas e Saídas viraram "Contas a pagar/receber" (eram nove).
        var setores = CatalogoV2.Areas[0].Itens.Select(c => CatalogoV2.ItemDe(c)!).ToList();
        Assert.Equal(
            ["Visão geral", "Agenda", "Contas a pagar/receber", "Convênios", "Equipe e repasse", "Estoque e compras", "Resultados", "Administração"],
            setores.Select(s => s.Rotulo));
        foreach (var setor in setores)
            Assert.True(setor.Abas.Length is >= 1 and <= 3, $"{setor.Rotulo} tem {setor.Abas.Length} abas.");
        // A Visão geral é uma página só (a aba única não se desenha); as outras sete somam vinte.
        Assert.Equal(20, setores.Where(s => s.Abas.Length > 1).Sum(s => s.Abas.Length));
        Assert.Null(CatalogoV2.ItemDe("v2-guias"));
        Assert.Null(CatalogoV2.ItemDe("v2-entradas"));
        Assert.Null(CatalogoV2.ItemDe("v2-saidas"));
        // Contas a pagar/receber (Lucas, 21/12/2026): a tela inteira de Contas (pagar e receber juntos), o dia e o que
        // conferir; Quem me deve, Custo de receber, Caixa do dia, Taxas e impostos, Cartão e Extrato saíram das abas.
        var contas = CatalogoV2.ItemDe("v2-contas")!;
        Assert.Equal(["Hoje", "Contas", "Conferir"], contas.Abas.Select(a => a.Rotulo));
        Assert.Equal(["contas-hoje", "contas", "contas-conferir"], contas.Abas.Select(a => a.Chave));
        Assert.Equal(["plano-contas", "fornecedores", "contas-receber", "contas-pagar"], contas.Atalhos.Select(a => a.Chave));
        // As folgas moram na Equipe na semana (setor Agenda) desde a nova Gestão.
        Assert.Equal([("Repasse do mês", "repasse-do-mes"), ("Valores do repasse", "valores-do-repasse"), ("Profissionais", "profissionais")],
            CatalogoV2.ItemDe("v2-equipe-repasse")!.Abas.Select(a => (a.Rotulo, a.Chave)));
        Assert.Equal([("A receber", "convenios-a-receber"), ("Preços e prazos", "precos-e-prazos")],
            CatalogoV2.ItemDe("v2-convenios")!.Abas.Select(a => (a.Rotulo, a.Chave)));
        Assert.Equal([("Resultado do mês", "resultado"), ("Previsão de recebimento", "previsao-recebimento"), ("Indicadores e metas", "indicadores-metas")],
            CatalogoV2.ItemDe("v2-resultados")!.Abas.Select(a => (a.Rotulo, a.Chave)));
        // Nova Gestão, área Operação: três abas em cada setor.
        Assert.Equal([("Ocupação", "ocupacao-agenda"), ("Equipe na semana", "agenda-semana-equipe"), ("Faltas e pendências", "agenda-pendencias")],
            CatalogoV2.ItemDe("v2-agenda")!.Abas.Select(a => (a.Rotulo, a.Chave)));
        Assert.Equal([("Estoque", "estoque-saldos"), ("Movimentos", "estoque-movimentos"), ("Compras", "estoque-compras")],
            CatalogoV2.ItemDe("v2-estoque")!.Abas.Select(a => (a.Rotulo, a.Chave)));
        Assert.Equal([("Pessoas e acessos", "pessoas-acessos"), ("Configurações", "configuracoes"), ("Registros", "registros")],
            CatalogoV2.ItemDe("v2-administracao")!.Abas.Select(a => (a.Rotulo, a.Chave)));
        // Campanhas, De onde vêm e Comissão saíram da Gestão e moram no Relacionamento da Recepção.
        Assert.Null(CatalogoV2.ItemDe("v2-campanhas"));
        Assert.Contains(CatalogoV2.ItemDe("relacionamento")!.Abas, a => a.Chave == "campanhas");
    }

    /// <summary>
    /// Homologação 18/12/2026: "não temos mais as configurações, acessos, auditoria e outros que tinha".
    /// Toda tela que tinha lugar no menu de antes tem lugar no v2 — como setor ou aba —, ou está aqui,
    /// com o motivo de só abrir pela busca. Sem isto, "Taxas e impostos" sumiu do menu e nenhuma rede viu.
    /// </summary>
    [Fact]
    public void Toda_tela_que_tinha_lugar_no_menu_continua_com_lugar_no_v2()
    {
        var soPelaBusca = new Dictionary<string, string>
        {
            // Os compostos antigos: cada aba deles virou aba de um setor v2.
            ["conformidade"] = "composto", ["consultorio-agenda"] = "composto",
            ["direcao-administracao"] = "composto", ["direcao-dinheiro"] = "composto", ["direcao-pacientes"] = "composto",
            ["direcao-producao"] = "composto", ["direcao-rentabilidade"] = "composto", ["estoque"] = "composto",
            ["financeiro-caixa"] = "composto", ["financeiro-contas"] = "composto", ["financeiro-recebimentos"] = "composto",
            ["precos"] = "composto",
            // Dinheiro, Direção e Convênios da nova Gestão: viraram parte de outra tela (o destino é conferido abaixo).
            ["fluxo-caixa"] = "previsao-recebimento", ["projecao-caixa"] = "previsao-recebimento",
            ["recebiveis"] = "contas-conferir", ["extrato-banco"] = "contas-conferir",
            ["producao-atendimento"] = "resultado", ["rentabilidade-convenio"] = "resultado",
            ["tendencias"] = "indicadores-metas", ["metas"] = "indicadores-metas", ["margem-por-sessao"] = "indicadores-metas",
            ["precos-convenio"] = "precos-e-prazos", ["prazos-convenio"] = "precos-e-prazos",
            // Consulta de vez em quando: atalhos dos setores Resultados, Agenda e Equipe e repasse.
            ["indicadores"] = "atalho", ["auditoria-atendimento"] = "atalho", ["equipe"] = "atalho",
            // 21/12/2026 (Lucas: "não precisa de Quem me deve, custo de receber, caixa do dia também não precisa";
            // "o fechamento de caixa ... pedi para retirar"; "retirando aquilo de taxas e impostos"): saíram da Gestão.
            // A chave antiga abre Contas a pagar/receber › Contas (NavegacaoGerenteV2.Substituidas).
            ["inadimplencia"] = "saiu: abre Contas", ["custo-transacao"] = "saiu: abre Contas",
            ["fechamento-caixa"] = "saiu: abre Contas", ["taxas"] = "configuracoes",
            // O Caixa saiu do menu e segue abrindo pela chave (recibos da Central de documentos); o Plano de contas é
            // cadastro, Atalho do setor (a busca o acha com o setor aceso).
            ["caixa"] = "saiu do menu", ["plano-contas"] = "atalho de Contas a pagar/receber",
            // A produção por GUIAS baixadas nem existe na v2 (dez/2026): a Gestão mede pela "Produção pela tabela".
            ["producao"] = "fora da v2",
            // O faturamento de guias inteiro (21/12/2026: "Guias não é baseamento para nada"): segue no app Faturamento.
            ["faturamento-gerencial"] = "fora da v2", ["faturamento-resumo"] = "fora da v2",
            ["faturamento-pendencias"] = "fora da v2", ["faturamento-guias"] = "fora da v2", ["faturamento-faturados"] = "fora da v2",
            ["faturamento-glosas"] = "fora da v2", ["faturamento-nc"] = "fora da v2", ["faturamento-tiss"] = "fora da v2",
            ["faturamento-relatorios"] = "fora da v2",
            // Uma vez só, na implantação: atalho da Administração (D23).
            ["importar-pacientes"] = "uso de uma vez",
            // Nova Gestão (21/12/2026): viraram parte de outra tela; a chave abre o destino (conferido abaixo).
            ["acessos"] = "pessoas-acessos", ["auditoria"] = "registros", ["documentos-emitidos"] = "registros",
            ["guarda-prontuario"] = "registros", ["faturamento-parametros"] = "configuracoes",
            ["ocupacao-especialidade"] = "ocupacao-agenda",
        };
        static HashSet<string> NoMenu(CatalogoDaGestao c) => c.Todos.Where(i => !i.Oculto)
            .SelectMany(i => i.Abas.Select(a => a.Chave).Prepend(i.Chave)).ToHashSet();
        var antes = NoMenu(Catalogo);
        var agora = NoMenu(CatalogoV2);
        var sumiram = antes.Where(c => !agora.Contains(c) && !soPelaBusca.ContainsKey(c)).OrderBy(c => c).ToList();
        Assert.True(sumiram.Count == 0, "Sem lugar no menu v2: " + string.Join(", ", sumiram));
        foreach (var chave in new[] { "configuracoes", "acessos", "auditoria", "guarda-prontuario", "documentos-emitidos", "contas",
                     "faturamento-parametros", "ocupacao-especialidade", "agenda-sem-evolucao", "folgas-ferias" })
            Assert.Contains(CatalogoV2.Destino(chave), agora);
        // Quem saiu tem destino com lugar no menu; quem não saiu, não é aba e não é composto abre por um atalho (menos o Caixa).
        var atalhos = CatalogoV2.Todos.SelectMany(i => i.Atalhos).Select(a => a.Chave).ToHashSet();
        foreach (var (chave, motivo) in soPelaBusca.Where(x => x.Value is not ("composto" or "fora da v2" or "saiu do menu")))
        {
            if (!CatalogoV2.Saiu(chave)) { Assert.Contains(chave, atalhos); continue; }
            Assert.Contains(CatalogoV2.Destino(chave), agora);
            if (!motivo.StartsWith("saiu", StringComparison.Ordinal)) Assert.Equal(motivo, CatalogoV2.Destino(chave));
        }
        // O que saiu só da barra continua no catálogo: a chave abre a tela (pelo endereço, pelo atalho).
        foreach (var chave in new[] { "caixa", "plano-contas" })
            Assert.NotNull(CatalogoV2.ItemDe(chave));
        // O que saiu da Gestão não está no catálogo v2, e a chave abre Contas a pagar/receber › Contas.
        foreach (var chave in new[] { "inadimplencia", "custo-transacao", "fechamento-caixa", "caixa-do-dia" })
        {
            Assert.Null(CatalogoV2.ItemDe(chave));
            Assert.Equal("contas", CatalogoV2.Destino(chave));
        }
        // As taxas da maquininha são uma seção das Configurações desde 22/12/2026.
        Assert.Null(CatalogoV2.ItemDe("taxas"));
    }

    /// <summary>
    /// Direção, dez/2026: "nada, nada se baseia por guia". A produção por guias baixadas não abre na
    /// gestão v2 nem pela busca nem pelo endereço; o catálogo de antes (e o app Faturamento) a mantêm.
    /// </summary>
    [Fact]
    public void A_producao_por_guias_nao_abre_na_v2_nem_pela_busca()
    {
        Assert.Null(CatalogoV2.ItemDe("producao"));
        Assert.DoesNotContain(CatalogoV2.Todos.SelectMany(i => i.Abas), a => a.Chave == "producao");
        Assert.NotNull(Catalogo.ItemDe("producao"));
        // A produção do atendimento × tabela é parte do Resultado do mês.
        Assert.Equal("resultado", CatalogoV2.Destino("producao-atendimento"));
        Assert.NotNull(CatalogoV2.ItemDe("resultado")?.Tela);
    }

    [Fact]
    public void A_recepcao_do_v2_tem_agenda_marcar_atendimento_e_whatsapp()
    {
        // Lucas, 18/12/2026: "Volte a agenda para o grupo recepção também e no grupo da recepção está
        // faltando marcar atendimento e o WhatsApp". A Agenda fica nos dois lugares (Recepção e Gestão).
        var recepcao = CatalogoV2.Areas.Single(a => a.Rotulo == "Recepção").Itens;
        foreach (var chave in new[] { "agenda", "atendimento", "whatsapp-crm" })
            Assert.Contains(chave, recepcao);
        Assert.Equal("Marcar atendimento", CatalogoV2.ItemDe("atendimento")!.Rotulo);
        Assert.Contains("v2-agenda", CatalogoV2.Areas.Single(a => a.Rotulo == "Gestão").Itens);
        // A Agenda da recepção abre o Dia primeiro, como no app Recepção.
        Assert.Equal("fila", CatalogoV2.ItemDe("agenda")!.Abas[0].Chave);
    }

    [Fact]
    public void Toda_chave_antiga_do_v2_abre_pela_busca_e_pelo_endereco()
    {
        // A chave continua existindo (como aba ou item oculto), com tela, mesmo quando mudou de setor.
        // 21/12/2026: as abas que saíram de Entradas e Saídas (A receber, A pagar, Caixa do dia, Quem me deve, Custo de receber).
        foreach (var chave in new[] { "fluxo-caixa", "contas", "campanhas", "origens-pacientes", "comissao-recuperacao", "painel-recepcao", "agenda", "equipe", "estoque", "precos-convenio",
                     "contas-receber", "contas-pagar", "caixa-do-dia", "inadimplencia", "custo-transacao", "fechamento-caixa",
                     "acessos", "auditoria", "documentos-emitidos", "guarda-prontuario", "faturamento-parametros", "ocupacao-especialidade",
                     "agenda-sem-evolucao", "folgas-ferias", "conformidade", "direcao-rentabilidade", "financeiro-recebimentos",
                     "direcao-dinheiro", "direcao-producao", "direcao-pacientes", "direcao-administracao", "financeiro-caixa", "financeiro-contas", "precos",
                     "recebiveis", "extrato-banco", "producao-atendimento", "projecao-caixa", "tendencias", "metas", "saude-pacientes",
                     "gestao-circuito", "gestao-apuracao", "demonstrativos-convenio", "prazos-convenio", "repasse-medico" })
        {
            // A Agenda é um item de abas (cada aba abre a sua tela): sem componente próprio, com abas.
            // A que saiu da Gestão (Caixa do dia, Quem me deve…) abre o destino, Contas a pagar/receber › Contas.
            var item = CatalogoV2.ItemDe(CatalogoV2.Destino(chave));
            Assert.True(item is not null && (item.Tela is not null || item.Abas.Length > 0), $"A chave antiga {chave} não abre nada.");
        }
    }

    /// <summary>
    /// Homologação do PR 108 (D23): o atalho é de uma tela que existe e não tem linha nem aba (senão seria a segunda
    /// porta, regra 1), mora num setor da barra e leva o nome da própria tela. O catálogo de antes não tem atalho.
    /// </summary>
    [Fact]
    public void Os_atalhos_do_v2_sao_telas_sem_linha_nem_aba_num_setor_da_barra()
    {
        var abas = CatalogoV2.Todos.Where(i => !i.Oculto).SelectMany(i => i.Abas).Select(a => a.Chave).ToHashSet();
        var atalhos = CatalogoV2.Todos.SelectMany(i => i.Atalhos.Select(a => (Setor: i, Atalho: a))).ToList();
        // 21/12/2026: Plano de contas e Fornecedores viraram atalhos de Contas a pagar/receber (Taxas e impostos saiu), e as
        // chaves do estoque que viraram chips (mínimo, validades, inventário) também são atalhos do setor.
        // Nova Gestão: a consulta de vez em quando (Desempenho, Auditoria do atendimento, Profissionais e salas) e os
        // recortes de Contas (a receber, a pagar), que os links de outras telas abrem. Ordem ordinal: a do Order() muda com a cultura.
        Assert.Equal(["auditoria-atendimento", "contas-pagar", "contas-receber", "equipe", "estoque-custo", "estoque-inventario",
                "estoque-materiais", "estoque-minimo", "estoque-validades", "fornecedores", "importar-pacientes", "indicadores", "plano-contas"],
            atalhos.Select(x => x.Atalho.Chave).Order(StringComparer.Ordinal));
        foreach (var (setor, atalho) in atalhos)
        {
            var tela = CatalogoV2.ItemDe(atalho.Chave)!;
            Assert.True(tela.Oculto && tela.Tela is not null, $"{atalho.Chave} não é tela sem linha na barra.");
            Assert.Equal(tela.Rotulo, atalho.Rotulo);
            Assert.DoesNotContain(atalho.Chave, abas);
            Assert.Contains(setor.Chave, CatalogoV2.Areas[0].Itens);
        }
        Assert.Empty(Catalogo.Todos.SelectMany(i => i.Atalhos));
    }

    [Fact]
    public void A_regra_da_chave_e_a_mesma_do_app()
    {
        // 21/12/2026: a v2 é o PADRÃO. Sem chave vale para todos; "desligado" volta ao menu de antes.
        Assert.True(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario(null, "ana"));
        Assert.True(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario("", "ana"));
        Assert.False(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario("desligado", "ana"));
        Assert.False(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario("v1", "ana"));
        Assert.True(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario("todos", "ana"));
        Assert.True(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario("ana; bia", "BIA"));
        Assert.False(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeParaUsuario("ana", "caio"));
    }

    /// <summary>
    /// Homologação do PR 108 (D21): a v2 é o menu do Gerente. Na web ela vale só para o perfil que vê a gestão
    /// inteira, como no app (só o Gerente Geral liga a v2), mesmo com a chave em "todos".
    /// </summary>
    [Fact]
    public void A_v2_na_web_vale_so_para_o_gerente_que_a_chave_alcanca()
    {
        foreach (var perfil in Enum.GetValues<PerfilAcesso>())
        {
            var gerente = perfil == PerfilAcesso.Gerente;
            Assert.Equal(gerente, Clinica.Application.Servicos.ChaveDoGerenteV2.ValeNaGestaoWeb("todos", "ana", perfil));
            Assert.Equal(gerente, Clinica.Application.Servicos.ChaveDoGerenteV2.ValeNaGestaoWeb("ana; bia", "ANA", perfil));
            Assert.Equal(gerente, Clinica.Application.Servicos.ChaveDoGerenteV2.ValeNaGestaoWeb(null, "ana", perfil));
            Assert.False(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeNaGestaoWeb("desligado", "ana", perfil));
            Assert.False(Clinica.Application.Servicos.ChaveDoGerenteV2.ValeNaGestaoWeb("bia", "ana", perfil));
        }
    }

    /// <summary>
    /// Homologação do PR 108 (D21): com a chave ligada para todos, a v2 abria pelo endereço, para a Recepção e
    /// para quem atende, telas da direção que o menu deles recusa, sem aviso. A web já não dá a v2 a eles, e a
    /// moldura, mesmo com a v2, não abre composto oculto nem aba de composto fora da área do perfil. Para cada
    /// perfil que não é o Gerente e cada chave dos dois catálogos: a v2 não abre o que a v1 recusa, e o
    /// endereço recusado traz o aviso e fica na tela inicial do perfil.
    /// </summary>
    [Fact]
    public void A_v2_nunca_abre_para_quem_nao_e_gerente_o_que_a_v1_recusa()
    {
        // Abas que a v2 levou da Gestão para o Relacionamento da Recepção: são da área (e a v2 não chega à Recepção).
        var relacionamentoDaV2 = new HashSet<string> { "campanhas", "origens-pacientes" };
        var chaves = Catalogo.Todos.Concat(CatalogoV2.Todos).Select(i => i.Chave).Distinct().OrderBy(c => c).ToList();
        foreach (var perfil in Enum.GetValues<PerfilAcesso>().Where(p => p != PerfilAcesso.Gerente))
        {
            var sessao = Sessao(perfil);
            var v1 = new MolduraDaGestao(Catalogo, sessao, () => { });
            var v2 = new MolduraDaGestao(CatalogoV2, sessao, () => { });
            foreach (var chave in chaves.Where(c => !v1.Conhece(c)))
            {
                if (perfil == PerfilAcesso.Recepcao && relacionamentoDaV2.Contains(chave)) continue;
                Assert.False(v2.Conhece(chave), $"{perfil}: a v2 abre {chave}, que a v1 recusa.");
                // Perfil sem gestão nem chega à moldura (o login o leva ao posto): não há tela inicial para ficar.
                if (Clinica.Application.Tablet.AcessoAoPortal.NaGestao(perfil) is null) continue;
                var pedida = new MolduraDaGestao(CatalogoV2, sessao, () => { }, telaInicial: chave);
                Assert.True(pedida.AvisoDeAbertura is not null, $"{perfil}: ?tela={chave} abriu {pedida.ChaveAtual} sem aviso.");
                Assert.Equal(v2.ChaveAtual, pedida.ChaveAtual);
            }
        }
    }

    [Theory]
    [InlineData(PerfilAcesso.Recepcao, "conformidade")]
    [InlineData(PerfilAcesso.Recepcao, "direcao-administracao")]
    [InlineData(PerfilAcesso.Recepcao, "importar-pacientes")]
    [InlineData(PerfilAcesso.Recepcao, "direcao-pacientes")]
    [InlineData(PerfilAcesso.Recepcao, "precos")]
    [InlineData(PerfilAcesso.Profissional, "conformidade")]
    public void Tela_da_direcao_pelo_endereco_nao_abre_na_v2_para_quem_atende(PerfilAcesso perfil, string tela)
    {
        // Os seis casos da homologação (F2.5): o aviso aparece e a pessoa fica na tela inicial dela.
        var m = new MolduraDaGestao(CatalogoV2, Sessao(perfil), () => { }, telaInicial: tela);
        Assert.NotNull(m.AvisoDeAbertura);
        Assert.Equal(Clinica.Application.Tablet.AcessoAoPortal.NaGestao(perfil)!.TelaInicial, m.ChaveAtual);
        // O Gerente abre a mesma tela, sem aviso.
        Assert.Null(new MolduraDaGestao(CatalogoV2, Sessao(PerfilAcesso.Gerente), () => { }, telaInicial: tela).AvisoDeAbertura);
    }

    /// <summary>
    /// Nova Gestão (21/12/2026): no catálogo que a Recepção usa, as telas novas da direção são ocultas e não são aba de
    /// nada, e a exceção da tela aberta por navegação (a ficha) as abria pelo endereço para quem tinha o bit (Profissionais
    /// com EditarAgenda, Faltas e pendências com VerAgenda). Nenhuma aba nem atalho dos setores da Gestão abre fora da área do perfil.
    /// </summary>
    [Theory]
    [InlineData(PerfilAcesso.Recepcao)]
    [InlineData(PerfilAcesso.Profissional)]
    [InlineData(PerfilAcesso.Psicologia)]
    public void Tela_nova_da_direcao_nao_abre_pelo_endereco_para_quem_nao_e_gerente(PerfilAcesso perfil)
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(perfil), () => { });
        var area = Clinica.Application.Tablet.AcessoAoPortal.NaGestao(perfil)!.Area;
        var daArea = Catalogo.Areas.Single(a => a.Rotulo == area).Itens
            .SelectMany(c => Catalogo.ItemDe(c)!.Abas.Select(a => a.Chave).Prepend(c)).ToHashSet();
        foreach (var chave in CatalogoV2.Areas[0].Itens.SelectMany(c => CatalogoV2.ItemDe(c)!.Abas.Concat(CatalogoV2.ItemDe(c)!.Atalhos)).Select(a => a.Chave).Where(c => !daArea.Contains(c)))
        {
            Assert.False(m.Conhece(chave), $"{perfil} abre {chave} pelo endereço.");
            Assert.NotNull(new MolduraDaGestao(Catalogo, Sessao(perfil), () => { }, telaInicial: chave).AvisoDeAbertura);
        }
    }
}
