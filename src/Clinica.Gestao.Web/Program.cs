// A GESTÃO NO NAVEGADOR (nov/2026) — docs/gestao-web.md.
// O Gerente Geral no portal: as mesmas telas e a mesma moldura dos apps, por Blazor Server, em /gestao.
using System.Globalization;
using System.Threading.RateLimiting;
using Clinica.Domain.Entities;
using Clinica.Gestao.Web;
using Clinica.Gestao.Web.Hospedagem;
using Clinica.Infrastructure;
using Clinica.Infrastructure.Tablet;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.FileProviders;

// ⛔ Antes de qualquer serviço: no servidor, `SessaoUsuario.Atual` é a sessão da CONEXÃO e, sem
// login, NEGA tudo (no desktop, sem login, libera — aqui seria uma porta aberta na internet).
SessaoUsuario.AtivarModoServidor();

// A clínica roda em pt-BR: dinheiro, datas e as mensagens dos serviços saem na cultura do processo.
CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("pt-BR");
CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("pt-BR");

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

var conexao = cfg.GetConnectionString("Clinica");
if (string.IsNullOrWhiteSpace(conexao)) throw new InvalidOperationException("Configure ConnectionStrings:Clinica (papel próprio da gestão web).");

// MODO ADMINISTRATIVO (dez/2026): regularização de guias cobradas na GRD sem atendimento. Roda uma vez
// e sai, sem abrir porta — o serviço no ar não é tocado. Roteiro: docs/conferir-grd.md.
if (args.Length > 0 && args[0] == Clinica.Gestao.Web.Administracao.ComandoRegularizacaoGrd.Nome)
    return await Clinica.Gestao.Web.Administracao.ComandoRegularizacaoGrd.ExecutarAsync(args[1..], conexao, Console.Out);
if (args.Length > 0 && args[0] == Clinica.Gestao.Web.Administracao.ComandoCorrecaoLancadosGrd.Nome)
    return await Clinica.Gestao.Web.Administracao.ComandoCorrecaoLancadosGrd.ExecutarAsync(args[1..], conexao, Console.Out);
var chaves = cfg["Gestao:DiretorioChaves"];
if (string.IsNullOrWhiteSpace(chaves)) throw new InvalidOperationException("Configure Gestao:DiretorioChaves (o MESMO anel de chaves da API do portal, em leitura).");
// A origem pública do portal (https://…): o WebSocket do Blazor só é aceito vindo dela.
var origem = cfg["Gestao:Origem"]?.TrimEnd('/');
if (string.IsNullOrWhiteSpace(origem) || !Uri.TryCreate(origem, UriKind.Absolute, out var origemUri) || origemUri.Scheme != Uri.UriSchemeHttps)
    throw new InvalidOperationException("Configure Gestao:Origem com o endereço https público do portal.");
var desenvolvimento = builder.Environment.IsDevelopment();

var socket = cfg["Gestao:Socket"];
if (!string.IsNullOrWhiteSpace(socket))
{
    if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(socket))
        throw new InvalidOperationException("O socket privado da gestão exige Linux e caminho absoluto.");
    // Como a API do portal: só o cloudflared fala com este processo, por um socket Unix restrito.
    builder.WebHost.ConfigureKestrel(o => o.ListenUnixSocket(socket));
}
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 64 * 1024);

builder.Services.AddClinica(conexao);
builder.Services.AddSingleton(TimeProvider.System);
// D177: a homologação se reconhece pelo endereço público, a mesma regra da faixa da moldura; nela, nada vai ao paciente.
var homologacao = Clinica.Application.Servicos.AmbienteDoServidor.EhHomologacao(origemUri.Host);
builder.Services.AddSingleton(new Clinica.Application.Servicos.AmbienteDoServidor(homologacao));
// 2 h fixas; só na homologação a sessão da equipe é longa e renovada pelo uso (a mesma regra da API do portal).
var duracao = DuracaoDaSessao.Do(homologacao, cfg.GetValue<int?>(DuracaoDaSessao.ChaveDias));
builder.Services.AddSingleton(duracao);
builder.Services.AddScoped<SessaoDoPortalNaGestao>();
// Desligada por padrão: o gerente entra só com a senha até ativar o segundo fator no portal.
// Ligue (Gestao__ExigirSegundoFator=true) para a gestão abrir só para quem já ativou.
builder.Services.AddSingleton(new OpcoesDaGestaoWeb(cfg.GetValue<bool>("Gestao:ExigirSegundoFator"),
    cfg.GetValue("Portal:AtendimentoHabilitado", true)));

// Os pedidos entre telas ("abra a ficha deste paciente") são SINGLETON no desktop, onde há uma
// pessoa por processo. Aqui são POR CONEXÃO — registrados antes do AddTelasBlazor, que só os
// acrescenta se faltarem: o pedido de uma pessoa nunca aparece na tela de outra.
builder.Services.AddScoped<PedidoDaAgendaDoDia>();
builder.Services.AddScoped<PedidoDasConsultas>();
builder.Services.AddScoped<PedidoDaTelaDoPaciente>();
builder.Services.AddScoped<PedidoDaFichaDoBalcao>();
builder.Services.AddScoped<PedidoDeDocumento>();
builder.Services.AddScoped<PedidoDeConversaNoCrm>();
builder.Services.AddScoped<PedidoDeAcao>();
builder.Services.AddTelasBlazor();
// Assinatura digital (nov/2026, autorização do dono — docs/safeid-congelado.md): as MESMAS rotas do Consultório,
// pelo navegador (wwwroot/assinatura-na-gestao.js). O motor não muda.
builder.Services.AddScoped<IAssinaturaNaTela, AssinaturaNaGestao>();

builder.Services.AddSingleton(CatalogoDaGestao.Embutido());
// O catálogo do Gerente v2 (#15): a moldura só o usa para quem a chave GerenteV2Navegacao alcança.
builder.Services.AddSingleton(new CatalogoDaGestaoV2(CatalogoDaGestao.EmbutidoV2()));
// Convênios, modalidades e especialidades em memória: nos apps quem carrega é a abertura; aqui,
// este serviço — na subida e de novo a cada poucos minutos (o processo vive semanas).
builder.Services.AddHostedService<CatalogosDaGestao>();
builder.Services.AddScoped<SessaoDaConexao>();
builder.Services.AddScoped<NavegacaoDaGestao>();
builder.Services.AddScoped<IHostDaTela, HostDaTelaWeb>();
builder.Services.AddScoped<IPostoDoConsultorio, PostoDaGestao>();
builder.Services.AddScoped<IJanelasDaAgenda, JanelasDaAgendaDaGestao>();
builder.Services.AddScoped<IMarcacaoDeHorario, MarcacaoDaGestao>();
// As pontes que faltavam (nov/2026): sem elas valia o "indisponível" da prévia — a aba Marcar
// abria vazia, "ver na agenda" não abria o dia e a 2ª via do documento dizia "é do aplicativo".
builder.Services.AddScoped<PedidosDaGestao>();
builder.Services.AddScoped<MarcacaoComPedido>();
builder.Services.AddScoped<IJanelasDoAtendimento, JanelasDoAtendimentoDaGestao>();
builder.Services.AddScoped<IAgendaDaVisaoGeral, AgendaDaVisaoGeralDaGestao>();
builder.Services.AddScoped<IBalcaoDaRecepcao, BalcaoDaGestao>();
builder.Services.AddScoped<IJanelasDoAtendimentoClinico, JanelasDoAtendimentoClinicoDaGestao>();
builder.Services.AddScoped<IJanelasDosExames, JanelasDosExamesDaGestao>();
builder.Services.AddScoped<IJanelasDosProntuarios, JanelasDosProntuariosDaGestao>();
builder.Services.AddScoped<IDocumentosDaRecepcao, DocumentosDaGestao>();
// O aviso instantâneo do banco (a grade e o chat relêem quando outra máquina grava).
builder.Services.AddScoped<IAvisosDoBanco, AvisosDoBancoDaGestao>();
builder.Services.AddHostedService<EscutaDoBancoDaGestao>();
builder.Services.AddScoped<CircuitHandler, AtividadeComSessao>();

// O MESMO anel de chaves da API do portal (abre o cookie do aparelho). A gestão só LÊ: nunca
// gera chave — quem gira o anel é a API.
builder.Services.AddDataProtection()
    .SetApplicationName(CookiesDoPortal.AplicacaoDaProtecao)
    .PersistKeysToFileSystem(new DirectoryInfo(chaves))
    .DisableAutomaticKeyGeneration();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(o =>
    {
        o.DetailedErrors = desenvolvimento;
        // Conexão caída não fica guardada no servidor por muito tempo: a tela é de dado de saúde.
        o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(2);
        o.DisconnectedCircuitMaxRetained = 20;
        o.MaxBufferedUnacknowledgedRenderBatches = 10;
    })
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 64 * 1024);

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    // Arquivo estático fora do balde: senão o 3º F5 do minuto (≈100 arquivos cada) deixava a tela em branco (429).
    // D115: o vaivém do circuito aberto tem balde próprio, e o 429 diz quando tentar de novo, em português.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        LimiteDaGestao.Particao(ctx, OrigemDaRequisicao.Obter(ctx, socketPrivado: !string.IsNullOrWhiteSpace(socket))));
    o.OnRejected = LimiteDaGestao.ResponderRecusaAsync;
});

// Nunca registrar corpo, cookie ou exceção com dado de saúde.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Critical);

// Os arquivos de estilo e script, com a folha única e a versão no endereço (D73, #248).
builder.Services.AddSingleton(sp => new ArquivosDaGestao(
    new ManifestEmbeddedFileProvider(typeof(IHostDaTela).Assembly, "Ativos"),
    sp.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider));

var app = builder.Build();
var arquivos = app.Services.GetRequiredService<ArquivosDaGestao>();
// Junta a folha já na subida: um @import sem arquivo impede o serviço de subir, em vez de abrir a tela sem estilo.
arquivos.Endereco(ArquivosDaGestao.FolhaDeEstilo);

app.UsePathBase("/gestao");
// Só /gestao é deste processo: o túnel encaminha só esse caminho, e qualquer outro recebe 404 —
// nada de servir a moldura ou a porta em endereço que o portal não anuncia.
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.PathBase.HasValue) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
    await next();
});
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.CacheControl = "no-store, no-cache, must-revalidate";
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Robots-Tag"] = "noindex, nofollow, noarchive";
    h["Referrer-Policy"] = "no-referrer";
    h["X-Frame-Options"] = "DENY";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    h["Cross-Origin-Resource-Policy"] = "same-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    // style 'unsafe-inline': as telas desenham barras e gráficos com `style="width:…"` no atributo.
    // Nenhum script em linha, nenhuma origem de fora; o WebSocket do Blazor é da mesma origem.
    h["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
        "font-src 'self'; connect-src 'self'; frame-src blob:; worker-src 'none'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    if (!desenvolvimento) h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    await next();
});
app.UseRateLimiter();

// ⛔ A porta: toda requisição precisa da sessão do portal válida para a gestão. Sem ela, a página
// volta ao login do portal; o resto (WebSocket, arquivos) recebe 401. E o WebSocket só é aceito
// vindo da origem do portal (contra o sequestro de WebSocket entre sites — o "CORS" do Blazor).
app.Use(async (ctx, next) =>
{
    {
        // A origem é EXIGIDA no WebSocket e no POST (o navegador sempre a manda nos dois) e, quando vem,
        // tem de ser a do portal. Um GET da mesma origem NÃO traz Origin (o /_blazor/initializers e os
        // arquivos do arranque): exigir ali deixava a gestão em tela branca (403 no próprio arranque).
        var o = ctx.Request.Headers.Origin.ToString().TrimEnd('/');
        var daPropria = string.Equals(o, origem, StringComparison.OrdinalIgnoreCase);
        var exigida = ctx.WebSockets.IsWebSocketRequest || HttpMethods.IsPost(ctx.Request.Method);
        if ((o.Length > 0 && !daPropria) || (exigida && o.Length == 0 && !desenvolvimento))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    var protetor = ctx.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector(CookiesDoPortal.PropositoDispositivo);
    string? dispositivo = null;
    try
    {
        dispositivo = CookiesDoPortal.LerDispositivo(protetor.Unprotect(ctx.Request.Cookies[CookiesDoPortal.Dispositivo] ?? ""),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }
    catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException) { }
    var portal = ctx.RequestServices.GetRequiredService<SessaoDoPortalNaGestao>();
    var token = ctx.Request.Cookies[CookiesDoPortal.Sessao];
    var valida = await portal.ConferirAsync(token, dispositivo, ctx.RequestAborted);
    if (valida is null)
    {
        // Recarregou a página logo depois do Sair em outra aba (D188): o login diz que a sessão foi encerrada.
        if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers.Accept.ToString().Contains("text/html"))
            ctx.Response.Redirect(await portal.EncerradaHaPoucoAsync(token, dispositivo, ctx.RequestAborted)
                ? Clinica.Gestao.Web.Componentes.RaizDaGestao.DestinoAoEncerrar
                : Clinica.Gestao.Web.Componentes.RaizDaGestao.DestinoSemSessao);
        else
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }
    // A sessão renovada no banco (homologação) leva o cookie junto, ao abrir a página: o MESMO token, com as opções
    // que a API usa no login. Os arquivos e o vaivém do circuito não reenviam cookie.
    if (duracao.RenovaComUso && HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers.Accept.ToString().Contains("text/html"))
        ctx.Response.Cookies.Append(CookiesDoPortal.Sessao, ctx.Request.Cookies[CookiesDoPortal.Sessao]!, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/",
            MaxAge = TimeSpan.FromMilliseconds(valida.ExpiraEm - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        });
    ctx.Items[GestaoNaRequisicao.Chave] = valida;
    await next();
});

// Endereço que não é de tela nenhuma: página em português (ou a tela, se o endereço a nomeia), nunca em branco.
app.Use(async (ctx, next) =>
{
    await next();
    await EnderecoDesconhecido.ResponderAsync(ctx, ctx.RequestServices.GetRequiredService<CatalogoDaGestao>());
});

// D73: o arquivo pedido com a versão de agora fica guardado no navegador; todo o resto segue no-store. Vem
// depois da porta (o 401 nunca é guardado) e decide na saída, porque o Blazor escreve o cabeçalho do script dele.
app.Use(async (ctx, next) =>
{
    if (arquivos.Versionado(ctx.Request))
        ctx.Response.OnStarting(() =>
        {
            if (ctx.Response.StatusCode is StatusCodes.Status200OK or StatusCodes.Status206PartialContent or StatusCodes.Status304NotModified)
                ctx.Response.Headers.CacheControl = ArquivosDaGestao.CacheDoVersionado;
            return Task.CompletedTask;
        });
    await next();
});

// As telas: os MESMOS arquivos embutidos que o BlazorWebView dos apps serve; e o script da gestão.
app.UseStaticFiles(new StaticFileOptions { FileProvider = arquivos.Telas });
app.UseStaticFiles();
app.UseAntiforgery();

// D17 (homologação do PR 108, #223): o Sair e a pergunta "a sessão ainda vale?" vão por HTTP, fora do circuito.
// Com o túnel que recusa o WebSocket (D14), o Blazor cai no long polling e cada ida dele passa pela porta:
// revogada a sessão DENTRO do circuito, a ida seguinte já voltava 401, o aviso de saída não chegava e a aba
// ficava em "Tentando reconectar…" com a tela à vista. Aqui quem leva ao login é a resposta do próprio pedido
// (gestaoWeb.sair). Os dois passam pela porta: sem sessão, 401; o POST, só com a Origin da própria gestão (o
// fetch a manda; um <form> sob o no-referrer manda "null").
app.MapPost("/sair", async (HttpContext ctx, SessaoDoPortalNaGestao portal) =>
{
    var valida = (SessaoDoPortalNaGestao.Valida)ctx.Items[GestaoNaRequisicao.Chave]!;
    try { await portal.RevogarAsync(valida.SessaoId, ctx.RequestAborted); }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        // A sessão continua valendo: o navegador diz que não saiu (RaizDaGestao.FraseSairFalhou), não fecha calado.
        Clinica.Application.Diagnostico.Registrar("Gestão web — Sair não conseguiu encerrar a sessão", ex);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    return Results.NoContent();
});
app.MapGet("/sessao", () => Results.NoContent());

app.MapRazorComponents<Clinica.Gestao.Web.Componentes.App>().AddInteractiveServerRenderMode();
app.Run();
return 0;

/// <summary>Para os testes de integração (WebApplicationFactory).</summary>
public partial class Program;
