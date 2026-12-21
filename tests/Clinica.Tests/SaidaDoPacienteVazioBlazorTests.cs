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
/// Homologação do PR 108 (D154, F8.4): no "Nenhum paciente aberto" do Consultório, o "Ir para Pacientes"
/// não respondia para o Profissional — o menu dele não tem Pacientes e a recusa ia para um aviso que só
/// existia com paciente aberto. A saída leva ao Meu dia quando o app não tem Pacientes para a pessoa, e a
/// recusa vira frase na própria tela.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class SaidaDoPacienteVazioBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public SaidaDoPacienteVazioBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void D154_sem_Pacientes_no_menu_o_vazio_leva_ao_Meu_dia()
    {
        var host = new HostQueNavega(["consultorio-meu-dia"]);
        using var ctx = Contexto(host);
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.TelaDoPaciente)));
        Esperar(() => tela.Markup.Contains("Nenhum paciente aberto"));
        Assert.Empty(Botoes(tela, "Ir para Pacientes"));
        Assert.Single(Botoes(tela, "Ir para Meu dia")).Click();
        Assert.Equal(["consultorio-meu-dia"], host.Pedidas);
    }

    [Fact]
    public void D154_com_Pacientes_continua_Pacientes_e_a_recusa_diz_por_que()
    {
        var host = new HostQueNavega(["consultorio-pacientes", "consultorio-meu-dia"]) { Recusa = true };
        using var ctx = Contexto(host);
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.TelaDoPaciente)));
        Esperar(() => tela.Markup.Contains("Nenhum paciente aberto"));
        Assert.Single(Botoes(tela, "Ir para Pacientes")).Click();
        Esperar(() => tela.Markup.Contains("Essa tela não está disponível para o seu acesso."));
        Assert.Equal(["consultorio-pacientes"], host.Pedidas);
    }

    private static List<AngleSharp.Dom.IElement> Botoes(IRenderedComponent<Raiz> tela, string rotulo)
        => tela.FindAll("button").Where(b => b.TextContent.Trim() == rotulo).ToList();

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

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            if (condicao()) return;
            Thread.Sleep(50);
        }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    /// <summary>Conhece só as chaves dadas e anota cada navegação pedida; <see cref="Recusa"/> faz o app dizer não.</summary>
    private sealed class HostQueNavega(IReadOnlyCollection<string> existem) : IHostDaTela
    {
        public List<string> Pedidas { get; } = [];
        public bool Recusa { get; init; }

        public bool TemTela(string chave) => existem.Contains(chave);
        public Task<bool> NavegarAsync(string chave)
        {
            Pedidas.Add(chave);
            return Task.FromResult(!Recusa);
        }
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
