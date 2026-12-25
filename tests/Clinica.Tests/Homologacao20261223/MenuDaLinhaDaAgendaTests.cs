using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Tests.Homologacao20261222;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D268 (homologação do PR 112): o "⋯" da linha da Agenda era um menu próprio: pelo teclado abria no canto da tela, sem foco e
/// sem setas. Agora é o menu da casa (MenuDeContexto). A posição e o foco são do js/menu-de-contexto.js, conferidos em
/// tools/responsivo/formularios-da-gestao.mjs.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class MenuDaLinhaDaAgendaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public MenuDaLinhaDaAgendaTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public async Task O_menu_da_linha_e_o_da_casa_e_a_escolha_age_na_linha_certa()
    {
        const string nome = "Fictícia D268";
        using var ctx = Contexto();
        using (var escopo = ctx.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            var paciente = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino, Telefone = "22999990000" };
            var prof = new Profissional { Nome = "Dra. D268" };
            db.AddRange(paciente, prof);
            await db.SaveChangesAsync();
            await escopo.ServiceProvider.GetRequiredService<AgendaService>().AgendarAsync(
                paciente.Id, DateTime.Today.AddHours(23), ModalidadeAtendimento.AcupunturaComEletro, null, profissionalId: prof.Id);
        }

        var tela = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.AgendaDoDia>();
        AngleSharp.Dom.IElement Botao() => tela.FindAll("button").First(b => b.GetAttribute("aria-label") == $"Mais ações de {nome}");
        tela.WaitForAssertion(() => tela.FindAll("button").Should().Contain(b => b.GetAttribute("aria-label") == $"Mais ações de {nome}"), Prazo);
        tela.FindAll("[role=menu]").Should().BeEmpty();

        Botao().Click();
        var menu = tela.WaitForElement(".menu-contexto[role=menu]", Prazo);
        menu.GetAttribute("aria-label").Should().Be($"Ações de {nome}");
        Botao().GetAttribute("aria-expanded").Should().Be("true");
        tela.FindAll(".rd-menu-lista").Should().BeEmpty();
        var itens = tela.FindAll(".menu-contexto [role=menuitem]");
        itens.Should().HaveCountGreaterThan(1);
        itens.Should().Contain(i => i.ClassList.Contains("perigo"), "cancelar continua em vermelho");

        // A pergunta é da camada de diálogos, fora desta tela, e só abre depois de duas leituras no banco. A Agenda não se
        // redesenha nessa hora: quem avisa é o próprio Dialogos (o WaitForAssertion só confere de novo quando a tela muda).
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();
        var abriu = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogos.Mudou += () => { if (dialogos.Atual is not null) abriu.TrySetResult(); };

        itens.First(i => i.ClassList.Contains("perigo") && i.TextContent.Contains("Cancelar")).Click();
        await abriu.Task.WaitAsync(Prazo);
        dialogos.Atual!.Mensagem.Should().Contain(nome);
        tela.WaitForAssertion(() => tela.FindAll(".menu-contexto").Should().BeEmpty(), Prazo);
        Botao().GetAttribute("aria-expanded").Should().Be("false");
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
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
        return ctx;
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(true);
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
