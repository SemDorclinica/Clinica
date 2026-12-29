using Bunit;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108 (D137, F10.8): em Vender pacote › Pagar agora no cartão, a maquininha e a bandeira
/// eram texto livre, e o nome digitado não casava com a taxa cadastrada no Financeiro. Agora saem da mesma
/// lista (EscolhaDaMaquininha) que o Receber e o Concluir atendimento usam.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PacoteVendaMaquininhaBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly TestContext _ctx = new();

    public PacoteVendaMaquininhaBlazorTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;

        _conexao.Open();
        using (var db = Db())
        {
            db.Database.EnsureCreated();
            var gerente = new UsuarioSistema
            {
                Nome = "Direção (teste)", Login = "direcao", Perfil = PerfilAcesso.Gerente,
                SenhaHash = "-", SenhaSalt = "-", Ativo = true
            };
            db.Add(gerente);
            db.Add(new TaxaCartao { Adquirente = "Maquininha Ficticia", Modalidade = ModalidadeCartao.Debito, Percentual = 1.5m });
            db.Add(new PacoteCatalogo { Nome = "Pacote ficticio", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 500m, ValidadeDias = 180 });
            db.SaveChanges();
            new SessaoUsuario().Entrar(gerente);
        }

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
        _conexao.Dispose();
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    [Fact]
    public void D137_pagar_agora_no_cartao_escolhe_a_maquininha_da_lista_do_Financeiro()
    {
        var form = _ctx.RenderComponent<PacoteVendaForm>();
        Esperar(() => form.FindAll("select").Any(s => s.InnerHtml.Contains("CartaoDebito")));

        form.FindAll("select").First(s => s.InnerHtml.Contains("CartaoDebito")).Change(nameof(FormaPagamento.CartaoDebito));

        Esperar(() => form.Markup.Contains("Escolha a maquininha"));
        var maquininha = form.FindAll("select").Single(s => s.InnerHtml.Contains("Escolha a maquininha"));
        maquininha.QuerySelectorAll("option").Select(o => o.TextContent.Trim())
            .Should().Contain("Maquininha Ficticia");
        form.FindAll("input[maxlength='60']").Should().BeEmpty("a maquininha não é mais digitada à mão");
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
