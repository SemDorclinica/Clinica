using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O código TUSS da eletroacupuntura nas Configurações (21/12/2026): a tela que o editava saiu do menu novo, e sem ele a
/// eletro não vai para o lote. Clicado de verdade (bUnit), afirmando o banco.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class TussDaEletroNasConfiguracoesTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private const string Campo = "input[aria-label='Código TUSS da eletroacupuntura']";
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public TussDaEletroNasConfiguracoesTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public async Task O_codigo_se_informa_se_apaga_e_o_errado_e_recusado_perto_do_campo()
    {
        using var ctx = Contexto(new HostMudo());
        var tela = Abrir(ctx);
        tela.Find(Campo).Input("31601014");
        Botao(tela, "Salvar código da eletro").Click();
        Esperar(() => tela.FindAll("section[aria-label='Código TUSS da eletroacupuntura'] .aviso.erro").Count == 1);
        Assert.Null(await GravadoAsync());

        tela.Find(Campo).Input("31601022");
        Botao(tela, "Salvar código da eletro").Click();
        Esperar(() => GravadoAsync().GetAwaiter().GetResult() == "31601022");

        Assentar(tela);
        tela.Find(Campo).Input("");
        Botao(tela, "Salvar código da eletro").Click();
        Esperar(() => GravadoAsync().GetAwaiter().GetResult() is null);
    }

    [Fact]
    public void Quem_nao_edita_o_financeiro_ve_o_codigo_e_nao_altera()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Id = _banco.Gerente.Id, Nome = "Faturista Teste", Login = "faturista.teste", Ativo = true, Perfil = PerfilAcesso.Gerente,
            PermissoesNegadas = Permissao.EditarFinanceiro
        });
        using var ctx = Contexto(new HostMudo());
        var tela = Abrir(ctx);
        Assert.True(tela.Find(Campo).HasAttribute("disabled"));
        Assert.True(Botao(tela, "Salvar código da eletro").HasAttribute("disabled"));
    }

    private async Task<string?> GravadoAsync()
    {
        await using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
        return await new ParametrosService(new ClinicaRepositorio(db)).ObterTussDaEletroAsync();
    }

    private static IRenderedComponent<Raiz> Abrir(TestContext ctx)
    {
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ConfiguracoesDaClinica)));
        Assentar(tela);
        return tela;
    }

    private static AngleSharp.Dom.IElement Botao(IRenderedComponent<Raiz> tela, string rotulo)
        => Assert.Single(tela.FindAll("button").Where(b => b.TextContent.Trim() == rotulo).ToList());

    private TestContext Contexto(IHostDaTela host)
    {
        var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(host);
        return ctx;
    }

    private static void Assentar(IRenderedComponent<Raiz> tela)
    {
        var prazo = DateTime.UtcNow + Prazo;
        var anterior = string.Empty;
        var estavel = 0;
        while (DateTime.UtcNow < prazo)
        {
            Thread.Sleep(50);
            var agora = tela.Markup;
            estavel = agora == anterior ? estavel + 1 : 0;
            anterior = agora;
            if (estavel >= 3 && !agora.Contains("class=\"esqueleto\"")) return;
        }
        throw new TimeoutException("A tela não terminou de carregar.");
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            // A tela e o teste dividem a mesma conexão: ler no meio da gravação (5/6) é "ainda não", não falha.
            try { if (condicao()) return; }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
            Thread.Sleep(50);
        }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
