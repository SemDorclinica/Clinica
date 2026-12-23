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
/// A EVOLUÇÃO PENDENTE no Meu dia (dez/2026, pedido do dono): o paciente chegou ontem e a evolução
/// não foi salva (a semente do posto). Para quem atende, o aviso no topo diz quantas e que elas
/// contam no repasse ao evoluir; a lista abre sozinha UMA vez por dia nesta sessão do aplicativo, e
/// fechar não bloqueia a tela.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class MeuDiaEvolucaoPendenteBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private readonly BancoDasTelas _banco;

    public MeuDiaEvolucaoPendenteBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Quem_atende_ve_o_aviso_e_a_lista_abre_sozinha_so_na_primeira_vez_do_dia()
    {
        new SessaoUsuario().Entrar(_banco.GerenteVinculadoAProfissional());
        using var ctx = Contexto();

        var primeira = ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, typeof(Clinica.Ui.Blazor.Telas.MeuDia)));
        primeira.WaitForAssertion(() => Assert.Contains("Sessões sem evolução", primeira.Markup), TimeSpan.FromSeconds(20));
        Assert.Contains("de dias anteriores sem evolução", primeira.Markup);
        Assert.Contains("no seu repasse", primeira.Markup);
        Assert.Contains("Sônia Valadares Pinto", primeira.Markup);
        Assert.Contains("Ainda não conta", primeira.Markup);
        Assert.DoesNotContain("2ª guia", primeira.Markup);

        // D203 (homologação de 21/12/2026): com o aviso na tela, ele é a única porta para a lista. O botão do cabeçalho
        // repetia a contagem e a porta, e a 390 px os dois ficavam empilhados.
        Assert.DoesNotContain(primeira.FindAll(".cabecalho button"), b => b.TextContent.Contains("sem evolução"));
        Assert.Single(primeira.FindAll("button"), b => b.TextContent.Trim() == "Evoluir agora");

        // Fechar não bloqueia nada: a lista sai e o dia continua na tela.
        primeira.FindAll("button").First(b => b.TextContent.Trim() == "Fechar").Click();
        primeira.WaitForAssertion(() => Assert.DoesNotContain("Sessões sem evolução", primeira.Markup), TimeSpan.FromSeconds(5));
        Assert.Contains("Evoluir agora", primeira.Markup);

        // A mesma pessoa abre o Meu dia de novo no mesmo dia: o aviso fica, a lista não abre sozinha.
        var segunda = ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, typeof(Clinica.Ui.Blazor.Telas.MeuDia)));
        segunda.WaitForAssertion(() => Assert.Contains("Evoluir agora", segunda.Markup), TimeSpan.FromSeconds(20));
        Assert.DoesNotContain("Sessões sem evolução", segunda.Markup);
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
        ctx.Services.AddSingleton<IHostDaTela, HostDoTeste>();
        return ctx;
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
