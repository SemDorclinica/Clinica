using Clinica.Gestao.Web.Componentes;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// G11-A1 (reteste na homologação, 11/12/2026): o gerente deixa a Nova meta preenchida, a recepção entra no MESMO
/// navegador e o gerente clica "Definir meta". O servidor já descartava o clique (nada gravado em nome de ninguém),
/// mas a aba NÃO saía: a raiz chamava <c>NavigateTo(forceLoad)</c>, o recarregamento esbarrava na pergunta de
/// "formulário alterado" (beforeunload) e a aba ficava parada com o formulário à mostra. O navegador não roda
/// aqui, então a rede lê o próprio JS e a raiz — como a de <see cref="EscolherArquivoNaGestaoTests"/>.
/// </summary>
public sealed class SessaoEncerradaNaGestaoTests
{
    private static string Ler(params string[] partes)
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        return File.ReadAllText(Path.Combine([raiz!.FullName, .. partes]));
    }

    [Fact]
    public void Sessao_encerrada_desliga_a_pergunta_do_formulario_antes_de_ir_ao_login()
    {
        var js = Ler("src", "Clinica.Gestao.Web", "wwwroot", "gestao-web.js");

        var inicio = js.IndexOf("window.gestaoWeb.sessaoEncerrada", StringComparison.Ordinal);
        Assert.True(inicio >= 0, "a raiz precisa de uma saída que não pergunte");
        var saida = js[inicio..js.IndexOf("};", inicio, StringComparison.Ordinal)];
        Assert.Contains("sessaoEncerrada = true", saida);
        Assert.Contains("location.replace(destino)", saida);
        Assert.True(saida.IndexOf("sessaoEncerrada = true", StringComparison.Ordinal)
                    < saida.IndexOf("location.replace", StringComparison.Ordinal)); // a marca vem ANTES de sair

        var guarda = js[js.IndexOf("addEventListener('beforeunload'", StringComparison.Ordinal)..];
        guarda = guarda[..guarda.IndexOf("});", StringComparison.Ordinal)];
        Assert.Contains("if (sessaoEncerrada) return;", guarda);
        Assert.True(guarda.IndexOf("if (sessaoEncerrada) return;", StringComparison.Ordinal)
                    < guarda.IndexOf("preventDefault", StringComparison.Ordinal)); // sai antes de perguntar
    }

    [Fact]
    public void A_raiz_leva_a_aba_ao_login_pela_saida_que_nao_pergunta()
    {
        var raiz = Ler("src", "Clinica.Gestao.Web", "Componentes", "RaizDaGestao.razor");
        var inicio = raiz.IndexOf("private void AoEncerrar()", StringComparison.Ordinal);
        Assert.True(inicio >= 0);
        var aoEncerrar = raiz[inicio..raiz.IndexOf("public void Dispose()", inicio, StringComparison.Ordinal)];

        Assert.Contains("\"gestaoWeb.sessaoEncerrada\"", aoEncerrar);
        // O forceLoad esbarrava no beforeunload: ele só sobra para a aba com o JS antigo em cache (JSException).
        var navegar = aoEncerrar.IndexOf("NavigateTo", StringComparison.Ordinal);
        Assert.True(navegar < 0 || aoEncerrar.LastIndexOf("catch (JSException)", navegar, StringComparison.Ordinal) >= 0);
        Assert.Equal(navegar, aoEncerrar.LastIndexOf("NavigateTo", StringComparison.Ordinal));
        Assert.Contains("TimeSpan.FromSeconds", aoEncerrar); // a resposta do navegador é descartada pela conexão encerrada
        // D45/D25 (financeiro, 11/12): o login diz POR QUE a aba caiu e leva a marca da gestão.
        Assert.Equal("/profissional/?gestao=encerrada", RaizDaGestao.DestinoAoEncerrar);
        Assert.Equal("/profissional/?gestao=saiu", RaizDaGestao.DestinoAoSair);
        Assert.Contains("_saiuNestaAba ? DestinoAoSair : DestinoAoEncerrar", aoEncerrar);
    }

    /// <summary>Clínico R1-D17: a evolução da sessão (fora de Modal) também pergunta no F5/Voltar do navegador.</summary>
    [Fact]
    public void Evolucao_nao_gravada_pergunta_antes_do_F5()
    {
        var js = Ler("src", "Clinica.Gestao.Web", "wwwroot", "gestao-web.js");
        var guarda = js[js.IndexOf("addEventListener('beforeunload'", StringComparison.Ordinal)..];
        guarda = guarda[..guarda.IndexOf("});", StringComparison.Ordinal)];
        Assert.Contains("[data-nao-gravado=\"sim\"]", guarda);
        Assert.True(guarda.IndexOf("if (sessaoEncerrada) return;", StringComparison.Ordinal)
                    < guarda.IndexOf("data-nao-gravado", StringComparison.Ordinal));
        var secao = Ler("src", "Clinica.Ui.Blazor", "Componentes", "SecoesDoPaciente", "SecaoAtendimento.razor");
        Assert.Contains("data-nao-gravado=\"@(f.TemAlteracaoNaoGravada ? \"sim\" : \"nao\")\"", secao);
    }
}
