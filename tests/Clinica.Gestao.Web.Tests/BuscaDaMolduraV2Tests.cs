using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// A busca da moldura (Ctrl+F) no Gerente v2 (dez/2026): os setores e as abas ganharam rótulos novos
/// ("Entradas", "Quem me deve", "Equipe e repasse"), e a busca tem de achar cada um pelo nome que o
/// menu MOSTRA — senão a pessoa lê o rótulo na barra, digita e não encontra.
/// </summary>
public sealed class BuscaDaMolduraV2Tests
{
    private static readonly CatalogoDaGestao CatalogoV2 = CatalogoDaGestao.EmbutidoV2();

    private static MolduraDaGestao Gerente()
        => new(CatalogoV2, SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = PerfilAcesso.Gerente }),
            () => { }) { NavegacaoV2 = true };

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
}
