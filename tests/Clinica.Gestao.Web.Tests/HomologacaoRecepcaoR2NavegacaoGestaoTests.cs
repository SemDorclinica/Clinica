using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Componentes;
using Clinica.Gestao.Web.Hospedagem;
using Clinica.Ui.Blazor.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// Homologação da Recepção R2 — lote "navegação" (dez/2026), a metade da moldura da gestão web:
/// ordem do menu, tela fora do perfil pelo endereço, busca e Sair que falha. As regras da
/// Application estão em Clinica.Tests/HomologacaoRecepcaoR2NavegacaoTests.
/// </summary>
public sealed class HomologacaoRecepcaoR2NavegacaoGestaoTests
{
    private static readonly CatalogoDaGestao Catalogo = CatalogoDaGestao.Embutido();

    private static MolduraDaGestao Recepcao(string? telaInicial = null)
        => new(Catalogo, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "hml.recepcao", Perfil = PerfilAcesso.Recepcao }),
            () => { }, telaInicial: telaInicial);

    private static IReadOnlyList<(string Rotulo, string? Caminho)> Buscar(MolduraDaGestao m, string texto)
    {
        m.TextoPesquisa = texto;
        return m.ResultadosPesquisa.Select(r => (r.Rotulo, r.Caminho)).ToList();
    }

    [Fact]
    public void R1_D8_o_Inicio_vem_primeiro_no_menu_da_recepcao()
    {
        var area = Assert.Single(Recepcao().Barra);
        Assert.Equal("painel-recepcao", area.Itens[0].Chave);
        Assert.Equal("Início", area.Itens[0].Rotulo);
    }

    [Theory]
    [InlineData("acessos", "Acessos")]
    [InlineData("painel-direcao", "Mesa da direção")]
    public void R1_D13_endereco_de_tela_fora_do_perfil_avisa_em_vez_de_cair_calado(string chave, string rotulo)
    {
        var m = Recepcao(chave);
        Assert.NotEqual(chave, m.ChaveAtual);   // o bloqueio continua: a tela não abre
        Assert.False(m.Conhece(chave));
        Assert.Equal($"A tela “{rotulo}” não está liberada para o seu acesso. Abrimos “{m.TituloTela}”. Se precisar dela, fale com a direção da clínica.",
            m.AvisoDeAbertura);

        // O voltar do navegador para a tela proibida avisa de novo, sem sair de onde está.
        var avisos = new Notificacoes();
        m.Ligar(new Dialogos(), avisos);
        var antes = m.ChaveAtual;
        m.AvisarForaDoPerfil(chave);
        Assert.Equal(antes, m.ChaveAtual);
        Assert.Contains(avisos.Ativas, n => n.Texto ==
            $"A tela “{rotulo}” não está liberada para o seu acesso. Você continua em “{m.TituloTela}”. Se precisar dela, fale com a direção da clínica.");
    }

    [Fact]
    public void R1_D13_navegar_para_tela_fora_do_perfil_diz_que_nao_e_do_perfil()
    {
        var m = Recepcao();
        m.Navegar("acessos");
        Assert.Equal(MolduraDaGestao.FraseNaoAlcanca, m.FalhaDaTela);
    }

    [Fact]
    public void R2_D1_buscar_sem_acento_acha_a_tela_acentuada()
    {
        var m = Recepcao();
        Assert.Contains(Buscar(m, "inicio"), r => r.Rotulo == "Início");
        Assert.Contains(Buscar(m, "visao geral"), r => r.Rotulo == "Visão geral" && r.Caminho == "Agenda");
    }

    [Theory]
    [InlineData("recibo")]
    [InlineData("declaracao")]
    [InlineData("caixa")]
    [InlineData("ferias")]
    public void R2_D2_as_palavras_do_balcao_tem_resultado(string termo)
        => Assert.NotEmpty(Buscar(Recepcao(), termo));

    [Fact]
    public void R2_D3_o_resultado_tem_o_nome_do_menu_e_o_caminho()
    {
        var m = Recepcao();
        // "férias" leva à Grade, com o nome que o menu mostra e onde ela fica.
        Assert.Contains(Buscar(m, "férias"), r => r.Rotulo == "Grade" && r.Caminho == "Agenda");
        // Nenhum resultado tem um nome que o menu não mostra (antes: "Ocupação da agenda").
        var nomesDoMenu = m.Barra.SelectMany(g => g.Itens).Select(i => i.Rotulo)
            .Concat(m.Barra.SelectMany(g => g.Itens).SelectMany(i => Catalogo.ItemDe(i.Chave)?.Abas ?? []).Select(a => a.Rotulo))
            .ToHashSet();
        foreach (var termo in new[] { "agenda", "ferias", "recibo", "caixa", "semana" })
            foreach (var r in Buscar(m, termo))
                Assert.Contains(r.Rotulo, nomesDoMenu);
    }

    [Fact]
    public void R5_D3_o_Sair_que_falha_diz_na_tela_que_a_sessao_continua()
        => Assert.Equal("Não foi possível sair agora: a conexão com o servidor falhou e a sua sessão continua aberta. Confira a internet e clique em Sair de novo.",
            RaizDaGestao.FraseSairFalhou);
}
