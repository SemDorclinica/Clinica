using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Clinica.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Clinica.Assinaturas.Tests;

/// <summary>
/// D81 (dez/2026): o Sair repetido. Dois POST /api/sair da mesma sessão ao mesmo tempo (o clique repetido,
/// o Sair por inatividade em duas abas) disputavam a mesma linha: o segundo perdia na Versao, respondia 409
/// e gravava "Falha de persistência do portal" no registro. A corrida é provocada sem depender de relógio:
/// o primeiro Sair já leu a sessão e, no instante em que vai gravar, o segundo Sair acontece inteiro.
/// </summary>
public sealed class SairHttpTests
{
    private const string Senha = "TabletDemo#2026";

    [Fact]
    public async Task Dois_Sair_juntos_encerram_a_sessao_sem_409_e_sem_linha_de_erro()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "clinica-sair-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        await File.WriteAllTextAsync(Path.Combine(pasta, "index.html"), "<!doctype html><title>Dados fictícios</title>");
        var banco = Path.Combine(pasta, "demo.db");
        var corrida = new SairNoMeioDaGravacao();
        var registro = new RegistroDeErros();
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development"); b.UseSetting("Portal:Demo", "true");
            b.UseSetting("ConnectionStrings:Clinica", ""); b.UseSetting("Portal:Interface", pasta);
            b.UseSetting("Portal:BancoDemo", banco);
            b.UseSetting("Portal:DiretorioChaves", Path.Combine(pasta, "chaves"));
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<DbContextOptions<ClinicaDbContext>>();
                s.AddDbContext<ClinicaDbContext>(o => o.UseSqlite($"Data Source={banco}").AddInterceptors(corrida));
                s.AddSingleton<ILoggerProvider>(registro);
            });
        });
        try
        {
            // 1) O Sair simples continua 204; repetido depois, sem sessão, é 401, que o posto já aceita.
            var c = await Entrar(f);
            Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/api/sair", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/api/sair", null)).StatusCode);

            // 2) Dois Sair juntos: os dois terminam com 204 e a sessão encerrada.
            c = await Entrar(f);
            corrida.Armar(() => c.PostAsync("/api/sair", null));
            var primeiro = await c.PostAsync("/api/sair", null);
            Assert.NotNull(corrida.Segundo); // a corrida aconteceu de fato
            Assert.Equal(HttpStatusCode.NoContent, corrida.Segundo!.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, primeiro.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/clinico/dia")).StatusCode);

            using (var escopo = f.Services.CreateScope())
            {
                var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
                Assert.Equal(2, await db.SessoesTablet.CountAsync(x => x.Modo == "revogada"));
                Assert.Equal(0, await db.SessoesTablet.CountAsync(x => x.Modo != "revogada"));
            }
            Assert.Empty(registro.Erros);
        }
        finally { Directory.Delete(pasta, true); }
    }

    private static async Task<HttpClient> Entrar(WebApplicationFactory<Program> f)
    {
        var c = f.CreateClient(new() { AllowAutoRedirect = false });
        var s = JsonNode.Parse(await c.GetStringAsync("/api/sessao"))!;
        c.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (string?)s["csrf"]);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/entrar", new { login = "medica.demo", senha = Senha })).StatusCode);
        return c;
    }

    /// <summary>Segura o primeiro UPDATE da sessão até o outro Sair terminar, e só então o deixa gravar.</summary>
    private sealed class SairNoMeioDaGravacao : DbCommandInterceptor
    {
        private Func<Task<HttpResponseMessage>>? _outroSair;
        public HttpResponseMessage? Segundo { get; private set; }
        public void Armar(Func<Task<HttpResponseMessage>> outroSair) => _outroSair = outroSair;

        private async Task SegurarAsync(DbCommand comando)
        {
            if (comando.CommandText.Contains("UPDATE \"SessoesTablet\"", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _outroSair, null) is { } outro)
                Segundo = await outro();
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand comando,
            CommandEventData dados, InterceptionResult<DbDataReader> resultado, CancellationToken ct = default)
        { await SegurarAsync(comando); return resultado; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand comando,
            CommandEventData dados, InterceptionResult<int> resultado, CancellationToken ct = default)
        { await SegurarAsync(comando); return resultado; }
    }

    private sealed class RegistroDeErros : ILoggerProvider
    {
        public ConcurrentQueue<string> Erros { get; } = new();
        public ILogger CreateLogger(string categoria) => new Registro(categoria, Erros);
        public void Dispose() { }

        private sealed class Registro(string categoria, ConcurrentQueue<string> erros) : ILogger
        {
            public IDisposable? BeginScope<T>(T estado) where T : notnull => null;
            public bool IsEnabled(LogLevel nivel) => nivel >= LogLevel.Error;
            public void Log<T>(LogLevel nivel, EventId id, T estado, Exception? ex, Func<T, Exception?, string> formato)
            {
                if (nivel >= LogLevel.Error) erros.Enqueue($"{categoria}: {formato(estado, ex)}");
            }
        }
    }
}
