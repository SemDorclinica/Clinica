using System.Text.RegularExpressions;
using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// "Remarcar na agenda" (Confirmações e WhatsApp, 22/12/2026) abria a agenda em HOJE: o pedido do dia ia para a Grade, que
/// não o lê. Quem lê é a Agenda do dia (<c>fila</c>). Se a tela não abre, o pedido não fica esperando a próxima visita.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PedidoDoDiaChegaNaAgendaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public PedidoDoDiaChegaNaAgendaTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Toda_tela_que_pede_um_dia_navega_para_a_agenda_que_le_o_pedido()
    {
        var telas = Directory.GetFiles(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Telas"), "*.razor", SearchOption.AllDirectories)
            .Select(f => (Nome: Path.GetFileName(f), Texto: File.ReadAllText(f)))
            .Where(t => Regex.IsMatch(t.Texto, @"PedidoDaAgendaDoDia>\(\)(\?|;)[\s\S]{0,60}\.Definir\(")).ToList();
        telas.Select(t => t.Nome).Should().Contain(["ConfirmacoesDeAgenda.razor", "ConversasDoWhatsApp.razor"]);
        foreach (var (nome, texto) in telas)
            foreach (Match m in Regex.Matches(texto, @"\.Definir\(DateOnly[\s\S]{0,300}?NavegarAsync\((?<c>[^)]*)\)"))
                m.Groups["c"].Value.Should().Be("\"fila\"", $"{nome}: a Grade não lê o pedido do dia");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Remarcar_nas_Confirmacoes_leva_o_dia_da_sessao_para_a_Agenda_do_dia(bool abre)
    {
        var amanha = DateTime.Today.AddDays(1);
        var nome = abre ? "Remarca Abre" : "Remarca Naoabre";
        var host = new HostQueAnota { Abre = abre };
        using var ctx = Contexto(host);
        using (var escopo = ctx.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            var paciente = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino, Telefone = "22999990000" };
            var prof = new Profissional { Nome = "Dra. " + nome };
            db.AddRange(paciente, prof);
            await db.SaveChangesAsync();
            await escopo.ServiceProvider.GetRequiredService<AgendaService>().AgendarAsync(
                paciente.Id, amanha.AddHours(10), ModalidadeAtendimento.AcupunturaComEletro, null, profissionalId: prof.Id);
            await escopo.ServiceProvider.GetRequiredService<CampanhaService>().GerarConfirmacoesAsync(DateOnly.FromDateTime(amanha));
        }

        var tela = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.ConfirmacoesDeAgenda>();
        var rotulo = $"Registrar que {nome} pediu para remarcar";
        tela.WaitForAssertion(() => tela.FindAll("button").Should().Contain(b => b.GetAttribute("aria-label") == rotulo), Prazo);
        tela.FindAll("button").First(b => b.GetAttribute("aria-label") == rotulo).Click();

        tela.WaitForAssertion(() => host.Pedidas.Should().Equal("fila"), Prazo);
        var pedido = ctx.Services.GetRequiredService<PedidoDaAgendaDoDia>();
        if (abre) pedido.Consumir()!.Value.Dia.Should().Be(DateOnly.FromDateTime(amanha));
        else tela.WaitForAssertion(() => pedido.Consumir().Should().BeNull("sem a tela, o pedido não espera a próxima visita"), Prazo);
    }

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
        ctx.Services.AddSingleton(host);
        return ctx;
    }

    private sealed class HostQueAnota : IHostDaTela
    {
        public bool Abre { get; init; }
        public List<string> Pedidas { get; } = [];
        public Task<bool> NavegarAsync(string chave) { Pedidas.Add(chave); return Task.FromResult(Abre); }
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
