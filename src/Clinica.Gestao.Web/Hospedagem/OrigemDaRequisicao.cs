using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Clinica.Infrastructure.Tablet;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>O que a página guarda da requisição que a abriu: a sessão do portal já conferida.</summary>
public static class GestaoNaRequisicao
{
    public const string Chave = "gestao.sessao";

    public static SessaoDoPortalNaGestao.Valida? De(HttpContext? ctx)
        => ctx?.Items.TryGetValue(Chave, out var v) == true ? v as SessaoDoPortalNaGestao.Valida : null;
}

/// <summary>
/// A origem de quem chama, para o limite de requisições. Atrás do túnel (socket privado), o
/// endereço vem do <c>CF-Connecting-IP</c> que o cloudflared põe — confiável só nessa fronteira,
/// como na API do portal; fora dela, o endereço da conexão.
/// </summary>
public static class OrigemDaRequisicao
{
    public static string Obter(HttpContext ctx, bool socketPrivado)
    {
        if (socketPrivado)
        {
            var cf = ctx.Request.Headers["CF-Connecting-IP"].ToString();
            return IPAddress.TryParse(cf, out var ip) ? ip.ToString() : "origem-ausente";
        }
        return ctx.Connection.RemoteIpAddress?.ToString() ?? "origem-ausente";
    }
}

/// <summary>
/// O que conta no limite de requisições da gestão. Um F5 na gestão pede ~100 arquivos (css, js,
/// fontes, ícones); contados no mesmo balde de 300/min, o terceiro F5 do minuto já voltava 429 e a
/// tela ficava em branco — e numa clínica toda a equipe sai pelo MESMO endereço do roteador.
/// Arquivo estático (GET/HEAD com extensão no caminho) não entra no balde: continua atrás da porta
/// da sessão e não toca o banco. Página, WebSocket do Blazor e POST seguem limitados.
/// </summary>
public static class LimiteDaGestao
{
    public const int PorMinuto = 300;

    /// <summary>
    /// D115 (homologação do PR 108, 19/12/2026): o vaivém de um circuito JÁ ABERTO (/_blazor?id=…) num balde
    /// próprio. Pelo túnel que recusa o WebSocket (D14) o Blazor cai no long polling, e cada tecla vira duas ou
    /// três idas (o envio, a volta do desenho, a nova espera): uma pessoa digitando passa de 300 por minuto
    /// sozinha, e o 429 numa dessas idas derruba o circuito — "Conexão com a gestão interrompida" segundos
    /// depois de digitar. 6.000 por minuto por endereço cabem uns dez postos digitando atrás do mesmo
    /// roteador, e cada ida continua passando pela porta da sessão. Abrir circuito novo (negotiate) e as
    /// páginas seguem no balde de 300.
    /// </summary>
    public const int TransportePorMinuto = 6000;

    /// <summary>Quanto o navegador espera antes de tentar de novo, quando o limitador não diz (segundos).</summary>
    public const int EsperaPadrao = 30;

    public static bool TransporteDoCircuito(HttpContext ctx)
    {
        var r = ctx.Request;
        return string.Equals(r.Path.Value, "/_blazor", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(r.Query["id"].ToString());
    }

    /// <summary>O balde do pedido: arquivo fora do limite, vaivém do circuito no seu, o resto no de 300.</summary>
    public static RateLimitPartition<string> Particao(HttpContext ctx, string origem)
    {
        if (ArquivoEstatico(ctx)) return RateLimitPartition.GetNoLimiter("gestao:estatico");
        var transporte = TransporteDoCircuito(ctx);
        return RateLimitPartition.GetFixedWindowLimiter(
            (transporte ? "gestao-circuito:" : "gestao:") + origem,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = transporte ? TransportePorMinuto : PorMinuto,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    }

    /// <summary>
    /// D115: o 429 diz quando tentar de novo (Retry-After) e, para quem abriu uma página, mostra uma folha
    /// curta em português que se recarrega sozinha — antes era o "HTTP ERROR 429" cru do navegador, em inglês.
    /// Sem script em linha (a CSP da gestão não deixa): quem recarrega é o meta refresh.
    /// </summary>
    public static async ValueTask ResponderRecusaAsync(OnRejectedContext recusa, CancellationToken ct)
    {
        var ctx = recusa.HttpContext;
        var segundos = recusa.Lease.TryGetMetadata(MetadataName.RetryAfter, out var espera)
            ? Math.Max(1, (int)Math.Ceiling(espera.TotalSeconds))
            : EsperaPadrao;
        ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        ctx.Response.Headers.RetryAfter = segundos.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var pagina = HttpMethods.IsGet(ctx.Request.Method) && !ctx.WebSockets.IsWebSocketRequest
            && ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
        if (!pagina)
        {
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync($"Muitos pedidos deste endereço no último minuto. Tente de novo em {segundos} s.", ct);
            return;
        }
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync(PaginaDeEspera(segundos,
            ctx.RequestServices.GetRequiredService<ArquivosDaGestao>().Endereco(ArquivosDaGestao.FolhaDeEstilo)), ct);
    }

    public const string TituloDaEspera = "A gestão está com muitos pedidos agora";

    public static string PaginaDeEspera(int segundos, string folha) => $$"""
        <!DOCTYPE html>
        <html lang="pt-BR">
        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            <meta name="robots" content="noindex,nofollow,noarchive" />
            <meta http-equiv="refresh" content="{{segundos}}" />
            <base href="/gestao/" />
            <title>Aguarde · Clínica SemDor</title>
            <link rel="stylesheet" href="{{folha}}" />
        </head>
        <body>
            <main style="max-width:440px;margin:12vh auto 0;padding:0 16px">
                <h1>{{TituloDaEspera}}</h1>
                <p>Muitas telas desta clínica pediram coisas à gestão no mesmo minuto. Nada do que já foi salvo se perdeu.</p>
                <p>A página tenta de novo sozinha em {{segundos}} segundos.</p>
                <p><a class="botao primario" href="">Tentar agora</a></p>
            </main>
        </body>
        </html>
        """;

    public static bool ArquivoEstatico(HttpContext ctx)
    {
        var r = ctx.Request;
        if (!HttpMethods.IsGet(r.Method) && !HttpMethods.IsHead(r.Method)) return false;
        if (ctx.WebSockets.IsWebSocketRequest) return false;
        var caminho = r.Path.Value;
        return !string.IsNullOrEmpty(caminho) && Path.HasExtension(caminho) && !caminho.EndsWith('.');
    }
}
