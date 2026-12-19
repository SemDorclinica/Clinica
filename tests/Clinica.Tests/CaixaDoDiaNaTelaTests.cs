using Bunit;
using Clinica.Application;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108 (D47): na v2, a aba Entradas › Caixa do dia abria o Caixa do mês, com Mês marcado
/// e o total do mês. A aba abre agora pela chave "caixa-do-dia" (CaixaDoDia), já em Hoje; o Caixa de
/// sempre, o da v1, continua abrindo no mês.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class CaixaDoDiaNaTelaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(30);
    private readonly BancoDasTelas _banco;

    public CaixaDoDiaNaTelaTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Theory]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.CaixaDoDia), "Hoje", "Caixa de hoje")]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.Caixa), "Mês", "Caixa do mês")]
    public void D47_a_aba_Caixa_do_dia_abre_em_Hoje_e_o_Caixa_de_sempre_no_mes(Type tela, string marcado, string titulo)
    {
        using var ctx = Contexto();
        var corte = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, tela));
        Esperar(() => corte.FindAll(".segmentado[aria-label='Período do caixa'] button").Count == 2);

        var pressionado = corte.FindAll(".segmentado[aria-label='Período do caixa'] button")
            .Single(b => b.GetAttribute("aria-pressed") == "true");
        Assert.Equal(marcado, pressionado.TextContent.Trim());
        Assert.Contains(titulo, corte.Find("h1").TextContent);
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

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo) { if (condicao()) return; Thread.Sleep(50); }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho, IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
