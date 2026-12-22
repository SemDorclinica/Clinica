using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Clinica.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Assinaturas.Tests;

/// <summary>
/// Quanto dura o login (dez/2026): 2 h fixas por padrão; na homologação, 30 dias renovados pelo uso. Aqui, o
/// que a API responde: a validade no banco, o expiraEm e o cookie andam juntos.
/// </summary>
public sealed class DuracaoDaSessaoHttpTests
{
    private const long Hora = 3_600_000, Dia = 24 * Hora;
    private static long Agora => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Portal:SessaoDias sem Portal:Homologacao: ignorada
    public async Task Fora_da_homologacao_sao_2_horas_fixas_e_nenhum_cookie_novo(bool diasConfigurados)
        => await Rodar(homologacao: false, diasConfigurados, async (c, db) =>
        {
            var (entrada, _) = await Entrar(c);
            Assert.Equal(7200, MaxAge(entrada));
            var prazo = Agora + Hora / 2;
            await db.SessoesTablet.ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiraEm, prazo));
            var (r, j) = await Sessao(c);
            Assert.Null(CookieDaSessao(r));
            Assert.Equal(prazo, (long)j["expiraEm"]!);
            Assert.Equal(prazo, (await db.SessoesTablet.AsNoTracking().SingleAsync()).ExpiraEm);
        });

    [Fact]
    public async Task Na_homologacao_o_uso_renova_o_banco_e_reenvia_o_mesmo_cookie()
        => await Rodar(homologacao: true, false, async (c, db) =>
        {
            var (entrada, token) = await Entrar(c);
            Assert.Equal(30 * 86400, MaxAge(entrada));
            // A sessão aberta na versão anterior, com meia hora de vida: o próximo uso a leva a 30 dias.
            await db.SessoesTablet.ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiraEm, Agora + Hora / 2));
            var (r, j) = await Sessao(c);
            var gravada = (await db.SessoesTablet.AsNoTracking().SingleAsync()).ExpiraEm;
            Assert.InRange(gravada, Agora + 30 * Dia - 60_000, Agora + 30 * Dia);
            Assert.Equal(gravada, (long)j["expiraEm"]!);
            var cookie = CookieDaSessao(r)!;
            Assert.StartsWith($"clinica.tablet={token};", cookie);
            Assert.InRange(MaxAge(cookie), 30 * 86400 - 60, 30 * 86400);
            // As mesmas opções do cookie do login (fora a validade).
            Assert.Equal(SemValidade(entrada), SemValidade(cookie));

            // Sair encerra: o cookie velho não reabre nada nem é reenviado.
            Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/sair", null)).StatusCode);
            c.DefaultRequestHeaders.Add("Cookie", "clinica.tablet=" + token);
            (r, j) = await Sessao(c);
            Assert.Equal("entrada", (string?)j["modo"]);
            Assert.Null(CookieDaSessao(r));
            Assert.Equal("revogada", (await db.SessoesTablet.AsNoTracking().SingleAsync()).Modo);
        });

    [Theory]
    [InlineData("vencida")]
    [InlineData("desativado")]
    public async Task Na_homologacao_a_sessao_que_acabou_volta_a_entrada(string caso)
        => await Rodar(homologacao: true, false, async (c, db) =>
        {
            await Entrar(c);
            var prazo = Agora + (caso == "vencida" ? -1000 : Hora / 2);
            await db.SessoesTablet.ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiraEm, prazo));
            if (caso == "desativado")
                await db.Usuarios.Where(u => u.Login == "medica.demo").ExecuteUpdateAsync(x => x.SetProperty(p => p.Ativo, false));
            var (r, j) = await Sessao(c);
            Assert.Equal("entrada", (string?)j["modo"]);
            Assert.Null(CookieDaSessao(r));
            Assert.Equal(prazo, (await db.SessoesTablet.AsNoTracking().SingleAsync()).ExpiraEm);
        });

    [Fact]
    public async Task Na_homologacao_a_sessao_do_paciente_nao_e_prolongada()
        => await Rodar(homologacao: true, false, async (c, db) =>
        {
            await Entrar(c);
            var prazo = Agora + Hora / 2;
            await db.SessoesTablet.ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiraEm, prazo).SetProperty(p => p.Modo, "paciente"));
            var (r, j) = await Sessao(c);
            Assert.Equal("paciente", (string?)j["modo"]);
            Assert.Equal(prazo, (long)j["expiraEm"]!);
            Assert.InRange(MaxAge(CookieDaSessao(r)!), 1700, 1800); // o cookie acompanha o prazo curto do banco
            Assert.Equal(prazo, (await db.SessoesTablet.AsNoTracking().SingleAsync()).ExpiraEm);
        });

    private static async Task Rodar(bool homologacao, bool dias, Func<HttpClient, ClinicaDbContext, Task> teste)
    {
        var pasta = Path.Combine(Path.GetTempPath(), "clinica-duracao-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        await File.WriteAllTextAsync(Path.Combine(pasta, "index.html"), "<!doctype html><title>Dados fictícios</title>");
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development"); b.UseSetting("Portal:Demo", "true");
            b.UseSetting("ConnectionStrings:Clinica", ""); b.UseSetting("Portal:Interface", pasta);
            b.UseSetting("Portal:BancoDemo", Path.Combine(pasta, "demo.db"));
            b.UseSetting("Portal:DiretorioChaves", Path.Combine(pasta, "chaves"));
            if (homologacao) b.UseSetting("Portal:Homologacao", "true");
            if (dias) b.UseSetting("Portal:SessaoDias", "30");
        });
        try
        {
            var c = f.CreateClient(new() { AllowAutoRedirect = false });
            using var escopo = f.Services.CreateScope();
            await teste(c, escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>());
        }
        finally { Directory.Delete(pasta, true); }
    }

    private static async Task<(string Cookie, string Token)> Entrar(HttpClient c)
    {
        var s = JsonNode.Parse(await c.GetStringAsync("/api/sessao"))!;
        c.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (string?)s["csrf"]);
        var r = await c.PostAsJsonAsync("/api/entrar", new { login = "medica.demo", senha = "TabletDemo#2026" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cookie = CookieDaSessao(r)!;
        return (cookie, cookie.Split(';')[0]["clinica.tablet=".Length..]);
    }

    private static async Task<(HttpResponseMessage R, JsonNode J)> Sessao(HttpClient c)
    {
        var r = await c.GetAsync("/api/sessao");
        return (r, JsonNode.Parse(await r.Content.ReadAsStringAsync())!);
    }

    private static string? CookieDaSessao(HttpResponseMessage r)
        => r.Headers.TryGetValues("Set-Cookie", out var v) ? v.SingleOrDefault(x => x.StartsWith("clinica.tablet=")) : null;
    private static long MaxAge(string cookie) => long.Parse(Regex.Match(cookie, "max-age=([0-9]+)").Groups[1].Value);
    private static string SemValidade(string cookie) => Regex.Replace(cookie, "max-age=[0-9]+", "");
}
