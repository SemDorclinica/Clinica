using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// A busca da moldura (Ctrl+F) no Gerente v2 (dez/2026): os setores e as abas ganharam rótulos novos
/// ("Contas a pagar/receber", "Em aberto", "Equipe e repasse"), e a busca tem de achar cada um pelo nome que o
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
    /// que abre a tela da gestão, e a porta que sai para o posto. A porta passa a se chamar "Consultório".
    /// </summary>
    [Fact]
    public void Na_v2_a_porta_do_posto_se_chama_Consultorio_e_o_Meu_dia_fica_so_no_Clinico()
    {
        var sessao = SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente });
        var v2 = new MolduraDaGestao(CatalogoV2, sessao, () => { }, () => { }) { NavegacaoV2 = true };
        var porta = v2.Barra[^1];
        Assert.Equal("Consultório", porta.Rotulo);
        Assert.Equal("Consultório", porta.Direto?.Rotulo);
        Assert.Equal(MolduraDaGestao.ChaveDoPosto, porta.Direto?.Chave);
        Assert.DoesNotContain(v2.Barra, g => g.Direto?.Rotulo == "Meu dia");

        // Na navegação de sempre a porta segue "Meu dia".
        var v1 = new MolduraDaGestao(CatalogoDaGestao.Embutido(), sessao, () => { }, () => { });
        Assert.Equal("Meu dia", v1.Barra[^1].Rotulo);
    }

    [Fact]
    public void Todo_setor_da_barra_se_acha_pelo_rotulo_e_abre_na_primeira_aba()
    {
        var m = Gerente();
        foreach (var chave in CatalogoV2.Areas[0].Itens)
        {
            var setor = CatalogoV2.ItemDe(chave)!;
            m.TextoPesquisa = setor.Rotulo;
            var achado = m.ResultadosPesquisa.FirstOrDefault(r => (string?)r.Alvo == chave);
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
                // A mesma tela pode ser aba de dois setores (a Agenda); vale achá-la com UM deles no caminho.
                var achado = m.ResultadosPesquisa.FirstOrDefault(r => (string?)r.Alvo == aba.Chave);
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
        var achado = m.ResultadosPesquisa.FirstOrDefault(r => (string?)r.Alvo == chave);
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
    /// de vez em quando, que a busca acha com o setor no caminho e abre com as quatro abas à vista, nenhuma ativa.
    /// </summary>
    [Theory]
    [InlineData("Plano de contas", "plano-contas")]
    [InlineData("Fornecedores", "fornecedores")]
    public void Os_atalhos_das_contas_se_acham_pela_busca_e_abrem_no_setor(string busca, string chave)
    {
        var m = Gerente();
        m.TextoPesquisa = busca;
        var achado = m.ResultadosPesquisa.FirstOrDefault(r => (string?)r.Alvo == chave);
        Assert.True(achado is not null, $"A busca por “{busca}” não acha {chave}.");
        Assert.Equal("Contas a pagar/receber", achado.Caminho);
        m.AbrirResultado(achado);
        Assert.Equal(chave, m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.Equal("Contas a pagar/receber", Assert.Single(m.Barra.SelectMany(g => g.Itens), x => x.Ativo).Rotulo);
        Assert.Equal(["Em aberto", "Cartão", "Extrato do banco"], m.Abas.Select(a => a.Rotulo));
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
        var achado = Assert.Single(m.ResultadosPesquisa, r => (string?)r.Alvo == "importar-pacientes");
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
            // As telas inteiras de antes: os recortes delas são abas, e o nome de cada recorte acha a aba.
            ["estoque"] = "as abas de Estoque e compras", ["fluxo-caixa"] = "dentro da Projeção 90 dias",
            // 21/12/2026: os recortes de Contas (A receber, A pagar) deram lugar à tela inteira, a aba Em aberto, que
            // tem o filtro "Mostrar" (pagar e receber, só a pagar, só a receber).
            ["contas-receber"] = "a aba Em aberto", ["contas-pagar"] = "a aba Em aberto",
            // O Caixa saiu do menu e da busca; a chave segue abrindo a tela (os recibos da Central de documentos).
            // Quem me deve, Custo de receber, Caixa do dia, Fechamento de caixa e Taxas e impostos nem estão no
            // catálogo v2: a chave antiga abre Contas a pagar/receber (NavegacaoGerenteV2.Substituidas).
            ["caixa"] = "saiu do menu",
            // A chave antiga das Regras de repasse (21/12/2026): abre a MESMA tela da aba Repasse, que a busca acha.
            ["repasse-medico"] = "a aba Repasse",
        };
        var m = Gerente();
        var faltaram = new List<string>();
        foreach (var item in CatalogoV2.Todos.Where(i => i.Tela is not null && m.Conhece(i.Chave)).OrderBy(i => i.Chave))
        {
            // A tela do paciente e a ficha abrem COM um paciente (da lista, da agenda): sozinhas não mostram nada.
            if (item.Tela!.Name is "TelaDoPaciente" or "FichaDoBalcao" || foraDaBusca.ContainsKey(item.Chave)) continue;
            m.TextoPesquisa = item.Rotulo;
            if (!m.ResultadosPesquisa.Any(r => (string?)r.Alvo == item.Chave)) faltaram.Add($"{item.Rotulo} ({item.Chave})");
        }
        Assert.True(faltaram.Count == 0, "A busca não acha: " + string.Join("; ", faltaram));
    }

    /// <summary>
    /// Homologação de 21/12/2026 (2ª rodada): Fechamento de caixa, Quem me deve, Custo de receber, Caixa do dia e Taxas
    /// e impostos saem da busca e do menu, e o endereço antigo (um favorito, o link "Ver quem deve" da Mesa) abre a aba
    /// Em aberto de Contas a pagar/receber, com um recado dizendo por quê.
    /// </summary>
    [Theory]
    [InlineData("Fechamento de caixa", "fechamento-caixa")]
    [InlineData("Quem me deve", "inadimplencia")]
    [InlineData("Custo de receber", "custo-transacao")]
    [InlineData("Caixa do dia", "caixa-do-dia")]
    [InlineData("Taxas e impostos", "taxas")]
    public void As_telas_que_sairam_nao_se_acham_e_o_endereco_antigo_abre_contas_em_aberto(string nome, string chave)
    {
        var m = Gerente();
        m.TextoPesquisa = nome;
        Assert.DoesNotContain(m.ResultadosPesquisa, r => (string?)r.Alvo == chave || r.Rotulo == nome);
        Assert.DoesNotContain(m.Barra.SelectMany(g => g.Itens), x => x.Rotulo == nome);
        Assert.Null(CatalogoV2.ItemDe(chave));
        Assert.Equal("contas", CatalogoV2.Destino(chave));

        // Pela navegação (o link da Mesa): abre a aba Em aberto, sem erro.
        Assert.True(m.Conhece(chave));
        m.Navegar(chave);
        Assert.Equal("contas", m.ChaveAtual);
        Assert.Null(m.FalhaDaTela);
        Assert.Equal("Em aberto", Assert.Single(m.Abas, a => a.Ativa).Rotulo);

        // Pelo endereço (?tela=): o mesmo lugar, um recado informativo, e nenhum aviso de "tela não encontrada".
        var peloEndereco = new MolduraDaGestao(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }, telaInicial: chave) { NavegacaoV2 = true };
        Assert.Equal("contas", peloEndereco.ChaveAtual);
        Assert.Null(peloEndereco.AvisoDeAbertura);
        Assert.Equal(MolduraDaGestao.RecadoDeTelaQueSaiu("Contas a pagar/receber"), peloEndereco.RecadoDeAbertura);
        Assert.Contains("Em aberto", peloEndereco.RecadoDeAbertura);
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
}
