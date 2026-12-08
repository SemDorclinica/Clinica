using AngleSharp.Dom;
using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Bateria leiga na homologação (dez/2026): a paciente já tinha atendimento no dia, a recepcionista
/// deu DUPLO CLIQUE em "Marcar o casal" e respondeu "Sim, continuar" à pergunta "Atendimento
/// repetido?". O casal foi marcado, e logo em seguida abriu uma SEGUNDA pergunta igual: o "Sim"
/// marcou o casal outra vez, na mesma hora, com dois comprovantes. A trava só nascia DEPOIS da
/// pergunta, e o segundo clique já estava na fila. O teste dispara os dois cliques no mesmo
/// instante (antes de a tela se redesenhar, como no navegador), responde "Sim" a toda pergunta
/// de repetido e "não" a todo comprovante, e conta: uma pergunta, um comprovante, uma marcação.
/// Dados fictícios.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class DuploCliqueNoMarcarTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(30);
    private const string Repetido = "Atendimento repetido?";
    private const string Comprovante = "Comprovante de agendamento";
    private readonly BancoDasTelas _banco;

    public DuploCliqueNoMarcarTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void O_duplo_clique_em_Marcar_com_a_pergunta_de_repetido_marca_uma_vez_so()
    {
        var (prof, ana, _) = Semear("Ind");
        var quando = DateTime.Today.AddDays(270).AddHours(13);
        using var ctx = Contexto(new PedidoDoAtendimento(quando, prof.Id, null, ana.Id));
        AtendimentoAnteriorNoDia(ctx, ana, prof, quando);
        var tela = Abrir(ctx);

        var botao = BotaoProntoPara(tela, "Marcar ");
        var perguntas = DuploCliqueRespondendo(ctx, tela, botao);

        Assert.Equal([Repetido, Comprovante], perguntas);
        using var db = Db();
        Assert.Single(db.Agendamentos.Where(a => a.PacienteId == ana.Id && a.DataHora == quando));
    }

    [Fact]
    public void O_duplo_clique_em_Marcar_o_casal_com_a_pergunta_de_repetido_marca_o_casal_uma_vez_so()
    {
        var (prof, ana, beto) = Semear("Casal");
        var quando = DateTime.Today.AddDays(271).AddHours(13);
        using var ctx = Contexto(new PedidoDoAtendimento(quando, prof.Id, null, ana.Id,
            ModalidadeCodigo: nameof(ModalidadeAtendimento.Consulta)));
        AtendimentoAnteriorNoDia(ctx, ana, prof, quando);
        var tela = Abrir(ctx);

        // Consulta · Infertilidade → Casal com o Beto → a guia interna de cada um.
        _ultimaTela = tela;
        Esperar(() =>
        {
            if (tela.FindAll("#ra-alvo-Especialidade select").Count > 0) return true;
            var consulta = tela.FindAll("button.ra-modalidade").FirstOrDefault(b => b.TextContent.Contains("Consulta"));
            if (consulta is not null) tela.InvokeAsync(() => consulta.ClickAsync(new MouseEventArgs())).GetAwaiter().GetResult();
            return false;
        });
        var especialidade = tela.Find("#ra-alvo-Especialidade select");
        tela.InvokeAsync(() => especialidade.ChangeAsync(new ChangeEventArgs { Value = "Infertilidade" })).GetAwaiter().GetResult();
        Esperar(() => tela.FindAll("#ra-alvo-Casal button").Any(b => b.TextContent.Trim() == "Casal"));
        var casal = tela.FindAll("#ra-alvo-Casal button").First(b => b.TextContent.Trim() == "Casal");
        tela.InvokeAsync(() => casal.ClickAsync(new MouseEventArgs())).GetAwaiter().GetResult();
        IElement? linhaDoBeto = null;
        Esperar(() =>
        {
            linhaDoBeto = tela.FindAll("#ra-alvo-Casal li[role=option]").FirstOrDefault(l => l.TextContent.Contains(beto.Nome));
            if (linhaDoBeto is not null) return true;
            var campo = tela.Find("#ra-alvo-Casal .busca input");
            tela.InvokeAsync(() => campo.InputAsync(new ChangeEventArgs { Value = beto.Nome })).GetAwaiter().GetResult();
            Thread.Sleep(400);
            return false;
        });
        tela.InvokeAsync(() => linhaDoBeto!.ClickAsync(new MouseEventArgs())).GetAwaiter().GetResult();
        Esperar(() =>
        {
            var vazia = tela.FindAll("#ra-alvo-Casal select").FirstOrDefault(s => string.IsNullOrEmpty(s.GetAttribute("value")));
            if (vazia is null) return tela.FindAll("#ra-alvo-Casal select").Count > 0;
            var opcao = vazia.QuerySelectorAll("option").Select(o => o.GetAttribute("value")).First(v => !string.IsNullOrEmpty(v));
            tela.InvokeAsync(() => vazia.ChangeAsync(new ChangeEventArgs { Value = opcao })).GetAwaiter().GetResult();
            return false;
        });

        var botao = BotaoProntoPara(tela, "Marcar o casal");
        var perguntas = DuploCliqueRespondendo(ctx, tela, botao);

        Assert.Equal([Repetido, Comprovante], perguntas);
        using var db = Db();
        Assert.Single(db.Agendamentos.Where(a => a.PacienteId == ana.Id && a.DataHora == quando));
        Assert.Single(db.Agendamentos.Where(a => a.PacienteId == beto.Id && a.DataHora == quando));
    }

    // ==================== ajudantes ====================

    /// <summary>
    /// Os DOIS cliques no mesmo despacho, sobre o mesmo botão — o segundo chega antes de a tela se
    /// redesenhar, como no navegador. Responde até tudo assentar e devolve os títulos perguntados.
    /// </summary>
    private List<string> DuploCliqueRespondendo(TestContext ctx, IRenderedFragment tela, IElement botao)
    {
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();
        var perguntas = new List<string>();
        _ = tela.InvokeAsync(() =>
        {
            _ = botao.ClickAsync(new MouseEventArgs());
            _ = botao.ClickAsync(new MouseEventArgs());
        });
        void Responder()
        {
            if (dialogos.Atual is not { } d) return;
            perguntas.Add(d.Titulo);
            tela.InvokeAsync(() => dialogos.Responder(d, d.Titulo == Repetido)).GetAwaiter().GetResult();
        }
        Esperar(() =>
        {
            Responder();
            return tela.FindAll("button").Any(b => b.TextContent.Trim() == "Marcar outro");
        });
        // O clique que estava na fila teria a sua vez agora: um segundo inteiro para ele aparecer.
        var fim = DateTime.UtcNow.AddSeconds(1);
        while (DateTime.UtcNow < fim) { Responder(); Thread.Sleep(25); }
        return perguntas;
    }

    private static IElement BotaoProntoPara(IRenderedFragment tela, string rotulo)
    {
        IElement? botao = null;
        Esperar(() =>
        {
            botao = tela.FindAll("button.ra-acao").FirstOrDefault(b => !b.HasAttribute("disabled")
                && !b.ClassList.Contains("ra-acao-falta") && b.TextContent.Trim().StartsWith(rotulo, StringComparison.Ordinal));
            _ultimaTela = tela;
            return botao is not null;
        });
        return botao!;
    }

    /// <summary>O atendimento que a paciente já tem no dia: é ele que faz a tela perguntar "repetido?".</summary>
    private static void AtendimentoAnteriorNoDia(TestContext ctx, Paciente paciente, Profissional prof, DateTime quando)
    {
        using var escopo = ctx.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<AgendaService>()
            .LancarAvulsoAsync(paciente.Id, quando.Date.AddHours(8), ModalidadeAtendimento.AcupunturaSimples, null,
                profissionalId: prof.Id, operador: "recepcao", concluirSessao: false, particular: true)
            .GetAwaiter().GetResult();
    }

    private static IRenderedFragment Abrir(TestContext ctx)
        => ctx.Render(b =>
        {
            b.OpenComponent<CascadingValue<SinalDeVolta>>(0);
            b.AddAttribute(1, "Value", new SinalDeVolta());
            b.AddAttribute(2, "ChildContent", (RenderFragment)(c =>
            {
                c.OpenComponent<AtendimentoDoBalcao>(0);
                c.AddAttribute(1, nameof(AtendimentoDoBalcao.Marcar), true);
                c.CloseComponent();
            }));
            b.CloseComponent();
        });

    [ThreadStatic] private static IRenderedFragment? _ultimaTela;

    private (Profissional Prof, Paciente Ana, Paciente Beto) Semear(string sufixo)
    {
        var marca = $"{sufixo}{Guid.NewGuid():N}"[..14];
        using var db = Db();
        var prof = new Profissional { Nome = $"Dra. Ficticia {marca}", NomeCurto = $"Ficticia {marca}" };
        var ana = new Paciente { Nome = $"Ana Ficticia {marca}", ConvenioCodigo = "Particular", Sexo = Sexo.Feminino };
        var beto = new Paciente { Nome = $"Beto Ficticio {marca}", ConvenioCodigo = "Particular", Sexo = Sexo.Masculino };
        db.AddRange(prof, ana, beto);
        db.SaveChanges();
        return (prof, ana, beto);
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext Contexto(PedidoDoAtendimento pedido)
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
        ctx.Services.AddSingleton<IJanelasDoAtendimento>(new JanelasDeTeste { Pedido = pedido });
        return ctx;
    }

    private static void Esperar(Func<bool> condicao,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condicao))] string? qual = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int linha = 0)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            try { if (condicao()) return; }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
            catch (ElementNotFoundException) { }
            Thread.Sleep(25);
        }
        throw new TimeoutException($"A condição não aconteceu a tempo (linha {linha}): {qual}" + (_ultimaTela is { } t ? " — a tela: " + string.Concat(System.Text.RegularExpressions.Regex.Replace(string.Concat(t.Nodes.Select(n => n.TextContent)), @"\s+", " ").Take(900)) : ""));
    }

    private sealed class JanelasDeTeste : IJanelasDoAtendimento
    {
        public PedidoDoAtendimento? Pedido { get; set; }
        public bool Disponivel => false;
        public bool HaPedido(bool marcar) => marcar && Pedido is not null;
        public PedidoDoAtendimento? ConsumirPedido(bool marcar)
        {
            if (!marcar) return null;
            var p = Pedido;
            Pedido = null;
            return p;
        }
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
