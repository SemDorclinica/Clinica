using Bunit;
using Clinica.Application;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Formularios.Recepcao;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A Nova autorização da ficha (D215, homologação do PR 112): a lista oferecia o "A definir" e o Particular, que não geram
/// guia, e a senha gravada neles não servia para nenhuma. O convênio do paciente continua marcado ao abrir.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class AutorizacaoFormBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly Paciente _paciente = new() { Nome = "Marta Fictícia", Convenio = Convenio.Amil, ConvenioCodigo = "Amil" };
    private int _gravou;

    public AutorizacaoFormBlazorTests()
    {
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        var gerente = new UsuarioSistema
        {
            Nome = "Recepção fictícia", Login = "recepcao.autorizacao", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(gerente);
        db.Add(_paciente);
        db.Add(ConvenioCadastro.ADefinir());
        db.Add(new ConvenioCadastro { Codigo = "Desligado", Nome = "Convênio desligado", Familia = Convenio.Personalizado, Ativo = false });
        db.SaveChanges();
        new SessaoUsuario().Entrar(gerente);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    [Fact]
    public void D215_a_lista_so_oferece_quem_gera_guia_e_o_convenio_do_paciente_ja_vem_marcado()
    {
        using var ctx = Contexto();
        var form = Abrir(ctx, "Amil");

        Assert.Equal("Amil", form.Find("select").GetAttribute("value"));
        var oferecidos = Oferecidos(form);
        Assert.Contains("Amil", oferecidos);
        Assert.Contains("Petrobras", oferecidos);
        Assert.DoesNotContain(ConvenioCadastro.CodigoParticular, oferecidos);
        Assert.DoesNotContain(ConvenioCadastro.CodigoADefinir, oferecidos);
        Assert.DoesNotContain("Desligado", oferecidos);
        Assert.DoesNotContain(string.Empty, oferecidos);

        Gravar(form);
        Esperar(() => _gravou == 1);
        Assert.Equal("Amil", Assert.Single(Autorizacoes()).ConvenioCodigo);
    }

    [Theory]
    [InlineData(ConvenioCadastro.CodigoParticular)]
    [InlineData(ConvenioCadastro.CodigoADefinir)]
    [InlineData(null)]
    public void D215_sem_convenio_que_gere_guia_a_pessoa_escolhe_antes_de_gravar(string? doPaciente)
    {
        using var ctx = Contexto();
        var form = Abrir(ctx, doPaciente);
        Assert.Equal(string.Empty, Oferecidos(form)[0]);

        Gravar(form);
        Esperar(() => form.FindAll(".campo-erro").Count == 1);
        Assert.Equal("Escolha o convênio que autorizou as sessões.", form.Find(".campo-erro").TextContent);
        Assert.Empty(Autorizacoes());
        Assert.Equal(0, _gravou);

        form.Find("select").Change("Petrobras");
        Assert.Empty(form.FindAll(".campo-erro"));
        Gravar(form);
        Esperar(() => _gravou == 1);
        Assert.Equal("Petrobras", Assert.Single(Autorizacoes()).ConvenioCodigo);
    }

    [Theory]
    [InlineData(ConvenioCadastro.CodigoADefinir, "A definir (importado sem convênio)")]
    [InlineData("Desligado", "Convênio desligado")]
    public void D215_a_autorizacao_antiga_abre_no_convenio_dela_e_corrigir_a_validade_nao_o_troca(string codigo, string nome)
    {
        int id;
        using (var db = Banco())
        {
            var antiga = new AutorizacaoSessoes
            {
                PacienteId = _paciente.Id, Convenio = Convenio.Personalizado, ConvenioCodigo = codigo, Numero = "TESTE-215",
                DataEmissao = Hoje, DataValidade = Hoje.AddDays(30), QuantidadeAutorizada = 10
            };
            db.Add(antiga);
            db.SaveChanges();
            id = antiga.Id;
        }
        using var ctx = Contexto();
        var form = Abrir(ctx, "Amil", id);

        Assert.Equal(codigo, form.Find("select").GetAttribute("value"));
        Assert.Contains(form.FindAll("select option"), o => o.TextContent.Trim() == nome);

        form.FindAll("input[type='date']").Last().Change(Hoje.AddDays(60).ToString("yyyy-MM-dd"));
        Gravar(form);
        Esperar(() => _gravou == 1);
        var gravada = Assert.Single(Autorizacoes());
        Assert.Equal((codigo, Hoje.AddDays(60)), (gravada.ConvenioCodigo, gravada.DataValidade));
    }

    // ---------------------------------------------------------------------------------------- apoio

    private static List<string> Oferecidos(IRenderedComponent<AutorizacaoForm> form)
        => form.FindAll("select option").Select(o => o.GetAttribute("value") ?? string.Empty).ToList();

    private static void Gravar(IRenderedComponent<AutorizacaoForm> form) => form.Find(".modal-rodape button.botao.primario").Click();

    private List<AutorizacaoSessoes> Autorizacoes()
    {
        using var db = Banco();
        return db.Set<AutorizacaoSessoes>().AsNoTracking().Where(a => a.PacienteId == _paciente.Id).ToList();
    }

    private IRenderedComponent<AutorizacaoForm> Abrir(TestContext ctx, string? convenio, int? autorizacaoId = null)
    {
        var form = ctx.RenderComponent<AutorizacaoForm>(p => p
            .Add(x => x.PacienteId, _paciente.Id)
            .Add(x => x.AutorizacaoId, autorizacaoId)
            .Add(x => x.ConvenioPadrao, convenio)
            .Add(x => x.AoConcluir, () => { _gravou++; })
            .Add(x => x.AoFechar, () => { }));
        Esperar(() => form.FindAll("select").Count == 1);
        return form;
    }

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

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
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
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

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> AbrirPreviaAsync(byte[] pdf, string nomeSugerido) => Task.FromResult<string?>(null);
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
