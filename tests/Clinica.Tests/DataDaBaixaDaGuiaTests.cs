using AngleSharp.Dom;
using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108 (D28): a baixa do 2º código da eletro com data antes da liberação
/// (atendimento + 24 h) era aceita pela linha "A faturar em &lt;amanhã&gt;" de Consultar guias.
/// O caminho único recusa, com a data em que o código é liberado.
/// </summary>
public sealed class SegundoCodigoAntesDaLiberacaoTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public SegundoCodigoAntesDaLiberacaoTests()
    {
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task D28_baixa_do_2o_codigo_antes_da_data_prevista_e_recusada_com_a_data()
    {
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var p = new Paciente
        {
            Nome = "Paciente fictício D28", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Masculino,
            Carteirinha = "010203040509", ValidadeCarteirinha = hoje.AddDays(90)
        };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, hoje, ModalidadeAtendimento.AcupunturaComEletro);
        var segundo = r.Atendimento.Codigos.Single(c => c.Ordem == OrdemCodigo.Segundo);
        segundo.DataPrevistaFaturamento.Should().Be(hoje.AddDays(1));
        _db.ChangeTracker.Clear();

        var baixar = () => new FaturamentoService(_repo).DarBaixaAsync(segundo.Id, hoje, "90124", "secretaria", null);

        await baixar.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"O 2º código só é liberado a partir de {hoje.AddDays(1):dd/MM/yyyy}.");
        _db.ChangeTracker.Clear();
        (await _repo.ObterCodigoAsync(segundo.Id))!.Baixado.Should().BeFalse();
    }

    [Fact]
    public void D28_D29_a_data_da_baixa_e_conferida_igual_no_formulario_e_no_servico()
    {
        var hoje = new DateOnly(2026, 12, 19);
        var segundo = new CodigoFaturamento
        {
            Ordem = OrdemCodigo.Segundo, DataPrevistaFaturamento = hoje.AddDays(1),
            Atendimento = new Atendimento { Data = hoje }
        };
        FaturamentoService.ConferirDataDaBaixa(segundo, hoje, hoje).Should().Be("O 2º código só é liberado a partir de 20/12/2026.");
        FaturamentoService.ConferirDataDaBaixa(segundo, hoje.AddDays(-3), hoje)
            .Should().Be("A data da baixa (16/12/2026) é antes do atendimento (19/12/2026).");
        FaturamentoService.ConferirDataDaBaixa(segundo, hoje.AddDays(1), hoje).Should().Be(FaturamentoService.RecusaBaixaFutura);
        FaturamentoService.ConferirDataDaBaixa(segundo, hoje.AddDays(1), hoje.AddDays(1)).Should().BeNull();

        var primeiro = new CodigoFaturamento { Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = hoje, Atendimento = new Atendimento { Data = hoje } };
        FaturamentoService.ConferirDataDaBaixa(primeiro, hoje, hoje).Should().BeNull();
    }
}

/// <summary>
/// Homologação do PR 108 (D29), clicando de verdade: a data da baixa antes do atendimento é avisada
/// no formulário, antes da pergunta de confirmação, e o aviso some quando a data é corrigida.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class DataDaBaixaNoFormularioBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(30);
    private readonly BancoDasTelas _banco;

    public DataDaBaixaNoFormularioBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void D29_data_antes_do_atendimento_e_avisada_antes_da_pergunta_e_some_ao_corrigir()
    {
        var marca = $"D{Guid.NewGuid():N}"[..10];
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var codigoId = Lancar(marca, hoje);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.PendenciasFaturamento)));
        Assentar(tela);

        Esperar(() => tela.FindAll("tr").Any(tr => tr.TextContent.Contains(marca)));
        var linha = tela.FindAll("tr").First(tr => tr.TextContent.Contains(marca));
        Clicar(tela, linha.QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Dar baixa"));
        Esperar(() => tela.FindAll("input[data-data-da-baixa]").Count == 1);

        tela.Find("input.numero-guia").Input("90126");
        tela.Find("input[data-data-da-baixa]").Change(hoje.AddDays(-1).ToString("yyyy-MM-dd"));
        Assentar(tela);
        Clicar(tela, ConfirmarBaixa(tela));

        var recusa = $"A data da baixa ({hoje.AddDays(-1):dd/MM/yyyy}) é antes do atendimento ({hoje:dd/MM/yyyy}).";
        Esperar(() => tela.Markup.Contains(recusa));
        Assert.DoesNotContain("Confirmar a baixa da guia", tela.Markup);

        tela.Find("input[data-data-da-baixa]").Change(hoje.ToString("yyyy-MM-dd"));
        Assentar(tela);
        Assert.DoesNotContain(recusa, tela.Markup);

        using var db = Db();
        Assert.False(db.Codigos.AsNoTracking().Single(c => c.Id == codigoId).Baixado);
    }

    private static IElement ConfirmarBaixa(IRenderedComponent<Raiz> tela)
        => tela.FindAll(".modal-rodape button").Last(b => b.TextContent.Contains("Confirmar baixa"));

    private int Lancar(string marca, DateOnly hoje)
    {
        using var db = Db();
        var repo = new ClinicaRepositorio(db);
        var paciente = new Paciente
        {
            Nome = $"Fictícia {marca}", Convenio = Convenio.UnimedIntercambio,
            Carteirinha = "010203040511", ValidadeCarteirinha = hoje.AddDays(90), Sexo = Sexo.Feminino
        };
        db.Add(paciente);
        db.SaveChanges();
        return new AtendimentoService(repo).LancarAsync(paciente.Id, hoje, ModalidadeAtendimento.AcupunturaComEletro)
            .GetAwaiter().GetResult().Atendimento.Codigos.OrderBy(c => c.Ordem).First().Id;
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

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
        using var escopo = ctx.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        escopo.ServiceProvider.GetRequiredService<ConvenioCatalogoService>().RecarregarCacheAsync().GetAwaiter().GetResult();
        escopo.ServiceProvider.GetRequiredService<ModalidadeCatalogoService>().RecarregarCacheAsync().GetAwaiter().GetResult();
        escopo.ServiceProvider.GetRequiredService<EspecialidadeCatalogoService>().RecarregarCacheAsync().GetAwaiter().GetResult();
        return ctx;
    }

    private static void Clicar(IRenderedComponent<Raiz> tela, IElement botao) { botao.Click(); Assentar(tela); }

    private static void Assentar(IRenderedComponent<Raiz> tela)
    {
        var prazo = DateTime.UtcNow + Prazo;
        var anterior = string.Empty;
        var estavel = 0;
        while (DateTime.UtcNow < prazo)
        {
            Thread.Sleep(50);
            var agora = tela.Markup;
            estavel = agora == anterior ? estavel + 1 : 0;
            anterior = agora;
            if (estavel >= 3 && !agora.Contains("class=\"esqueleto\"")) return;
        }
        throw new TimeoutException("A tela não terminou de carregar.");
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo) { if (condicao()) return; Thread.Sleep(50); }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho, IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
