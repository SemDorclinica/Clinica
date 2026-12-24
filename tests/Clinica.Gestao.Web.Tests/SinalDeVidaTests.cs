using System.Reflection;
using System.Text.RegularExpressions;
using Clinica.Gestao.Web.Hospedagem;
using Microsoft.JSInterop;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// D260 (23/12/2026): o gestao-web.js pergunta "você está aí?" pelo NOME do assembly e do método, escritos em
/// texto. Se um dos dois mudar, a chamada é recusada, o navegador toma a recusa por resposta e o aviso "O servidor
/// não está respondendo" continua funcionando, mas todo atendimento demorado gravaria um erro no servidor.
/// O comportamento do aviso está em tools/responsivo/servidor-mudo.mjs.
/// </summary>
public sealed class SinalDeVidaTests
{
    [Fact]
    public void A_pergunta_do_navegador_encontra_o_metodo_no_servidor()
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;
        var js = File.ReadAllText(Path.Combine(raiz!.FullName, "src", "Clinica.Gestao.Web", "wwwroot", "gestao-web.js"));

        var chamada = Regex.Match(js, @"DotNet\.invokeMethodAsync\('([^']+)',\s*'([^']+)'\)");
        Assert.True(chamada.Success, "O gestao-web.js deixou de perguntar ao servidor se ele está respondendo.");
        Assert.Equal(typeof(SinalDeVida).Assembly.GetName().Name, chamada.Groups[1].Value);

        var metodo = typeof(SinalDeVida).GetMethod(chamada.Groups[2].Value, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(metodo);
        Assert.NotNull(metodo!.GetCustomAttribute<JSInvokableAttribute>());
        Assert.Empty(metodo.GetParameters());
    }
}
