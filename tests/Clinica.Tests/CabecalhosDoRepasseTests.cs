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
/// D99 (F1.6): o cabeçalho do Repasse do mês e o das Regras de repasse dizem onde a pessoa está no menu
/// dela, e o botão ou a aba "Regras de repasse" abre uma tela com esse nome — nas duas barras da gestão
/// (v1 e v2). Na v2 o sobretítulo é o setor (D48); aqui se confere o texto da v1 contra o catálogo.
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

    [Theory]
    [InlineData("catalogo-gestao.json")]
    [InlineData("catalogo-gestao-v2.json")]
    public void D99_toda_porta_das_regras_tem_o_nome_do_titulo_da_tela(string arquivo)
    {
        var (_, titulo) = Abrir(typeof(Clinica.Ui.Blazor.Telas.TabelaDeRepasse));
        Assert.Equal("Regras de repasse", titulo);

        var rotulos = Portas(Catalogo(arquivo), "repasse-medico").ToList();
        Assert.NotEmpty(rotulos);
        Assert.All(rotulos, r => Assert.Equal(titulo, r));
    }

    [Fact]
    public void D99_na_v1_o_sobretitulo_do_repasse_do_mes_e_o_grupo_da_barra_onde_ele_mora()
    {
        var (sobretitulo, titulo) = Abrir(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes));
        Assert.Equal("Repasse do mês", titulo);

        var grupos = Catalogo("catalogo-gestao.json")[0].GetProperty("barra").EnumerateArray()
            .Where(g => g.GetProperty("itens").EnumerateArray().Any(i => i.GetString() == "repasse-do-mes"))
            .Select(g => g.GetProperty("rotulo").GetString()!).ToList();
        Assert.Equal(["Financeiro"], grupos);
        Assert.StartsWith("Financeiro", sobretitulo);
    }

    /// <summary>Os rótulos de todo item e aba do catálogo que abrem a chave.</summary>
    private static IEnumerable<string> Portas(JsonElement catalogo, string chave)
    {
        foreach (var item in catalogo[0].GetProperty("itens").EnumerateArray())
        {
            if (item.GetProperty("chave").GetString() == chave) yield return item.GetProperty("rotulo").GetString()!;
            foreach (var aba in item.GetProperty("abas").EnumerateArray())
                if (aba.GetProperty("chave").GetString() == chave) yield return aba.GetProperty("rotulo").GetString()!;
        }
    }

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
