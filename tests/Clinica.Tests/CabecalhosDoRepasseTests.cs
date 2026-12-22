using System.Text.Json;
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
/// O cabeçalho da tela Repasse diz onde a pessoa está, e a chave antiga das regras ("repasse-medico", dos apps em
/// campo e dos atalhos) continua levando ao repasse nas duas barras da gestão (v1 e v2). O grupo do menu é da navegação.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class CabecalhosDoRepasseTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private readonly BancoDasTelas _banco;

    public CabecalhosDoRepasseTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Na_barra_de_sempre_as_duas_chaves_do_repasse_abrem_a_mesma_tela()
    {
        var itens = Itens("catalogo-gestao.json");
        Assert.Equal("RepasseDoMes", itens["repasse-do-mes"]);
        Assert.Equal("RepasseDoMes", itens["repasse-medico"]);
        Assert.Equal("ValoresDoRepasse", itens["valores-do-repasse"]);
    }

    /// <summary>
    /// Nova Gestão (21/12/2026): os valores viraram uma aba. A chave antiga das regras saiu do catálogo v2 e o endereço
    /// salvo abre os valores, que é o que ela mostrava; o repasse do mês continua na chave dele.
    /// </summary>
    [Fact]
    public void Na_gestao_nova_a_chave_antiga_das_regras_abre_os_valores_do_repasse()
    {
        var itens = Itens("catalogo-gestao-v2.json");
        Assert.Equal("RepasseDoMes", itens["repasse-do-mes"]);
        Assert.Equal("ValoresDoRepasse", itens["valores-do-repasse"]);
        Assert.DoesNotContain("repasse-medico", itens.Keys);
        Assert.Equal("valores-do-repasse",
            Catalogo("catalogo-gestao-v2.json")[0].GetProperty("substituidas").GetProperty("repasse-medico").GetString());
    }

    [Fact]
    public void O_titulo_e_Repasse_do_mes_e_o_sobretitulo_diz_o_setor()
    {
        var (sobretitulo, titulo) = Abrir(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes));
        Assert.Equal("Repasse do mês", titulo);
        Assert.Equal("Equipe · Repasse", sobretitulo);
    }

    /// <summary>As telas do catálogo: chave e componente que ela abre.</summary>
    private static Dictionary<string, string?> Itens(string arquivo)
        => Catalogo(arquivo)[0].GetProperty("itens").EnumerateArray()
            .ToDictionary(i => i.GetProperty("chave").GetString()!, i => i.GetProperty("componente").GetString());

    private static JsonElement Catalogo(string arquivo)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Gestao.Web", arquivo))).RootElement;
    }

    private (string Sobretitulo, string Titulo) Abrir(Type tipo)
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela, HostDoTeste>();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, tipo));
        tela.WaitForAssertion(() => Assert.NotEmpty(tela.FindAll(".cabecalho h1")), TimeSpan.FromSeconds(20));
        return (tela.Find(".cabecalho .sobretitulo").TextContent.Trim(), tela.Find(".cabecalho h1").TextContent.Trim());
    }

    private sealed class HostDoTeste : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho,
            IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao)
            => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public bool TemTela(string chave) => false;
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
