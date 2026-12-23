using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// As abas Hoje e Conferir de "Contas a pagar/receber" (dez/2026), clicadas sobre os serviços do app e um SQLite próprio:
/// o verbo da linha grava, "Fechar o mês" trava e reabre com motivo, e quem só vê não mexe.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ContasDaGestaoBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly MesAnterior = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(-1);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly TestContext _ctx = new();
    private readonly HostQueAnota _host = new();

    public ContasDaGestaoBlazorTests()
    {
        var ptBr = new CultureInfo("pt-BR");
        CultureInfo.CurrentCulture = ptBr;
        CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using (var db = Db()) db.Database.EnsureCreated();
        Entrar(PerfilAcesso.Gerente);

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(_host);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
        _conexao.Dispose();
    }

    [Fact]
    public void Hoje_paga_a_conta_pela_linha_e_nao_fala_em_saldo()
    {
        var id = Semear(new LancamentoFinanceiro
            { Tipo = TipoLancamento.Saida, Valor = 80m, Data = Hoje, DataVencimento = Hoje, Descricao = "Conta de luz", Contraparte = "Light" });
        var tela = _ctx.RenderComponent<ContasHoje>();

        tela.WaitForAssertion(() => tela.Markup.Should().Contain("Pede você").And.Contain("Light"), Prazo);
        tela.Markup.Should().NotContainEquivalentOf("saldo").And.NotContainEquivalentOf("banco");
        Botao(tela, "Pagar").Click();
        tela.WaitForAssertion(() => tela.FindAll("[role=dialog] select").Should().NotBeEmpty(), Prazo);
        tela.Find("[role=dialog] select").Change(nameof(FormaPagamento.Pix));
        tela.Find("[role=dialog] .botao.primario:not([disabled])").Click();

        tela.WaitForAssertion(() => { using var db = Db(); db.Set<LancamentoFinanceiro>().Single(l => l.Id == id).Status.Should().Be(StatusLancamento.Realizado); }, Prazo);
    }

    [Fact]
    public void Hoje_mostra_o_outro_atrasado_em_vez_de_dizer_que_nao_ha_atraso()
    {
        Semear(new LancamentoFinanceiro
            { Tipo = TipoLancamento.Entrada, Valor = 350m, Data = Hoje, DataVencimento = Hoje.AddDays(-3), Descricao = "Sublocação", Contraparte = "Sala 2" });
        var tela = _ctx.RenderComponent<ContasHoje>();
        tela.WaitForAssertion(() => tela.Markup.Should().Contain("já deviam ter entrado").And.Contain("Sala 2").And.NotContain("Nenhum atraso"), Prazo);
    }

    [Fact]
    public async Task Hoje_troca_o_periodo_sem_reler_e_leva_para_conferir()
    {
        Semear(new LancamentoFinanceiro
            { Tipo = TipoLancamento.Saida, Valor = 4321m, Data = Hoje, DataVencimento = Hoje.AddDays(60), Descricao = "IPTU" });
        var tela = _ctx.RenderComponent<ContasHoje>();

        tela.WaitForAssertion(() => tela.Find(".dinheiro-lado.sai .total").TextContent.Should().NotContain("4.321"), Prazo);
        // Na fila da tela: fora dela o Click volta antes de a tela, ainda ocupada, atender (CI 21/12/2026).
        await tela.InvokeAsync(() => Botao(tela, "Próximos 90 dias").Click());
        tela.Find(".dinheiro-lado.sai .total").TextContent.Should().Contain("4.321,00");
        Botao(tela, "Fechar").Click();
        tela.WaitForAssertion(() => _host.Chaves.Should().Equal("contas-conferir"), Prazo);
    }

    /// <summary>
    /// D249: lançada do outro lado, a conta entrava e a lista ficava onde estava; quem lançou lia "registrada" e não a via.
    /// O caminho é o da pessoa: abre a janela, troca (ou não) o lado, preenche e registra.
    /// </summary>
    [Theory]
    [InlineData("A pagar", "A receber")]
    [InlineData("A receber", "A pagar")]
    [InlineData("A pagar", "A pagar")]
    [InlineData("A receber", "A receber")]
    public async Task D249_a_conta_nova_aparece_na_lista_do_lado_em_que_foi_lancada(string daLista, string daConta)
    {
        var tela = _ctx.RenderComponent<Contas>();
        tela.WaitForAssertion(() => tela.FindAll("[aria-label='Lado das contas'] button").Should().HaveCount(2), Prazo);
        await tela.InvokeAsync(() => Lado(tela, "Lado das contas", daLista).ClickAsync(new()));
        await tela.InvokeAsync(() => Botao(tela, "Nova conta").ClickAsync(new()));

        await tela.InvokeAsync(() => Lado(tela, "Tipo", daConta).ClickAsync(new()));
        await tela.InvokeAsync(() => tela.Find("[role=dialog] input.campo[maxlength='200']").InputAsync(new() { Value = "TESTE D249" }));
        await tela.InvokeAsync(() => tela.Find("[role=dialog] input.campo.valor").InputAsync(new() { Value = "80,00" }));
        await tela.InvokeAsync(() => Botao(tela, "Registrar conta").ClickAsync(new()));

        tela.WaitForAssertion(() =>
        {
            tela.FindAll("[role=dialog]").Should().BeEmpty("a janela fecha quando a conta entra");
            Lado(tela, "Lado das contas", daConta).GetAttribute("aria-pressed").Should().Be("true");
            tela.Find("tbody").TextContent.Should().Contain("TESTE D249");
        }, Prazo);
    }

    /// <summary>D258: sem o espaço escrito, o Razor colava a frase no link ("por suposição emQuanto entra em dezembro").</summary>
    [Fact]
    public async Task D258_a_frase_do_convenio_sem_prazo_nao_cola_no_link_da_mesa()
    {
        using (var db = Db())
        {
            db.Convenios.Add(new ConvenioCadastro { Codigo = "Unimed", Nome = "Unimed TESTE", Familia = Convenio.UnimedPadrao, Ativo = true });
            db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 100m });
            var paciente = new Paciente { Nome = "Paciente TESTE", Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "Unimed" };
            db.Add(paciente);
            db.SaveChanges();
            var repo = new ClinicaRepositorio(db);
            await new AtendimentoService(repo).LancarAsync(paciente.Id, Hoje, ModalidadeAtendimento.AcupunturaSimples);
            await repo.SalvarAsync();
        }
        var tela = _ctx.RenderComponent<CaixaDosProximosDias>();
        tela.WaitForAssertion(() => Regex.Replace(tela.Find("[aria-label='Semana a semana'] .cartao-titulo").TextContent, @"\s+", " ")
            .Should().Contain("por suposição em Quanto entra em"), Prazo);
    }

    private static IElement Lado(IRenderedComponent<Contas> tela, string grupo, string lado)
        => tela.FindAll($"[aria-label='{grupo}'] button").First(b => b.TextContent.Trim() == lado);

    [Fact]
    public void Conferir_fecha_o_mes_anterior_e_reabre_com_motivo()
    {
        var tela = _ctx.RenderComponent<ContasConferir>();
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();
        tela.WaitForAssertion(() => tela.Markup.Should().Contain("Antes de fechar").And.Contain("Nenhum mês fechado ainda"), Prazo);

        tela.Find(".conferir-rodape .botao").Click();
        tela.WaitForAssertion(() => dialogos.Atual.Should().NotBeNull(), Prazo);
        dialogos.Responder(dialogos.Atual!, confirmou: true);
        tela.WaitForAssertion(() => tela.Find(".conferir-rodape .botao").TextContent.Should().Contain("Reabrir"), Prazo);
        using (var db = Db()) db.Set<FechamentoDoMes>().Single().Mes.Should().Be(MesAnterior);

        tela.Find(".conferir-rodape .botao").Click();
        tela.WaitForAssertion(() => dialogos.Atual.Should().NotBeNull(), Prazo);
        dialogos.Atual!.Texto = "Faltou uma conta";
        dialogos.Responder(dialogos.Atual!, confirmou: true);
        tela.WaitForAssertion(() => tela.Markup.Should().Contain("Reaberto").And.Contain("Faltou uma conta"), Prazo);
        tela.Find(".conferir-rodape .botao").TextContent.Should().Contain("Fechar");
    }

    [Fact]
    public void Quem_so_ve_nao_fecha_o_mes()
    {
        var usuario = Entrar(PerfilAcesso.Gerente);
        usuario.Id = 7; // sem Id a sessão não é autenticada, e sessão não autenticada libera tudo
        usuario.PermissoesNegadas = Permissao.EditarFinanceiro;
        new SessaoUsuario().Entrar(usuario);
        var tela = _ctx.RenderComponent<ContasConferir>();
        tela.WaitForAssertion(() => tela.Find(".conferir-rodape .botao").HasAttribute("disabled").Should().BeTrue(), Prazo);
    }

    private static UsuarioSistema Entrar(PerfilAcesso perfil)
    {
        var u = new UsuarioSistema { Nome = "Direção (teste)", Login = "direcao", Perfil = perfil, SenhaHash = "-", SenhaSalt = "-", Ativo = true };
        new SessaoUsuario().Entrar(u);
        return u;
    }

    private int Semear(LancamentoFinanceiro l)
    {
        using var db = Db();
        db.Add(l);
        db.SaveChanges();
        return l.Id;
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    private static IElement Botao<T>(IRenderedComponent<T> tela, string texto) where T : IComponent
        => tela.FindAll("button").First(b => b.TextContent.Trim() == texto);

    private sealed class HostQueAnota : IHostDaTela
    {
        public List<string> Chaves { get; } = [];
        public Task<bool> NavegarAsync(string chave) { Chaves.Add(chave); return Task.FromResult(true); }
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
