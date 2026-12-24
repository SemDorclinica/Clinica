using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// A busca da moldura ("Ir para ou fazer", Ctrl K e Ctrl+F) no Gerente v2 (dez/2026): os setores e as abas ganharam rótulos novos
/// ("Contas a pagar/receber", "Conferir", "Equipe e repasse"), e a busca tem de achar cada um pelo nome que o
/// menu MOSTRA — senão a pessoa lê o rótulo na barra, digita e não encontra.
/// </summary>
public sealed class BuscaDaMolduraV2Tests
{
    private static readonly CatalogoDaGestao CatalogoV2 = CatalogoDaGestao.EmbutidoV2();

    private static MolduraDaGestao Gerente()
        => new(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }) { NavegacaoV2 = true };

    /// <summary>
    /// D70 (homologação 19/12/2026, F11.3): na v2, quem também atende via dois "Meu dia" na barra — o do Clínico,
    /// que abre a tela da gestão, e a porta que sai para o posto. Desde 21/12/2026 (nova Gestão) a porta é a PRIMEIRA
    /// linha do Clínico, "Abrir o consultório": a barra fica com as três áreas, numa linha só.
    /// </summary>
    [Fact]
    public void Na_v2_a_porta_do_posto_e_a_primeira_linha_do_Clinico_e_o_Meu_dia_fica_so_no_Clinico()
    {
        var sessao = SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente });
        var abriu = 0;
        var v2 = new MolduraDaGestao(CatalogoV2, sessao, () => { }, () => abriu++) { NavegacaoV2 = true };
        Assert.Equal(["Gestão", "Recepção", "Clínico"], v2.Barra.Select(g => g.Rotulo));
        var porta = v2.Barra[^1].Itens[0];
        Assert.Equal("Abrir o consultório", porta.Rotulo);
        Assert.Equal(MolduraDaGestao.ChaveDoPosto, porta.Chave);
        Assert.DoesNotContain(v2.Barra, g => g.Direto is not null);
        v2.Navegar(MolduraDaGestao.ChaveDoPosto);
        Assert.Equal(1, abriu);
        // Sem o posto, a linha não existe.
        Assert.DoesNotContain(Gerente().Barra.SelectMany(g => g.Itens), i => i.Chave == MolduraDaGestao.ChaveDoPosto);
    }

    /// <summary>
    /// D70, reaberto em 23/12/2026: no menu de sempre a porta ainda se chamava "Meu dia", o nome da tela do Clínico,
    /// e a busca não a achava em nenhum dos dois menus. Um nome só, na barra e na busca, para todo perfil da gestão.
    /// </summary>
    [Theory]
    [InlineData(PerfilAcesso.Gerente, false)]
    [InlineData(PerfilAcesso.Gerente, true)]
    [InlineData(PerfilAcesso.Recepcao, false)]
    [InlineData(PerfilAcesso.Recepcao, true)]
    [InlineData(PerfilAcesso.Profissional, false)]
    [InlineData(PerfilAcesso.Profissional, true)]
    [InlineData(PerfilAcesso.Psicologia, false)]
    [InlineData(PerfilAcesso.Psicologia, true)]
    public void D70_a_porta_do_posto_se_chama_Abrir_o_consultorio_nos_dois_menus_e_na_busca(PerfilAcesso perfil, bool v2)
    {
        var sessao = SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = perfil });
        var catalogo = v2 ? CatalogoV2 : CatalogoDaGestao.Embutido();
        var abriu = 0;
        var m = new MolduraDaGestao(catalogo, sessao, () => { }, () => abriu++) { NavegacaoV2 = v2 };

        // Na barra: uma porta, com o nome dela no botão direto e na linha do menu.
        var daBarra = m.Barra.SelectMany(g => g.Direto is { } d ? g.Itens.Append(d) : g.Itens).ToList();
        Assert.Equal("Abrir o consultório", Assert.Single(daBarra, i => i.Chave == MolduraDaGestao.ChaveDoPosto).Rotulo);
        Assert.DoesNotContain(m.Barra, g => g.Rotulo == "Meu dia");

        // Na busca: sem acento e pelo pedaço do nome; escolher sai para o posto, sem trocar a tela da gestão.
        var antes = m.ChaveAtual;
        m.TextoPesquisa = "consultorio";
        var porta = Assert.Single(m.ResultadosPesquisa, r => (string?)r.Alvo == MolduraDaGestao.ChaveDoPosto);
        Assert.Equal("Abrir o consultório", porta.Rotulo);
        m.AbrirResultado(porta);
        Assert.Equal(1, abriu);
        Assert.Equal(antes, m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);

        // "Meu dia" é só a tela do Clínico: a busca nunca leva dali ao posto.
        m.TextoPesquisa = "meu dia";
        Assert.DoesNotContain(m.ResultadosPesquisa, r => (string?)r.Alvo == MolduraDaGestao.ChaveDoPosto);
        Assert.Equal(perfil != PerfilAcesso.Recepcao, m.ResultadosPesquisa.Any(r => (string?)r.Alvo == "consultorio-meu-dia"));

        // Sem o posto, a busca não oferece a porta.
        var semPosto = new MolduraDaGestao(catalogo, sessao, () => { }) { NavegacaoV2 = v2, TextoPesquisa = "abrir o consultorio" };
        Assert.DoesNotContain(semPosto.ResultadosPesquisa, r => (string?)r.Alvo == MolduraDaGestao.ChaveDoPosto);
    }

    /// <summary>D70: no Clínico do menu novo a tela "Meu dia" continua "Meu dia", logo abaixo da porta.</summary>
    [Fact]
    public void D70_o_Meu_dia_do_Clinico_continua_com_o_nome_dele()
    {
        var sessao = SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente });
        var m = new MolduraDaGestao(CatalogoV2, sessao, () => { }, () => { }) { NavegacaoV2 = true };
        var clinico = m.Barra.Single(g => g.Rotulo == "Clínico");
        Assert.Equal("Meu dia", Assert.Single(clinico.Itens, i => i.Chave == "consultorio-meu-dia").Rotulo);
    }

    /// <summary>Nova Gestão (21/12/2026): o menu Gestão em quatro colunas, cada setor numa só, com a linha do que há dentro.</summary>
    [Fact]
    public void O_menu_Gestao_tem_quatro_colunas_e_so_ele()
    {
        var m = Gerente();
        var gestao = m.Barra.Single(g => g.Rotulo == "Gestão");
        Assert.Equal(new[] { "Convênios e repasse", "Dinheiro", "Direção", "Operação" }.Order(), gestao.Itens.Select(i => i.Coluna!).Distinct().Order());
        Assert.All(gestao.Itens, i => Assert.False(string.IsNullOrWhiteSpace(i.Coluna) || string.IsNullOrWhiteSpace(i.Descricao), i.Rotulo));
        Assert.Equal(["v2-agenda", "v2-estoque", "v2-administracao"], gestao.Itens.Where(i => i.Coluna == "Operação").Select(i => i.Chave));
        Assert.All(m.Barra.Where(g => g.Rotulo != "Gestão").SelectMany(g => g.Itens), i => Assert.Null(i.Coluna));
    }

    /// <summary>Ctrl K: a ação aparece em cima, abre a tela que a resolve e leva o pedido do formulário.</summary>
    [Theory]
    [InlineData("receber compra", "receber-compra", "estoque-compras")]
    [InlineData("compra", "receber-compra", "estoque-compras")]
    [InlineData("contagem", "contar-estoque", "estoque-movimentos")]
    [InlineData("perda", "lancar-movimento", "estoque-movimentos")]
    [InlineData("funcionario", "nova-pessoa", "pessoas-acessos")]
    [InlineData("ferias", "lancar-folga", "agenda-semana-equipe")]
    public void A_busca_acha_a_acao_e_abre_a_tela_com_o_pedido(string busca, string acao, string tela)
    {
        string? pedido = null;
        var m = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }) { NavegacaoV2 = true, PedirAcao = id => pedido = id };
        Assert.True(m.BuscaComAcoes);
        m.TextoPesquisa = busca;
        var achada = m.ResultadosPesquisa.First(r => r.Acao && r.Alvo is CatalogoDaGestao.Acao a && a.Id == acao);
        m.AbrirResultado(achada);
        Assert.Equal(tela, m.ChaveAtual);
        Assert.Equal(acao, pedido);
        Assert.Equal("", m.TextoPesquisa);
        Assert.Null(m.FalhaDaTela);
    }

    [Fact]
    public void Acao_sem_permissao_nao_aparece_e_toda_acao_tem_tela_numa_aba_ou_atalho()
    {
        // Quem não alcança o Estoque nem as Pessoas não vê "Receber compra" nem "Nova pessoa".
        var recepcao = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 8, Nome = "Balcão", Login = "balcao", Perfil = PerfilAcesso.Recepcao }),
            () => { }) { NavegacaoV2 = true };
        foreach (var busca in new[] { "receber compra", "nova pessoa", "importar pacientes" })
        {
            recepcao.TextoPesquisa = busca;
            Assert.DoesNotContain(recepcao.ResultadosPesquisa, r => r.Acao);
        }
        Assert.NotEmpty(CatalogoV2.Acoes);
        foreach (var a in CatalogoV2.Acoes) Assert.NotNull(CatalogoV2.ItemDe(a.Tela)?.Tela);
        Assert.Empty(CatalogoDaGestao.Embutido().Acoes);
    }

    /// <summary>As telas que viraram parte de outra (21/12/2026): o endereço antigo abre a aba nova, com o recado.</summary>
    [Theory]
    [InlineData("acessos", "pessoas-acessos", "Administração", "Pessoas e acessos")]
    [InlineData("auditoria", "registros", "Administração", "Registros")]
    [InlineData("documentos-emitidos", "registros", "Administração", "Registros")]
    [InlineData("guarda-prontuario", "registros", "Administração", "Registros")]
    [InlineData("faturamento-parametros", "configuracoes", "Administração", "Configurações")]
    [InlineData("ocupacao-especialidade", "ocupacao-agenda", "Agenda", "Ocupação")]
    [InlineData("agenda-sem-evolucao", "agenda-pendencias", "Agenda", "Faltas e pendências")]
    [InlineData("folgas-ferias", "agenda-semana-equipe", "Agenda", "Equipe na semana")]
    // Áreas Dinheiro, Direção e Convênios e repasse.
    [InlineData("recebiveis", "contas-conferir", "Contas a pagar/receber", "Conferir")]
    [InlineData("extrato-banco", "contas-conferir", "Contas a pagar/receber", "Conferir")]
    [InlineData("financeiro-recebimentos", "contas-conferir", "Contas a pagar/receber", "Conferir")]
    [InlineData("producao-atendimento", "resultado", "Resultados", "Resultado do mês")]
    [InlineData("rentabilidade-convenio", "resultado", "Resultados", "Resultado do mês")]
    [InlineData("direcao-rentabilidade", "resultado", "Resultados", "Resultado do mês")]
    [InlineData("projecao-caixa", "previsao-recebimento", "Resultados", "Previsão de recebimento")]
    [InlineData("fluxo-caixa", "previsao-recebimento", "Resultados", "Previsão de recebimento")]
    [InlineData("metas", "indicadores-metas", "Resultados", "Indicadores e metas")]
    [InlineData("tendencias", "indicadores-metas", "Resultados", "Indicadores e metas")]
    [InlineData("saude-pacientes", "indicadores-metas", "Resultados", "Indicadores e metas")]
    [InlineData("margem-por-sessao", "indicadores-metas", "Resultados", "Indicadores e metas")]
    [InlineData("gestao-previsao-convenio", "convenios-a-receber", "Convênios", "A receber")]
    [InlineData("gestao-circuito", "convenios-a-receber", "Convênios", "A receber")]
    [InlineData("gestao-apuracao", "convenios-a-receber", "Convênios", "A receber")]
    [InlineData("demonstrativos-convenio", "convenios-a-receber", "Convênios", "A receber")]
    [InlineData("precos-convenio", "precos-e-prazos", "Convênios", "Preços e prazos")]
    [InlineData("prazos-convenio", "precos-e-prazos", "Convênios", "Preços e prazos")]
    [InlineData("repasse-medico", "valores-do-repasse", "Equipe e repasse", "Valores do repasse")]
    [InlineData("conformidade", "registros", "Administração", "Registros")]
    public void O_endereco_antigo_abre_a_aba_nova(string antiga, string nova, string setor, string aba)
    {
        var m = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }, telaInicial: antiga) { NavegacaoV2 = true };
        Assert.Equal(nova, m.ChaveAtual);
        Assert.Null(m.AvisoDeAbertura);
        Assert.Equal(setor, m.TituloTela);
        Assert.Equal(aba, Assert.Single(m.Abas, a => a.Ativa).Rotulo);
        Assert.Equal(MolduraDaGestao.RecadoDeTelaQueSaiu(setor, aba), m.RecadoDeAbertura);
    }

    /// <summary>
    /// D216 (homologação de 21/12/2026): a pauta da Visão geral dizia "Contas a pagar/receber" e abria uma tela escondida,
    /// sem setor aceso na barra. Todo assunto abre uma tela que existe, dentro do lugar que o item nomeia.
    /// </summary>
    [Theory]
    [MemberData(nameof(Assuntos))]
    public void Todo_item_da_pauta_abre_com_o_lugar_que_ele_nomeia_aceso(AssuntoDirecao assunto)
    {
        var (chave, _, modulo) = MesaDaDirecaoNaTela.Destino(assunto);
        var m = Gerente();
        Assert.True(m.Conhece(chave), $"{assunto}: a moldura não conhece {chave}");
        m.Navegar(chave);
        Assert.Null(m.FalhaDaTela);
        var grupo = Assert.Single(m.Barra, g => g.Itens.Any(i => i.Ativo));
        Assert.Contains(modulo, new[] { m.TituloTela, grupo.Rotulo });
    }

    public static TheoryData<AssuntoDirecao> Assuntos()
    {
        var dados = new TheoryData<AssuntoDirecao>();
        foreach (var a in Enum.GetValues<AssuntoDirecao>()) dados.Add(a);
        return dados;
    }

    [Fact]
    public void Todo_setor_da_barra_se_acha_pelo_rotulo_e_abre_na_primeira_aba()
    {
        var m = Gerente();
        foreach (var chave in CatalogoV2.Areas[0].Itens)
        {
            var setor = CatalogoV2.ItemDe(chave)!;
            m.TextoPesquisa = setor.Rotulo;
            var achado = m.ResultadosPesquisa.FirstOrDefault(r => (r.Alvo as string) == chave);
            Assert.True(achado is not null, $"A busca por “{setor.Rotulo}” não acha o setor.");
            m.AbrirResultado(achado);
            Assert.Equal(setor.Rotulo, m.TituloTela);
            Assert.Equal("", m.TextoPesquisa);
        }
    }

    [Fact]
    public void Toda_aba_dos_setores_se_acha_pelo_rotulo_com_o_setor_no_caminho_e_abre_ativa()
    {
        var m = Gerente();
        var faltaram = new List<string>();
        foreach (var chave in CatalogoV2.Areas[0].Itens)
        {
            var setor = CatalogoV2.ItemDe(chave)!;
            foreach (var aba in setor.Abas)
            {
                m.TextoPesquisa = aba.Rotulo;
                // O setor de uma aba só com o mesmo nome (a Visão geral) é UMA linha: o próprio setor.
                if (setor.Abas.Length == 1 && aba.Rotulo == setor.Rotulo)
                {
                    m.AbrirResultado(Assert.Single(m.ResultadosPesquisa, r => (r.Alvo as string) == chave));
                    Assert.Equal(aba.Chave, m.ChaveAtual);
                    m.TextoPesquisa = aba.Rotulo;
                    Assert.DoesNotContain(m.ResultadosPesquisa, r => (r.Alvo as string) == aba.Chave);
                    continue;
                }
                // A mesma tela pode ser aba de dois setores (a Agenda); vale achá-la com UM deles no caminho.
                var achado = m.ResultadosPesquisa.FirstOrDefault(r => (r.Alvo as string) == aba.Chave);
                if (achado is null || achado.Caminho is null) { faltaram.Add($"{setor.Rotulo} › {aba.Rotulo}"); continue; }
                m.AbrirResultado(achado);
                Assert.Equal(aba.Chave, m.ChaveAtual);
                // Abre no lugar que o resultado nomeia: a área marcada na barra é a do caminho, e a aba acesa tem o
                // nome que a pessoa leu ("Ocupação" da Agenda da Gestão não abre como "Visão geral" da Recepção).
                Assert.Equal(achado.Caminho, Assert.Single(m.Barra.SelectMany(g => g.Itens), x => x.Ativo).Rotulo);
                if (m.Abas.Count > 0) Assert.Equal(achado.Rotulo, Assert.Single(m.Abas, a => a.Ativa).Rotulo);
            }
        }
        Assert.True(faltaram.Count == 0, "A busca não acha: " + string.Join("; ", faltaram));
    }

    /// <summary>
    /// Homologação do PR 108 (D23): "Materiais dos atendimentos" e "Custo por sessão" não são abas
    /// de Estoque e compras e só abriam pelo endereço: nenhuma aba, nenhuma linha, nenhum resultado na busca.
    /// Agora são atalhos do setor: a busca as acha com o setor no caminho, e elas abrem com o setor aceso e as
    /// abas dele à vista, nenhuma ativa (a tela não é uma delas). A volta é pela aba.
    /// </summary>
    [Theory]
    [InlineData("Materiais dos atendimentos", "estoque-materiais")]
    [InlineData("materiais", "estoque-materiais")]
    [InlineData("Custo por sessão", "estoque-custo")]
    [InlineData("custo por sessao", "estoque-custo")]
    // 21/12/2026: as abas que viraram chips seguem se achando pelo nome de antes, e abrem no setor.
    [InlineData("Abaixo do mínimo", "estoque-minimo")]
    [InlineData("Validades", "estoque-validades")]
    [InlineData("Inventário do estoque", "estoque-inventario")]
    public void Os_atalhos_do_estoque_se_acham_pela_busca_e_abrem_no_setor(string busca, string chave)
    {
        var m = Gerente();
        m.TextoPesquisa = busca;
        var achado = m.ResultadosPesquisa.FirstOrDefault(r => (r.Alvo as string) == chave);
        Assert.True(achado is not null, $"A busca por “{busca}” não acha {chave}.");
        Assert.Equal("Estoque e compras", achado.Caminho);
        m.AbrirResultado(achado);
        Assert.Equal(chave, m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.Equal("Estoque e compras", m.TituloTela);
        Assert.Equal("Estoque e compras", Assert.Single(m.Barra.SelectMany(g => g.Itens), x => x.Ativo).Rotulo);
        // 21/12/2026 (Lucas: "no máximo 3 em estoque e compras"): Estoque, Movimentos e Compras.
        Assert.Equal(["Estoque", "Movimentos", "Compras"], m.Abas.Select(a => a.Rotulo));
        Assert.DoesNotContain(m.Abas, a => a.Ativa);
        m.SelecionarAba(m.Abas.ToList().FindIndex(a => a.Rotulo == "Movimentos"));
        Assert.Equal("estoque-movimentos", m.ChaveAtual);
        Assert.Equal("Movimentos", Assert.Single(m.Abas, a => a.Ativa).Rotulo);
    }

    /// <summary>
    /// 21/12/2026: Plano de contas, Fornecedores e Taxas e impostos saíram das abas (Lucas: "diminuindo ainda mais
    /// as subabas retirando aquilo de taxas e impostos") e são atalhos de Contas a pagar/receber: cadastro e consulta
    /// de vez em quando, que a busca acha com o setor no caminho e abre com as abas à vista, nenhuma ativa. Os recortes
    /// A receber e A pagar da tela Contas também: é onde caem os links das outras telas.
    /// </summary>
    [Theory]
    [InlineData("Plano de contas", "plano-contas")]
    [InlineData("Fornecedores", "fornecedores")]
    [InlineData("Contas a receber", "contas-receber")]
    [InlineData("Contas a pagar", "contas-pagar")]
    public void Os_atalhos_das_contas_se_acham_pela_busca_e_abrem_no_setor(string busca, string chave)
    {
        var m = Gerente();
        m.TextoPesquisa = busca;
        var achado = m.ResultadosPesquisa.FirstOrDefault(r => (r.Alvo as string) == chave);
        Assert.True(achado is not null, $"A busca por “{busca}” não acha {chave}.");
        Assert.Equal("Contas a pagar/receber", achado.Caminho);
        m.AbrirResultado(achado);
        Assert.Equal(chave, m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.Equal("Contas a pagar/receber", Assert.Single(m.Barra.SelectMany(g => g.Itens), x => x.Ativo).Rotulo);
        Assert.Equal(["Hoje", "Contas", "Conferir"], m.Abas.Select(a => a.Rotulo));
        Assert.DoesNotContain(m.Abas, a => a.Ativa);
    }

    /// <summary>D23: o atalho aberto pelo botão da aba Movimentos, ou pelo endereço (o F5), fica no mesmo lugar.</summary>
    [Theory]
    [InlineData("estoque-materiais")]
    [InlineData("estoque-custo")]
    public void O_atalho_aberto_pela_navegacao_ou_pelo_endereco_fica_no_setor(string chave)
    {
        var pelaNavegacao = Gerente();
        pelaNavegacao.Navegar("estoque-movimentos");
        pelaNavegacao.Navegar(chave);
        var peloEndereco = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }, telaInicial: chave) { NavegacaoV2 = true };
        Assert.Null(peloEndereco.AvisoDeAbertura);
        foreach (var m in new[] { pelaNavegacao, peloEndereco })
        {
            Assert.Equal(chave, m.ChaveAtual);
            Assert.Equal("Estoque e compras", Assert.Single(m.Barra.SelectMany(g => g.Itens), x => x.Ativo).Rotulo);
            Assert.DoesNotContain(m.Abas, a => a.Ativa);
        }
    }

    /// <summary>
    /// D23: a Importação de pacientes saiu das abas da Administração para "seguir pela busca" (rev. 6), e a busca
    /// não a achava. É atalho da Administração: abre com o setor aceso e nenhuma aba ativa.
    /// </summary>
    [Fact]
    public void A_importacao_de_pacientes_se_acha_pela_busca_na_administracao()
    {
        var m = Gerente();
        m.TextoPesquisa = "Importar pacientes";
        var achado = Assert.Single(m.ResultadosPesquisa, r => (r.Alvo as string) == "importar-pacientes");
        Assert.Equal("Administração", achado.Caminho);
        m.AbrirResultado(achado);
        Assert.Equal("importar-pacientes", m.ChaveAtual);
        Assert.Equal("Administração", Assert.Single(m.Barra.SelectMany(g => g.Itens), x => x.Ativo).Rotulo);
        Assert.DoesNotContain(m.Abas, a => a.Ativa);
    }

    /// <summary>
    /// D23: o mapa da v2 promete que toda tela continua abrindo pela busca e pelo endereço, e duas telas do
    /// estoque só abriam pelo endereço sem que nenhuma rede visse. Toda tela do catálogo v2 que o Gerente
    /// alcança se acha pelo próprio nome, ou está aqui com o motivo.
    /// </summary>
    [Fact]
    public void Toda_tela_que_o_gerente_alcanca_se_acha_pelo_proprio_nome()
    {
        var foraDaBusca = new Dictionary<string, string>
        {
            // A tela inteira de antes: os recortes dela são abas, e o nome de cada recorte acha a aba.
            ["estoque"] = "as abas de Estoque e compras",
            // Uma aba só, com o nome do setor: a busca mostra o setor, uma linha.
            ["painel-direcao"] = "o setor Visão geral",
            // O Caixa saiu do menu e da busca; a chave segue abrindo a tela (os recibos da Central de documentos).
            // Quem me deve, Custo de receber, Caixa do dia, Fechamento de caixa e Taxas e impostos nem estão no
            // catálogo v2: a chave antiga abre Contas, ou as Configurações no caso das Taxas (NavegacaoGerenteV2.Substituidas).
            ["caixa"] = "saiu do menu",
        };
        var m = Gerente();
        var faltaram = new List<string>();
        foreach (var item in CatalogoV2.Todos.Where(i => i.Tela is not null && m.Conhece(i.Chave)).OrderBy(i => i.Chave))
        {
            // A tela do paciente e a ficha abrem COM um paciente (da lista, da agenda): sozinhas não mostram nada.
            if (item.Tela!.Name is "TelaDoPaciente" or "FichaDoBalcao" || foraDaBusca.ContainsKey(item.Chave)) continue;
            m.TextoPesquisa = item.Rotulo;
            if (!m.ResultadosPesquisa.Any(r => (r.Alvo as string) == item.Chave)) faltaram.Add($"{item.Rotulo} ({item.Chave})");
        }
        Assert.True(faltaram.Count == 0, "A busca não acha: " + string.Join("; ", faltaram));
    }

    /// <summary>
    /// Homologação de 21/12/2026 (2ª rodada): Fechamento de caixa, Quem me deve, Custo de receber e Caixa do dia
    /// saem da busca e do menu, e o endereço antigo (um favorito, o link "Ver quem deve" da Mesa) abre a aba
    /// Contas de Contas a pagar/receber, com um recado dizendo por quê. O nome de antes, na busca, leva a Contas.
    /// </summary>
    [Theory]
    [InlineData("Fechamento de caixa", "fechamento-caixa")]
    [InlineData("Quem me deve", "inadimplencia")]
    [InlineData("Custo de receber", "custo-transacao")]
    [InlineData("Caixa do dia", "caixa-do-dia")]
    public void As_telas_que_sairam_nao_se_acham_e_o_endereco_antigo_abre_contas(string nome, string chave)
    {
        var m = Gerente();
        m.TextoPesquisa = nome;
        Assert.DoesNotContain(m.ResultadosPesquisa, r => (r.Alvo as string) == chave || r.Rotulo == nome);
        Assert.DoesNotContain(m.Barra.SelectMany(g => g.Itens), x => x.Rotulo == nome);
        Assert.Null(CatalogoV2.ItemDe(chave));
        Assert.Equal("contas", CatalogoV2.Destino(chave));

        // Pela navegação (o link da Visão geral): abre a aba Contas, sem erro.
        Assert.True(m.Conhece(chave));
        m.Navegar(chave);
        Assert.Equal("contas", m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.Equal("Contas", Assert.Single(m.Abas, a => a.Ativa).Rotulo);

        // Pelo endereço (?tela=): o mesmo lugar, um recado informativo, e nenhum aviso de "tela não encontrada".
        var peloEndereco = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }, telaInicial: chave) { NavegacaoV2 = true };
        Assert.Equal("contas", peloEndereco.ChaveAtual);
        Assert.Null(peloEndereco.AvisoDeAbertura);
        Assert.Equal(MolduraDaGestao.RecadoDeTelaQueSaiu("Contas a pagar/receber", "Contas"), peloEndereco.RecadoDeAbertura);
        Assert.Contains("na aba Contas", peloEndereco.RecadoDeAbertura);
    }

    /// <summary>
    /// 22/12/2026: sem as "Taxas e impostos" ninguém cadastrava a maquininha que o cartão exige. O endereço antigo abre as
    /// Configurações e leva o pedido da seção, tanto na navegação quanto na abertura pelo endereço; o Ctrl K a cadastra.
    /// </summary>
    [Fact]
    public void As_taxas_abrem_as_Configuracoes_na_secao_das_maquininhas()
    {
        Assert.Null(CatalogoV2.ItemDe("taxas"));
        Assert.Equal("configuracoes", CatalogoV2.Destino("taxas"));
        var pedidos = new List<string>();
        MolduraDaGestao Nova(string? inicial, PerfilAcesso perfil = PerfilAcesso.Gerente, Permissao negadas = Permissao.Nenhuma) => new(CatalogoV2,
            SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = perfil, PermissoesNegadas = negadas }),
            () => { }, telaInicial: inicial) { NavegacaoV2 = true, PedirAcao = pedidos.Add };

        var m = Nova(null);
        Assert.Empty(pedidos);
        m.Navegar("taxas");
        Assert.Equal("configuracoes", m.ChaveAtual);
        Assert.Equal("Configurações", Assert.Single(m.Abas, a => a.Ativa).Rotulo);
        Assert.Equal(["taxas"], pedidos);

        pedidos.Clear();
        var peloEndereco = Nova("taxas");
        Assert.Equal("configuracoes", peloEndereco.ChaveAtual);
        Assert.Equal(["taxas"], pedidos);
        Assert.Contains("na aba Configurações", peloEndereco.RecadoDeAbertura);

        pedidos.Clear();
        m.TextoPesquisa = "maquininha";
        m.AbrirResultado(m.ResultadosPesquisa.First(r => r.Acao));
        Assert.Equal("configuracoes", m.ChaveAtual);
        Assert.Equal(["nova-maquininha"], pedidos);

        // A permissão de antes: ver o financeiro basta para chegar; cadastrar pede o editar; a Recepção não chega.
        var soVe = Nova("taxas", negadas: Permissao.GerenciarUsuarios | Permissao.ConfigurarFaturamento | Permissao.EditarFinanceiro);
        Assert.Equal("configuracoes", soVe.ChaveAtual);
        soVe.TextoPesquisa = "maquininha";
        Assert.DoesNotContain(soVe.ResultadosPesquisa, r => r.Acao);
        Assert.False(Nova(null, PerfilAcesso.Recepcao).Conhece("taxas"));
    }

    /// <summary>O endereço de uma tela que existe não ganha recado; o Caixa (recibos da Central de documentos) segue abrindo.</summary>
    [Fact]
    public void O_caixa_segue_abrindo_pela_chave_e_endereco_comum_nao_ganha_recado()
    {
        var m = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }, telaInicial: "caixa") { NavegacaoV2 = true };
        Assert.Equal("caixa", m.ChaveAtual);
        Assert.Null(m.RecadoDeAbertura);
        Assert.Null(m.AvisoDeAbertura);
        Assert.Equal("caixa", CatalogoV2.Destino("caixa"));
        // O catálogo de sempre (sem Gerente v2) não tem substituição.
        Assert.Equal("inadimplencia", CatalogoDaGestao.Embutido().Destino("inadimplencia"));
        Assert.NotNull(CatalogoDaGestao.Embutido().ItemDe("inadimplencia"));
    }

    /// <summary>
    /// O rodapé do menu promete: "escreva o nome, mesmo o antigo". O nome de cada tela que virou parte de outra acha a
    /// tela que ficou com o assunto.
    /// </summary>
    [Theory]
    [InlineData("Mesa da direção", "v2-visao-geral")]
    [InlineData("Quem me deve", "contas")]
    [InlineData("Taxas e impostos", "configuracoes")]
    [InlineData("Recebíveis de cartão", "contas-conferir")]
    [InlineData("Extrato do banco", "contas-conferir")]
    [InlineData("Produção pela tabela", "resultado")]
    [InlineData("Rentabilidade por convênio", "resultado")]
    [InlineData("Caixa dos próximos 90 dias", "previsao-recebimento")]
    [InlineData("Fluxo de caixa", "previsao-recebimento")]
    [InlineData("Tendências", "indicadores-metas")]
    [InlineData("Metas", "indicadores-metas")]
    [InlineData("Saúde dos pacientes", "indicadores-metas")]
    [InlineData("Margem por sessão", "indicadores-metas")]
    [InlineData("Demonstrativos", "convenios-a-receber")]
    [InlineData("Conferência do circuito", "convenios-a-receber")]
    [InlineData("Apuração", "convenios-a-receber")]
    [InlineData("Tabela de preço por convênio", "precos-e-prazos")]
    [InlineData("Prazo de pagamento por operadora", "precos-e-prazos")]
    [InlineData("Regras de repasse", "valores-do-repasse")]
    public void O_nome_antigo_acha_a_tela_nova(string nome, string chave)
    {
        var m = Gerente();
        m.TextoPesquisa = nome;
        var achado = m.ResultadosPesquisa.FirstOrDefault(r => (r.Alvo as string) == chave);
        Assert.True(achado is not null, $"A busca por “{nome}” não acha {chave}.");
        m.AbrirResultado(achado);
        Assert.Null(m.FalhaDaTela);
    }

    /// <summary>O redirecionamento não fura a permissão: sem o bit do destino, a chave antiga recusa e avisa, com o nome da tela nova.</summary>
    [Fact]
    public void A_chave_antiga_nao_abre_o_destino_que_o_acesso_nao_alcanca()
    {
        foreach (var antiga in new[] { "inadimplencia", "recebiveis", "metas", "gestao-circuito", "repasse-medico", "acessos", "auditoria", "conformidade" })
        {
            var sessao = SessaoUsuario.Fotografar(new UsuarioSistema { Id = 8, Nome = "Balcão", Login = "balcao", Perfil = PerfilAcesso.Recepcao });
            var m = new MolduraDaGestao(CatalogoV2, sessao, () => { }, telaInicial: antiga) { NavegacaoV2 = true };
            var nome = CatalogoV2.ItemDe(CatalogoV2.Destino(antiga))!.Rotulo;
            Assert.False(m.Conhece(antiga), antiga);
            Assert.Null(m.RecadoDeAbertura);
            Assert.Contains($"“{nome}”", m.AvisoDeAbertura);
            var avisos = new Clinica.Ui.Blazor.Hospedagem.Notificacoes();
            var limpa = new MolduraDaGestao(CatalogoV2, sessao, () => { }) { NavegacaoV2 = true };
            limpa.Ligar(avisos);
            limpa.AvisarForaDoPerfil(antiga);
            Assert.Contains(avisos.Ativas, n => n.Texto.Contains($"“{nome}”", StringComparison.Ordinal));
        }
    }
}
