using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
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
/// Homologação do PR 108, Gestão › Convênios clicada de verdade (bUnit, sobre os serviços do app e as
/// sementes da prévia), afirmando o BANCO. D67: o Registrar pagamento abria com a caixa Convênio em branco
/// e gravava o pagamento no texto "_convenioDoPagamento", que não é convênio nenhum.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ConveniosDaGestaoBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public ConveniosDaGestaoBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public async Task D67_pela_linha_a_caixa_vem_com_o_convenio_da_linha_e_o_pagamento_entra_nele()
    {
        await AtendimentoDeHojeAsync("Petrobras", Convenio.Petrobras);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.Demonstrativos)));
        Assentar(tela);

        var linhas = LinhasDosConvenios(tela).Count;
        Assert.True(linhas > 0, "o mês tem atendimento de convênio");
        var gravou = false;
        for (var i = 0; i < linhas; i++)
        {
            var linha = LinhasDosConvenios(tela)[i];
            var nome = linha.QuerySelector("span.principal")!.TextContent.Trim();
            linha.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Registrar").Click();
            Assentar(tela);
            var escolhida = Assert.Single(tela.FindAll("select[aria-label='Convênio'] option[selected]"));
            Assert.Equal(nome, escolhida.TextContent.Trim());
            if (escolhida.GetAttribute("value") != "Petrobras")
            {
                tela.FindAll(".modal-rodape button").Single(b => b.TextContent.Trim() == "Cancelar").Click();
                Assentar(tela);
                continue;
            }

            // Salvar sem mexer na caixa grava o convênio da linha.
            tela.Find("input[aria-label='Valor que entrou']").Input("321,09");
            tela.Find("input[aria-label='Referência']").Change("D67-linha");
            tela.Find(".modal-rodape button.botao.primario").Click();
            Esperar(() => tela.FindAll(".modal").Count == 0);
            Assentar(tela);
            gravou = true;
        }
        Assert.True(gravou, "a linha da Petrobras está no mês");

        Esperar(() => { using var leitura = Db(); return leitura.Lancamentos.Any(l => l.DocumentoReferencia == "D67-linha"); });
        using var db = Db();
        var lancado = db.Lancamentos.Single(l => l.DocumentoReferencia == "D67-linha");
        Assert.Equal("Petrobras", lancado.ConvenioCodigo);
        Assert.Equal(FormaPagamento.Convenio, lancado.FormaPagamento);
        Assert.Equal(321.09m, lancado.Valor);
        Assert.False(db.Lancamentos.Any(l => l.ConvenioCodigo == "_convenioDoPagamento"));
    }

    [Fact]
    public async Task D67_pelo_topo_sem_escolher_o_convenio_a_gravacao_e_recusada()
    {
        await AtendimentoDeHojeAsync("Petrobras", Convenio.Petrobras);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.Demonstrativos)));
        Assentar(tela);

        tela.FindAll("button").Single(b => b.TextContent.Trim() == "Registrar pagamento").Click();
        Assentar(tela);
        var escolhida = Assert.Single(tela.FindAll("select[aria-label='Convênio'] option[selected]"));
        Assert.Equal("", escolhida.GetAttribute("value"));
        tela.Find("input[aria-label='Valor que entrou']").Input("55,55");
        tela.Find("input[aria-label='Referência']").Change("D67-topo");
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.Markup.Contains("Escolha o convênio que pagou."));

        using var db = Db();
        Assert.False(db.Lancamentos.Any(l => l.DocumentoReferencia == "D67-topo"));
        Assert.False(db.Lancamentos.Any(l => l.ConvenioCodigo == "_convenioDoPagamento"));
    }

    /// <summary>Um atendimento de convênio HOJE, para o mês corrente ter a linha que o teste clica.</summary>
    private async Task AtendimentoDeHojeAsync(string codigo, Convenio familia)
    {
        using var db = Db();
        var repo = new ClinicaRepositorio(db);
        var paciente = new Paciente { Nome = $"Paciente {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
        await repo.AdicionarPacienteAsync(paciente);
        await repo.SalvarAsync();
        await new AtendimentoService(repo).LancarAsync(paciente.Id, DateOnly.FromDateTime(DateTime.Today), ModalidadeAtendimento.AcupunturaSimples);
    }

    private static List<AngleSharp.Dom.IElement> LinhasDosConvenios(IRenderedComponent<Raiz> tela)
        => tela.FindAll("section[aria-label='Convênios do mês'] tbody tr").Where(l => l.QuerySelector("span.principal") is not null).ToList();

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
            // A tela e o teste dividem a MESMA conexão em memória: ler no meio da gravação da tela
            // devolve "database is locked" (5/6). Isso é "ainda não", não falha.
            try { if (condicao()) return; }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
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
