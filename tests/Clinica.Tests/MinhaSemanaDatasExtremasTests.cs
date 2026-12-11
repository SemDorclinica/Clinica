using Bunit;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// R9-A1 (homologação 11/12/2026): na Semana do profissional (<c>consultorio-semana</c>), a data
/// 31/12/9999 mostrava "Não foi possível montar a semana / Value to add was out of range" em
/// r1, r2 e r3. A tela de verdade (bUnit, sobre os serviços do app e as sementes da prévia):
/// a data extrema é trazida para a ponta da agenda, com aviso na própria tela e sem falha; e as
/// setas apagam na ponta em vez de levar além dela.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class MinhaSemanaDatasExtremasTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public MinhaSemanaDatasExtremasTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    private static DateOnly Hoje => DateOnly.FromDateTime(DateTime.Today);

    [Theory]
    [InlineData("9999-12-31", false)]
    [InlineData("0001-01-01", true)]
    [InlineData("1900-01-01", true)]
    public void Data_extrema_vira_aviso_e_a_semana_da_ponta(string digitada, bool paraTras)
    {
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.MinhaSemana)));
        Assentar(tela);

        tela.Find("input.con-data").Change(digitada);
        Assentar(tela);

        Assert.DoesNotContain("Não foi possível montar a semana", tela.Markup);
        Assert.DoesNotContain("out of range", tela.Markup);
        var ponta = paraTras ? MinhaSemanaNaTela.PrimeiroDia : MinhaSemanaNaTela.UltimoDia(Hoje);
        Assert.Contains($"mostrando a semana de {ponta:dd/MM/yyyy}", tela.Find(".con-navegador + .aviso").TextContent);
        Assert.Equal(ponta.ToString("yyyy-MM-dd"), tela.Find("input.con-data").GetAttribute("value"));
        // Na ponta, a seta que levaria além dela fica apagada; a outra continua andando.
        var alem = tela.Find(paraTras ? "button[aria-label='Semana anterior']" : "button[aria-label='Próxima semana']");
        var volta = tela.Find(paraTras ? "button[aria-label='Próxima semana']" : "button[aria-label='Semana anterior']");
        Assert.True(alem.HasAttribute("disabled"));
        Assert.False(volta.HasAttribute("disabled"));

        // Voltar para "Esta semana" tira o aviso.
        tela.FindAll("button").First(b => b.TextContent.Trim() == "Esta semana").Click();
        Assentar(tela);
        Assert.Empty(tela.FindAll(".con-navegador + .aviso"));
    }

    private TestContext Contexto()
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
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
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
