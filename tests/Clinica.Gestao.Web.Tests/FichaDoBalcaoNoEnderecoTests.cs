using Clinica.Gestao.Web.Hospedagem;
using Clinica.Ui.Blazor.Hospedagem;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// Rodada 2, R1-A5 (homologação 11/12/2026): o F5 na ficha do balcão reabria a ficha VAZIA — o paciente
/// vivia só no circuito, e o F5 cria outro. Agora a ficha leva o paciente no endereço
/// (<c>?tela=ficha-balcao&amp;paciente=id</c>) e a raiz o devolve ao pedido. O navegador não roda aqui:
/// a forma do número é conferida em C#, e o caminho do endereço pela leitura do JS e da raiz.
/// </summary>
public sealed class FichaDoBalcaoNoEnderecoTests
{
    private static string Ler(params string[] partes)
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        return File.ReadAllText(Path.Combine([raiz!.FullName, .. partes]));
    }

    [Theory]
    [InlineData("42", 42)]
    [InlineData("123456789", 123456789)]
    [InlineData("0", null)]
    [InlineData("-3", null)]
    [InlineData("1234567890", null)]
    [InlineData("12a", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("٣", null)] // dígito que não é ASCII
    public void So_numero_positivo_vem_do_endereco(string? texto, int? esperado)
        => Assert.Equal(esperado, NavegacaoDaGestao.PacienteValido(texto));

    [Fact]
    public void So_a_ficha_do_balcao_leva_o_paciente()
    {
        Assert.True(NavegacaoDaGestao.LevaPaciente(PedidoDaFichaDoBalcao.Chave));
        Assert.False(NavegacaoDaGestao.LevaPaciente("tela-paciente"));
        Assert.False(NavegacaoDaGestao.LevaPaciente(null));
    }

    [Fact]
    public void Pedido_novo_avisa_e_o_mesmo_pedido_nao()
    {
        var pedido = new PedidoDaFichaDoBalcao();
        var avisos = 0;
        pedido.Mudou += () => avisos++;

        pedido.Definir(7, "Paciente Fictício");
        pedido.Definir(7, "Paciente Fictício");
        pedido.Definir(8, "Outra Pessoa Fictícia");

        Assert.Equal(2, avisos);
    }

    [Fact]
    public void O_endereco_leva_o_paciente_e_o_F5_o_devolve()
    {
        var js = Ler("src", "Clinica.Gestao.Web", "wwwroot", "gestao-web.js");
        Assert.Contains("u.searchParams.set('paciente', paciente)", js);
        Assert.Contains("u.searchParams.delete('paciente')", js); // as outras telas tiram o número
        Assert.Contains("invokeMethodAsync('VoltarPara', tela, busca.get('paciente'))", js);

        var inicio = Ler("src", "Clinica.Gestao.Web", "Componentes", "Inicio.razor");
        Assert.Contains("PacienteValido(Contexto?.Request.Query[\"paciente\"]", inicio);
        Assert.Contains("PacienteInicial=\"@_paciente\"", inicio);

        var raiz = Ler("src", "Clinica.Gestao.Web", "Componentes", "RaizDaGestao.razor");
        // O pedido entra ANTES de a moldura aparecer, e só se ESTE acesso abriu a ficha.
        var restaura = raiz.IndexOf("LevaPaciente(moldura.ChaveAtual)", StringComparison.Ordinal);
        Assert.True(restaura >= 0);
        Assert.True(restaura < raiz.IndexOf("_moldura = moldura;", StringComparison.Ordinal));
        Assert.Contains("PedidoDaFicha.Mudou += AoMudarDeTela", raiz);
        Assert.Contains("PedidoDaFicha.Mudou -= AoMudarDeTela", raiz);
        Assert.Contains("\"gestaoWeb.historico.marcar\", chave, paciente", raiz);
    }
}
