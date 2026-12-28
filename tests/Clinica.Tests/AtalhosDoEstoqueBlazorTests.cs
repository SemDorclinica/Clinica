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
/// Homologação do PR 108 (D23): na v2, "Materiais dos atendimentos" e "Custo por sessão" não são abas de Estoque
/// e compras e só abriam pelo endereço. A aba Movimentos leva às duas — só onde a tela existe e a pessoa a alcança
/// (<see cref="IHostDaTela.TemTela"/>) —, e o destino que o app recusa diz por quê. Desde 21/12/2026 o setor tem três
/// abas (Estoque, Movimentos, Compras): a chave antiga do Inventário abre a aba Movimentos no chip Inventário, com os
/// mesmos atalhos, e as de Abaixo do mínimo e Validades abrem a aba Estoque no chip certo.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class AtalhosDoEstoqueBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public AtalhosDoEstoqueBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Movimentos_leva_aos_materiais_e_ao_custo_por_sessao()
    {
        var host = new HostQueNavega(["estoque-materiais", "estoque-custo"]);
        using var ctx = Contexto(host);
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.EstoqueMovimentos)));
        Assentar(tela);
        Botao(tela, "Materiais dos atendimentos").Click();
        Botao(tela, "Custo por sessão").Click();
        Assert.Equal(["estoque-materiais", "estoque-custo"], host.Pedidas);
    }

    [Fact]
    public void Sem_a_tela_neste_app_o_atalho_nao_aparece()
    {
        using var ctx = Contexto(new HostQueNavega(["estoque-custo"]));
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.EstoqueMovimentos)));
        Assentar(tela);
        Assert.Empty(Botoes(tela, "Materiais dos atendimentos"));
        Assert.Single(Botoes(tela, "Custo por sessão"));
    }

    [Fact]
    public void So_a_aba_movimentos_tem_o_atalho()
    {
        foreach (var recorte in new[] { typeof(Clinica.Ui.Blazor.Telas.EstoqueSaldos), typeof(Clinica.Ui.Blazor.Telas.EstoqueAbaixoDoMinimo),
                     typeof(Clinica.Ui.Blazor.Telas.EstoqueValidades), typeof(Clinica.Ui.Blazor.Telas.EstoqueCompras) })
        {
            using var ctx = Contexto(new HostQueNavega(["estoque-materiais", "estoque-custo"]));
            var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, recorte));
            Assentar(tela);
            Assert.Empty(Botoes(tela, "Materiais dos atendimentos"));
            Assert.Empty(Botoes(tela, "Custo por sessão"));
        }
    }

    [Fact]
    public void O_inventario_abre_a_aba_movimentos_no_chip_inventario()
    {
        using var ctx = Contexto(new HostQueNavega(["estoque-materiais", "estoque-custo"]));
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.EstoqueInventario)));
        Assentar(tela);
        Assert.Single(Botoes(tela, "Materiais dos atendimentos"));
        var chip = Assert.Single(tela.FindAll("button.chip"), b => b.GetAttribute("aria-pressed") == "true");
        Assert.StartsWith("Inventário", chip.TextContent.Trim());
        Assert.Single(Botoes(tela, "Contar estoque"));
    }

    [Theory]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.EstoqueSaldos), "Todos")]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.EstoqueAbaixoDoMinimo), "Abaixo do mínimo")]
    [InlineData(typeof(Clinica.Ui.Blazor.Telas.EstoqueValidades), "Vence logo")]
    public void A_chave_antiga_abre_a_aba_estoque_no_chip_certo(Type recorte, string chipAceso)
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, recorte));
        Assentar(tela);
        var chip = Assert.Single(tela.FindAll("button.chip"), b => b.GetAttribute("aria-pressed") == "true");
        Assert.StartsWith(chipAceso + " ·", chip.TextContent.Trim());
        Assert.Empty(tela.FindAll(".abas-estoque")); // nada de abas dentro de abas
    }

    [Fact]
    public void Destino_que_o_app_recusa_diz_por_que()
    {
        var host = new HostQueNavega(["estoque-materiais", "estoque-custo"]) { Recusa = true };
        using var ctx = Contexto(host);
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.EstoqueMovimentos)));
        Assentar(tela);
        Botao(tela, "Custo por sessão").Click();
        Esperar(() => tela.Markup.Contains("Essa tela não está disponível para o seu acesso."));
        Assert.Equal(["estoque-custo"], host.Pedidas);
    }

    private static AngleSharp.Dom.IElement Botao(IRenderedComponent<Raiz> tela, string rotulo)
        => Assert.Single(Botoes(tela, rotulo));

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
