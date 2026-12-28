using System.Text.RegularExpressions;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Clinica.Ui.Blazor.Moldura;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// A Fila 360 saiu do sistema em 22/12/2026 (a direção: "não iremos mais usar" — docs/fila-360.md): nenhum menu, aba,
/// atalho ou busca a oferece, e a chave antiga (um favorito, um link guardado) abre as Confirmações, sem recusa.
/// </summary>
public sealed class Fila360SaiuDoSistemaTests
{
    private const string Antiga = "retorno-pacientes";
    private const string Destino = "agenda-confirmacoes";

    private static CatalogoDaGestao Catalogo(bool v2) => v2 ? CatalogoDaGestao.EmbutidoV2() : CatalogoDaGestao.Embutido();

    private static MolduraDaGestao Moldura(bool v2, PerfilAcesso perfil, string? tela = null)
        => new(Catalogo(v2), SessaoUsuario.Fotografar(new UsuarioSistema { Id = 7, Nome = "Teste", Login = "teste", Perfil = perfil }), () => { }, telaInicial: tela) { NavegacaoV2 = v2 };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nenhum_menu_aba_atalho_ou_busca_oferece_a_Fila_360(bool v2)
    {
        var c = Catalogo(v2);
        Assert.Null(c.ItemDe(Antiga));
        Assert.DoesNotContain(c.Areas.SelectMany(a => a.Itens), k => k == Antiga);
        Assert.DoesNotContain(c.Todos.SelectMany(i => i.Abas.Concat(i.Atalhos)), a => a.Chave == Antiga);
        Assert.DoesNotContain(c.Todos.SelectMany(i => i.Abas.Select(a => a.Rotulo).Append(i.Rotulo)), Cita360);
        Assert.False(BuscaDeTelas.CasaPalavra(Antiga, BuscaDeTelas.Normalizar("recall")));

        var m = Moldura(v2, PerfilAcesso.Gerente);
        foreach (var termo in new[] { "Fila 360", "360", "recall" })
        {
            m.TextoPesquisa = termo;
            Assert.DoesNotContain(m.ResultadosPesquisa, r => (r.Alvo as string) == Antiga || Cita360(r.Rotulo));
        }
    }

    [Theory]
    [InlineData(false, PerfilAcesso.Gerente)]
    [InlineData(true, PerfilAcesso.Gerente)]
    [InlineData(false, PerfilAcesso.Recepcao)]
    [InlineData(true, PerfilAcesso.Recepcao)]
    public void A_chave_antiga_abre_as_Confirmacoes_e_diz_que_a_tela_saiu(bool v2, PerfilAcesso perfil)
    {
        var c = Catalogo(v2);
        Assert.Equal(Destino, c.Destino(Antiga));
        Assert.True(c.Saiu(Antiga));
        Assert.NotNull(c.ItemDe(Destino)?.Tela);

        var m = Moldura(v2, perfil, Antiga);
        Assert.Equal(Destino, m.ChaveAtual);
        Assert.Null(m.AvisoDeAbertura);
        // A frase não diz que a fila "está em" Confirmações: ela não está em lugar nenhum.
        Assert.StartsWith("Essa tela não faz mais parte do sistema.", m.RecadoDeAbertura);
    }

    /// <summary>O app WPF lê a mesma lista (<c>TelasRetiradas.cs</c>), e nenhum módulo declara mais a chave.</summary>
    [Fact]
    public void O_app_desktop_usa_a_mesma_lista_e_nenhum_modulo_declara_a_chave()
    {
        var src = Path.Combine(Raiz(), "src");
        Assert.Contains($"{{ \"{Antiga}\", \"{Destino}\" }}", File.ReadAllText(Path.Combine(src, "Clinica.Desktop.Shell", "Modulos", "TelasRetiradas.cs")));
        var citam = Fontes(src).Where(f => !f.EndsWith("TelasRetiradas.cs") && File.ReadAllText(f).Contains(Antiga)).Select(Path.GetFileName);
        Assert.Empty(citam);
    }

    /// <summary>O nome "Fila 360" só resta em comentário (a história); nada que a pessoa lê na tela o cita.</summary>
    [Fact]
    public void Nenhum_texto_de_tela_cita_a_Fila_360()
    {
        var citam = Fontes(Path.Combine(Raiz(), "src"))
            .Where(f => Cita360(SemComentario(File.ReadAllText(f)))).Select(Path.GetFileName);
        Assert.Empty(citam);
    }

    private static bool Cita360(string texto) => Regex.IsMatch(texto, @"(fila|ficha)\s*360", RegexOptions.IgnoreCase);

    private static string SemComentario(string s)
        => Regex.Replace(Regex.Replace(s, @"@\*.*?\*@|/\*.*?\*/|<!--.*?-->", "", RegexOptions.Singleline), @"//[^\n]*", "");

    private static IEnumerable<string> Fontes(string src)
        => new[] { "*.cs", "*.razor", "*.xaml", "*.css", "*.js" }.SelectMany(p => Directory.EnumerateFiles(src, p, SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"));

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
