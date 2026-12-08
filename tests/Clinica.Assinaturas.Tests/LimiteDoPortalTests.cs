using System.Net;
using Clinica.Assinaturas.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Clinica.Assinaturas.Tests;

public sealed class LimiteDoPortalTests
{
    // Homologação 08/12/2026: ~41 requisições por abertura do posto (≈35 arquivos + 6 de API);
    // o 5º F5 seguido estourava o teto de 240/min e o HTML do posto voltava 429 (tela em branco).
    [Fact]
    public async Task Cinco_F5_seguidos_nao_deixam_o_posto_em_branco_e_a_api_continua_limitada()
    {
        var pasta=Path.Combine(Path.GetTempPath(),"clinica-limite-test-"+Guid.NewGuid().ToString("N"));
        var prof=Path.Combine(pasta,"profissional");Directory.CreateDirectory(prof);
        await File.WriteAllTextAsync(Path.Combine(pasta,"index.html"),"<!doctype html><title>Teste fictício</title>");
        await File.WriteAllTextAsync(Path.Combine(prof,"index.html"),"<!doctype html><title>Posto fictício</title>");
        await File.WriteAllTextAsync(Path.Combine(prof,"clinico.css"),"body{}");
        try
        {
            await using var factory=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
            {
                b.UseEnvironment("Development");b.UseSetting("Portal:Demo","true");
                b.UseSetting("ConnectionStrings:Clinica","");b.UseSetting("Portal:Interface",pasta);
                b.UseSetting("Portal:BancoDemo",Path.Combine(pasta,"demo.db"));
            });
            using var client=factory.CreateClient(new(){AllowAutoRedirect=false});
            for(var i=0;i<LimiteDoPortal.ApiPorMinuto+30;i++)
                Assert.NotEqual(HttpStatusCode.TooManyRequests,(await client.GetAsync("/profissional/clinico.css?v="+i)).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/profissional/")).StatusCode);
            // A API segue com o mesmo teto: o limite só deixou de contar arquivo estático.
            var recusada=false;
            for(var i=0;i<LimiteDoPortal.ApiPorMinuto+5 && !recusada;i++)
                recusada=(await client.GetAsync("/api/sessao")).StatusCode==HttpStatusCode.TooManyRequests;
            Assert.True(recusada);
        }
        finally { try { Directory.Delete(pasta,true); } catch(IOException) { } }
    }

    [Theory]
    [InlineData("GET","/profissional/clinico.css",true)]
    [InlineData("HEAD","/marca/cores.css",true)]
    [InlineData("GET","/profissional/treinamento/catalogo.json",true)]
    [InlineData("GET","/profissional/",false)]
    [InlineData("GET","/",false)]
    [InlineData("GET","/api/sessao",false)]
    [InlineData("GET","/api/clinico/atendimentos/1/receita/2/pdf",false)]
    [InlineData("GET","/api/arquivo.json",false)]
    [InlineData("POST","/profissional/clinico.css",false)]
    public void So_arquivo_estatico_fora_da_api_fica_fora_do_limite(string metodo,string caminho,bool fora)
    {
        var ctx=new DefaultHttpContext();ctx.Request.Method=metodo;ctx.Request.Path=caminho;
        Assert.Equal(fora,LimiteDoPortal.ArquivoEstatico(ctx));
    }
}
