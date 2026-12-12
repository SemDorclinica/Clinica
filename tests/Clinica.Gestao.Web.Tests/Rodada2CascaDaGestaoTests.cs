using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Clinica.Ui.Blazor.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>Rodada 2 da homologação de 11/12/2026: a casca da gestão (busca, tela recusada).</summary>
public sealed class Rodada2CascaDaGestaoTests
{
    private static readonly CatalogoDaGestao Catalogo = CatalogoDaGestao.Embutido();

    private static SessaoUsuario Sessao(PerfilAcesso perfil)
        => SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = perfil });

    [Theory]
    [InlineData("usuário", "acessos")]
    [InlineData("usuario", "acessos")]
    [InlineData("senha", "acessos")]
    [InlineData("login", "acessos")]
    [InlineData("backup", "configuracoes")]
    [InlineData("copia", "configuracoes")]
    public void G3_D1_busca_acha_a_tela_por_sinonimo_e_sem_acento(string digitado, string chave)
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { }) { TextoPesquisa = digitado };
        Assert.Contains(m.ResultadosPesquisa, r => (string?)r.Alvo == chave);
    }

    [Fact]
    public void G3_D1_sinonimo_nao_abre_porta_que_o_acesso_nao_alcanca()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { }) { TextoPesquisa = "senha" };
        Assert.DoesNotContain(m.ResultadosPesquisa, r => (string?)r.Alvo == "acessos");
    }

    [Fact]
    public void G1_D6_tela_do_endereco_recusada_avisa_em_vez_de_trocar_calada()
    {
        var m = new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { }, telaInicial: "metas");
        Assert.NotEqual("metas", m.ChaveAtual);
        Assert.NotNull(m.AvisoDeAbertura);
        Assert.Contains("não está liberada para o seu acesso", m.AvisoDeAbertura);
        Assert.Contains(m.TituloTela, m.AvisoDeAbertura);

        var avisos = new Notificacoes();
        m.Ligar(new Dialogos(), avisos);
        Assert.Contains(avisos.Ativas, n => n.Texto == m.AvisoDeAbertura);
    }

    [Fact]
    public void G1_D6_tela_liberada_ou_sem_pedido_nao_avisa()
    {
        Assert.Null(new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Gerente), () => { }, telaInicial: "metas").AvisoDeAbertura);
        Assert.Null(new MolduraDaGestao(Catalogo, Sessao(PerfilAcesso.Recepcao), () => { }).AvisoDeAbertura);
    }
}
