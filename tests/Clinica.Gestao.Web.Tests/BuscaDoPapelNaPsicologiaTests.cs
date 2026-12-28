using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// D180 (homologação do PR 108, F10.23): a Psicologia buscava "atestado" (ou "declaração") na gestão e não achava
/// nada — a tela é "Receitas e documentos". As palavras do papel levam a ela, nas duas navegações.
/// </summary>
public sealed class BuscaDoPapelNaPsicologiaTests
{
    [Theory]
    [InlineData("atestado", false)]
    [InlineData("declaração", false)]
    [InlineData("declaracao", false)]
    [InlineData("atestado", true)]
    [InlineData("declaração", true)]
    public void Atestado_e_declaracao_levam_a_Receitas_e_documentos(string termo, bool v2)
    {
        var sessao = SessaoUsuario.Fotografar(new UsuarioSistema
        {
            Id = 9, Nome = "Psicóloga fictícia", Login = "psi", Perfil = PerfilAcesso.Psicologia, ProfissionalId = 3
        });
        var m = new MolduraDaGestao(v2 ? CatalogoDaGestao.EmbutidoV2() : CatalogoDaGestao.Embutido(), sessao, () => { })
            { NavegacaoV2 = v2 };
        m.TextoPesquisa = termo;
        Assert.Contains(m.ResultadosPesquisa, r => (r.Alvo as string) == "consultorio-prescricoes");
    }
}
