using System.Net;

namespace Clinica.Assinaturas.Api;

/// <summary>Origem do visitante para limitar requisições anônimas no túnel privado.</summary>
public static class OrigemRateLimitTablet
{
    public static string? Obter(HttpContext contexto, bool socketPrivado)
    {
        if (!socketPrivado)
            return contexto.Connection.RemoteIpAddress?.ToString() ?? "local";

        // Unix Domain Socket não fornece RemoteIpAddress. Somente cloudflared tem
        // acesso ao socket, e a borda sobrescreve CF-Connecting-IP com o IP real.
        if (contexto.Connection.RemoteIpAddress is not null)
            return null;
        var valores = contexto.Request.Headers["CF-Connecting-IP"];
        if (valores.Count != 1 || !IPAddress.TryParse(valores[0], out var endereco))
            return null;
        return endereco.ToString();
    }
}

/// <summary>
/// Limite global de requisições do portal (posto/consultório).
/// Cada abertura do portal pede ~40 arquivos (CSS, JS, ícones) além de ~6 chamadas à API.
/// Contados no mesmo teto de 240/min, o 5º F5 seguido estourava o limite: o próprio
/// HTML voltava 429 e a tela ficava em branco. Arquivo estático não toca banco nem dado
/// de paciente, então fica fora do limite; tudo que é /api e todo POST continuam limitados.
/// </summary>
public static class LimiteDoPortal
{
    public const int ApiPorMinuto = 240;
    public const int EntradaPorMinuto = 30;

    public static bool ArquivoEstatico(HttpContext contexto)
    {
        var r = contexto.Request;
        if (!HttpMethods.IsGet(r.Method) && !HttpMethods.IsHead(r.Method)) return false;
        if (r.Path.StartsWithSegments("/api")) return false;
        var caminho = r.Path.Value;
        return !string.IsNullOrEmpty(caminho) && Path.HasExtension(caminho) && !caminho.EndsWith('.');
    }
}
