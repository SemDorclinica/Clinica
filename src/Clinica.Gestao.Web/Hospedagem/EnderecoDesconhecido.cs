using Microsoft.AspNetCore.Http;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>
/// Endereço da gestão que não é de tela nenhuma (homologação dez/2026, Recepção: <c>/gestao/acessos</c>
/// e <c>/gestao/qualquer-coisa</c> davam página em branco). Se o último trecho é a chave de uma tela
/// do catálogo (ou de uma que saiu e abre outra no lugar), a gestão abre nela (<c>?tela=</c> — e a moldura só a mostra a quem a alcança);
/// qualquer outro endereço ganha uma página em português com o caminho de volta. Só para a página
/// (GET que aceita HTML): arquivo e API continuam respondendo 404 seco.
/// </summary>
public static class EnderecoDesconhecido
{
    public static async Task ResponderAsync(HttpContext ctx, CatalogoDaGestao catalogo)
    {
        if (ctx.Response.StatusCode != StatusCodes.Status404NotFound || ctx.Response.HasStarted
            || !HttpMethods.IsGet(ctx.Request.Method) || !ctx.Request.Headers.Accept.ToString().Contains("text/html"))
            return;
        var ultimo = (ctx.Request.Path.Value ?? "").Trim('/').Split('/')[^1];
        if (NavegacaoDaGestao.ChaveValida(ultimo) is { } chave && catalogo.ItemDe(catalogo.Destino(chave)) is not null)
        {
            ctx.Response.Redirect($"{ctx.Request.PathBase}/?tela={chave}");
            return;
        }
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync(Pagina(ctx.Request.PathBase,
            ctx.RequestServices.GetRequiredService<ArquivosDaGestao>().Endereco(ArquivosDaGestao.FolhaDeEstilo)));
    }

    private static string Pagina(PathString @base, string folha) => $$"""
        <!DOCTYPE html>
        <html lang="pt-BR">
        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            <meta name="robots" content="noindex,nofollow,noarchive" />
            <title>Endereço não encontrado · Clínica SemDor</title>
            <link rel="stylesheet" href="{{@base}}/{{folha}}" />
        </head>
        <body>
            <main class="entrada entrada-tela">
                <div class="cartao cartao-corpo">
                    <h1>Endereço não encontrado</h1>
                    <p class="texto-secundario">Este endereço não é de nenhuma tela da gestão. As telas abrem pelo menu, depois de entrar.</p>
                    <a class="botao primario" href="{{@base}}/">Voltar para a gestão</a>
                </div>
            </main>
        </body>
        </html>
        """;
}
