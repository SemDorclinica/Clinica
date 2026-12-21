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
/// O cabeçalho da tela Repasse (dez/2026: valores por profissional e repasse do mês numa tela só) diz onde a
/// pessoa está, e as duas chaves do repasse abrem a MESMA tela nas duas barras da gestão (v1 e v2): a
/// "repasse-medico" continua existindo para os apps em campo e os atalhos. O grupo do menu é da navegação.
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
    public void As_duas_chaves_do_repasse_abrem_a_mesma_tela(string arquivo)
    {
        var telas = Catalogo(arquivo)[0].GetProperty("itens").EnumerateArray()
            .Where(i => i.GetProperty("chave").GetString() is "repasse-do-mes" or "repasse-medico")
            .Select(i => i.GetProperty("componente").GetString())
            .ToList();
        Assert.Equal(2, telas.Count);
        Assert.All(telas, t => Assert.Equal("RepasseDoMes", t));
    }

    [Fact]
    public void O_titulo_e_Repasse_e_o_sobretitulo_diz_o_setor()
    {
        var (sobretitulo, titulo) = Abrir(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes));
        Assert.Equal("Repasse", titulo);
        Assert.Equal("Equipe · Repasse", sobretitulo);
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
