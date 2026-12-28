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
/// Homologação do PR 108 (D138, F10.8): no Vender pacote não havia "Cadastrar paciente". A busca sem resultado
/// oferece agora o MESMO cadastro do balcão (FormulariosDoPaciente), com o nome digitado, e quem nasce fica
/// escolhido na venda.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PacoteVendaCadastraPacienteBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly TestContext _ctx = new();

    public PacoteVendaCadastraPacienteBlazorTests()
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
    public void D138_a_busca_sem_resultado_cadastra_o_paciente_e_ele_fica_escolhido_na_venda()
    {
        // A camada que desenha o cadastro do paciente, como a Raiz e o Palco a montam.
        _ctx.RenderComponent<Clinica.Ui.Blazor.Componentes.CamadaDoPaciente>();
        var form = _ctx.RenderComponent<PacoteVendaForm>();
        Esperar(() => form.FindAll(".busca input").Count == 1);

        form.Find(".busca input").Input("Fulana Nova Ficticia");
        Esperar(() => form.FindAll(".seletor-cadastrar").Count == 1);
        form.Find(".seletor-cadastrar").Click();

        var formularios = _ctx.Services.GetRequiredService<FormulariosDoPaciente>();
        Esperar(() => formularios.Atual is not null);
        formularios.Atual!.NomeInicial.Should().Be("Fulana Nova Ficticia", "o nome digitado já vem no cadastro");

        int id;
        using (var db = Db())
        {
            var p = new Paciente { Nome = "Fulana Nova Ficticia", Sexo = Sexo.Feminino };
            db.Add(p);
            db.SaveChanges();
            id = p.Id;
        }
        form.InvokeAsync(() => formularios.Responder(formularios.Atual!, new PacienteCadastrado(id, "Fulana Nova Ficticia")));

        Esperar(() => form.FindAll(".seletor-escolhido").Count == 1);
        form.Find(".seletor-escolhido .principal").TextContent.Should().Be("Fulana Nova Ficticia");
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
