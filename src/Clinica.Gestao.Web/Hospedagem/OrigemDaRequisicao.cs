using System.Net;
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

    public static bool ArquivoEstatico(HttpContext ctx)
    {
        var r = ctx.Request;
        if (!HttpMethods.IsGet(r.Method) && !HttpMethods.IsHead(r.Method)) return false;
        if (ctx.WebSockets.IsWebSocketRequest) return false;
        var caminho = r.Path.Value;
        return !string.IsNullOrEmpty(caminho) && Path.HasExtension(caminho) && !caminho.EndsWith('.');
    }
}
