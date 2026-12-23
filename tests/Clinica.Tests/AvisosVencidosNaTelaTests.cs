using AngleSharp.Dom;
using Bunit;
using Bunit.Rendering;
using Clinica.Application;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Os avisos de VENCIDO (dez/2026) nas telas RENDERIZADAS (bUnit), sobre os serviços do app e o banco semeado das
/// telas (as mesmas Sementes/ da prévia, inclusive a AvisosVencidos). Nasceram da bateria de uso: com "Mostrar só
/// eles" ligado, as reservas do WhatsApp sem ficha continuavam na lista — 19 linhas para um resumo de 17. E o atalho
/// da Visão geral só se provava no app: aqui uma ponte que faz o mesmo que a da Recepção leva à Agenda do dia.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class AvisosVencidosNaTelaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public AvisosVencidosNaTelaTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void So_vencidos_mostra_so_quem_tem_aviso_sem_reserva_e_o_numero_bate_com_as_linhas()
    {
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.AgendaDoDia>();
        Esperar(() => tela.FindAll("[data-faixa-vencidos] .faixa-vencidos-acao").Count == 1);
        // Sem o filtro, as reservas da semente estão lá — é o que torna o caso de verdade.
        Assert.NotEmpty(tela.FindAll("tbody tr.rd-reserva"));
        var esperado = Numero(tela, ".selo.tom-vencido b") + Numero(tela, ".selo.tom-breve b");

        Agir(tela, t => t.Find("[data-faixa-vencidos] .faixa-vencidos-acao"), e => e.ClickAsync(new MouseEventArgs()));
        Esperar(() => tela.Find("[data-faixa-vencidos] .faixa-vencidos-acao").GetAttribute("aria-pressed") == "true");

        var linhas = tela.FindAll("tbody tr");
        Assert.Empty(tela.FindAll("tbody tr.rd-reserva"));
        Assert.All(linhas, l => Assert.NotNull(l.QuerySelector(".rd-vencidos")));
        Assert.Equal(esperado, linhas.Count);
        Assert.StartsWith($"{linhas.Count} de ", tela.Find(".resumo-filtro").TextContent.Trim());
        // Os casos da semente: a consulta da Laura venceu há 12 dias, a do Wagner vence em 3. Guia não acende nada.
        Assert.Contains(linhas, l => l.TextContent.Contains("Laura Bittencourt Reis") && l.TextContent.Contains(ConsultaDaLaura));
        Assert.Contains(linhas, l => l.TextContent.Contains("Wagner Nogueira Lopes") && l.TextContent.Contains("Consulta vence em 3 dias"));
        Assert.DoesNotContain(linhas, l => l.QuerySelector(".rd-vencidos")!.TextContent.Contains("Guia", StringComparison.OrdinalIgnoreCase));

        // O mesmo com o filtro de profissional (a bateria achou "5 de 15" e 6 linhas no Dr. Marcos, que tem uma reserva).
        var marcos = tela.FindAll("select[aria-label='Profissional'] option").First(o => o.TextContent.Contains("Marcos")).GetAttribute("value")!;
        Agir(tela, t => t.Find("select[aria-label='Profissional']"), e => e.ChangeAsync(new ChangeEventArgs { Value = marcos }));
        Esperar(() => tela.Find(".resumo-filtro").TextContent.Trim() is var r && r.StartsWith($"{tela.FindAll("tbody tr").Count} de ")
                      && tela.FindAll("tbody tr").All(l => l.QuerySelector(".rd-vencidos") is not null));
        Assert.Empty(tela.FindAll("tbody tr.rd-reserva"));
        Assert.All(tela.FindAll("tbody tr"), l => Assert.Contains("Marcos", l.TextContent));

        Agir(tela, t => t.Find("[data-faixa-vencidos] .faixa-vencidos-acao"), e => e.ClickAsync(new MouseEventArgs()));
        Esperar(() => tela.FindAll("tbody tr.rd-reserva").Count > 0);   // sem o filtro, a reserva do Dr. Marcos volta
    }

    [Fact]
    public void O_atalho_da_Visao_geral_abre_a_Agenda_do_dia_ja_em_so_vencidos()
    {
        var ponte = new AgendaQueNavega();
        using var ctx = Contexto(ponte);
        var visao = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.VisaoGeralDaAgenda>();
        Esperar(() => visao.FindAll(".faixa-vencidos-acao").Count == 1 && !visao.Find(".faixa-vencidos-acao").HasAttribute("disabled"));

        Agir(visao, t => t.Find(".faixa-vencidos-acao"), e => e.ClickAsync(new MouseEventArgs()));
        Esperar(() => ponte.Abriu is not null);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), ponte.Abriu);

        // O hospedeiro abriu a aba: a Agenda do dia nasce consumindo o pedido, já filtrada.
        var agenda = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.AgendaDoDia>();
        Esperar(() => agenda.FindAll("[data-faixa-vencidos] .faixa-vencidos-acao").Count == 1
                      && agenda.Find("[data-faixa-vencidos] .faixa-vencidos-acao").GetAttribute("aria-pressed") == "true");
        Assert.All(agenda.FindAll("tbody tr"), l => Assert.NotNull(l.QuerySelector(".rd-vencidos")));
        // E o pedido foi CONSUMIDO: a próxima abertura não herda o filtro.
        Assert.False(ctx.Services.GetRequiredService<PedidoDaAgendaDoDia>().ConsumirSoVencidos());
    }

    [Fact]
    public void A_lista_da_Visao_geral_mostra_o_vencido_e_o_casal_em_cada_linha_no_Dia_e_no_Periodo()
    {
        using var ctx = Contexto();
        var visao = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.VisaoGeralDaAgenda>();
        Esperar(() => visao.FindAll(".faixa-vencidos-acao").Count == 1 && !visao.Find(".faixa-vencidos-acao").HasAttribute("disabled"));

        foreach (var modo in new[] { "Dia", "Período" })
        {
            Agir(visao, t => t.FindAll(".segmentado[aria-label='Período'] button").First(b => b.TextContent.Trim() == modo),
                e => e.ClickAsync(new MouseEventArgs()));
            Esperar(() => visao.FindAll("tr.rec-oc-linha").Any(l => l.TextContent.Contains("Laura Bittencourt Reis"))
                          && visao.FindAll("tr.rec-oc-linha.vencida").Count > 0);

            var linhas = visao.FindAll("tr.rec-oc-linha");
            // A consulta vencida da semente: a linha em neon, com o selo "!" — a mesma marca da Agenda do dia.
            var laura = linhas.First(l => l.TextContent.Contains("Laura Bittencourt Reis") && l.ClassList.Contains("vencida"));
            Assert.Contains(ConsultaDaLaura, laura.QuerySelector(".rec-oc-linha-vencidos")!.TextContent);
            Assert.NotNull(laura.QuerySelector(".selo.tom-vencido .vencido-marca"));
            // A guia não acende marca nenhuma (21/12/2026).
            Assert.All(linhas, l => Assert.DoesNotContain("Guia", l.QuerySelector(".rec-oc-linha-vencidos")?.TextContent ?? "", StringComparison.OrdinalIgnoreCase));
            // O casal: as DUAS linhas dizem com quem.
            Assert.Contains(linhas, l => l.TextContent.Contains("Talita dos Santos Prado") && l.QuerySelector(".rec-oc-selos")?.TextContent.Contains("Casal com Marcos") == true);
            Assert.Contains(linhas, l => l.TextContent.Contains("Marcos Prado Lima") && l.QuerySelector(".rec-oc-selos")?.TextContent.Contains("Casal com Talita") == true);
            // Cancelado ou falta (apagada) nunca é vencido — a regra da Agenda do dia.
            Assert.All(linhas.Where(l => l.ClassList.Contains("apagada")), l => Assert.False(l.ClassList.Contains("vencida")));
            // A faixa do topo continua contando o DIA, também no período.
            Assert.Contains("hoje", visao.Find("[data-faixa-vencidos]").TextContent);
        }
    }

    [Fact]
    public void O_painel_do_horario_da_Grade_diz_por_que_o_cartao_esta_em_neon()
    {
        using var ctx = Contexto();
        var grade = ctx.RenderComponent<Clinica.Ui.Blazor.Telas.GradeDaAgenda>();
        const string cartao = ".rg-cartao.tom-vencido[aria-label*='Laura Bittencourt Reis']";
        Esperar(() => grade.FindAll(cartao).Count == 1);

        Agir(grade, t => t.Find(cartao), e => e.ClickAsync(new MouseEventArgs()));
        Esperar(() => grade.FindAll("[data-vencidos-do-horario]").Count == 1);
        Assert.Contains(ConsultaDaLaura, grade.Find("[data-vencidos-do-horario]").TextContent);
        Assert.Contains("renove antes de faturar", grade.Markup);
    }

    // ==================== peças ====================

    /// <summary>O selo da consulta da Laura na semente (AvisosVencidos): venceu há 12 dias.</summary>
    private static string ConsultaDaLaura => $"Consulta vencida · venceu {DateTime.Today.AddDays(-12):dd'/'MM}";

    /// <summary>A ponte do app (AgendaDaVisaoGeral da Recepção), sem o WPF: deixa o dia no pedido e "navega".</summary>
    private sealed class AgendaQueNavega : IAgendaDaVisaoGeral
    {
        public PedidoDaAgendaDoDia? Pedido { get; set; }
        public DateOnly? Abriu { get; private set; }
        public bool MarcacaoDisponivel => false;
        public Task<bool> MarcarAsync(DateTime dataHora, int? profissionalId) => Task.FromResult(false);
        public PedidoDeDiaDaAgenda? ConsumirPedidoDeDia() => null;

        public Task<bool> AbrirDiaAsync(DateOnly dia, int? profissionalId)
        {
            Pedido!.Definir(dia, profissionalId);
            Abriu = dia;
            return Task.FromResult(true);
        }
    }

    private static int Numero(IRenderedFragment tela, string seletor)
        => tela.FindAll("[data-faixa-vencidos] " + seletor) is { Count: > 0 } e ? int.Parse(e[0].TextContent.Trim()) : 0;

    private TestContext Contexto(AgendaQueNavega? ponte = null)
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
        if (ponte is not null)
        {
            ctx.Services.AddSingleton<IAgendaDaVisaoGeral>(sp =>
            {
                ponte.Pedido = sp.GetRequiredService<PedidoDaAgendaDoDia>();
                return ponte;
            });
        }
        return ctx;
    }

    private static void Agir(IRenderedFragment tela, Func<IRenderedFragment, IElement> achar, Func<IElement, Task> gesto)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (true)
        {
            try { gesto(achar(tela)).GetAwaiter().GetResult(); return; }
            catch (UnknownEventHandlerIdException) when (DateTime.UtcNow < prazo) { Thread.Sleep(25); }
            catch (ElementNotFoundException) when (DateTime.UtcNow < prazo) { Thread.Sleep(25); }
        }
    }

    private static void Esperar(Func<bool> condicao,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condicao))] string? qual = null)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            try { if (condicao()) return; }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
            catch (ElementNotFoundException) { }
            Thread.Sleep(25);
        }
        throw new TimeoutException($"A condição não aconteceu a tempo: {qual}");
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
