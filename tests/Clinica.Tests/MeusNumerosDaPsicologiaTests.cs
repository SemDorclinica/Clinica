using Bunit;
using Clinica.Application;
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
/// D180 (F10.23): os Meus números da PSICOLOGIA não mostram a "Melhora média da dor (EVA)" — a
/// psicologia não mede a dor pela EVA (a mesma regra que esconde a EVA da folha,
/// <c>TelaDoPacienteNaTela.UsaDorEMapaCorporal</c>). Para o médico, o cartão continua.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class MeusNumerosDaPsicologiaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private readonly BancoDasTelas _banco;

    public MeusNumerosDaPsicologiaTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void D180_a_psicologia_nao_ve_a_melhora_da_dor_EVA_e_o_medico_ve()
    {
        var vinculado = _banco.GerenteVinculadoAProfissional();
        Assert.Contains("Evoluções escritas", Abrir(vinculado));
        Assert.Contains("Melhora média da dor (EVA)", Abrir(vinculado));

        var psicologa = new UsuarioSistema
        {
            Id = vinculado.Id, Nome = vinculado.Nome, Login = vinculado.Login, Perfil = PerfilAcesso.Psicologia,
            SenhaHash = vinculado.SenhaHash, SenhaSalt = vinculado.SenhaSalt, Ativo = true,
            ProfissionalId = vinculado.ProfissionalId
        };
        var daPsicologa = Abrir(psicologa);
        Assert.Contains("Evoluções escritas", daPsicologa);
        Assert.DoesNotContain("Melhora média da dor (EVA)", daPsicologa);
    }

    private string Abrir(UsuarioSistema quem)
    {
        new SessaoUsuario().Entrar(quem);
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
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, typeof(Clinica.Ui.Blazor.Telas.MeusNumeros)));
        tela.WaitForAssertion(() => Assert.Contains("Evoluções escritas", tela.Markup), TimeSpan.FromSeconds(20));
        return tela.Markup;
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
