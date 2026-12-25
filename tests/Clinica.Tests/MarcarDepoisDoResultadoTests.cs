using AngleSharp.Dom;
using Bunit;
using Clinica.Application;
using Clinica.Application.Modelos;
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
/// Bateria leiga na homologação (08/12/2026, defeito 1): depois de marcar, a recepcionista voltou
/// por "Marcar atendimento" e escolheu outro paciente — e a tela continuava com o desfecho do
/// anterior ("Casal marcado · O QUE FOI MARCADO", formulário travado). Ela achou que já tinha
/// marcado. Só o "Marcar outro" limpava. O estado preso é o do RESULTADO (o mesmo no casal e no
/// horário de uma pessoa), então o teste marca um horário de verdade pela tela e volta pelos
/// dois caminhos: o pedido de outra tela (o vão da grade, com ou sem paciente) e a volta à aba.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class MarcarDepoisDoResultadoTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(30);
    private readonly BancoDasTelas _banco;

    public MarcarDepoisDoResultadoTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Um_pedido_novo_tira_o_resultado_do_horario_anterior_da_tela()
    {
        var (prof, ana, bia) = Semear("Pedido");
        var quando = DiaDeAtendimento(260).AddHours(10);
        var janelas = new JanelasDeTeste { Pedido = new PedidoDoAtendimento(quando, prof.Id, null, ana.Id) };
        var sinal = new SinalDeVolta();
        using var ctx = Contexto(janelas);
        var tela = Abrir(ctx, sinal);

        MarcarOQueEstaNaTela(tela, ana);

        // O vão da grade de outro dia, já com a próxima paciente: a tela é dela, sem o desfecho da Ana.
        janelas.Pedido = new PedidoDoAtendimento(quando.AddHours(1), prof.Id, null, bia.Id);
        tela.InvokeAsync(sinal.Avisar);
        Esperar(() => Texto(tela).Contains(bia.Nome) && !Texto(tela).Contains(ana.Nome));
        Assert.Empty(tela.FindAll(".ra-resultado"));
        Assert.DoesNotContain(tela.FindAll("button"), b => b.TextContent.Trim() == "Marcar outro");
        Assert.Contains("O que vai ser marcado", Texto(tela));
        Assert.False(tela.Find("fieldset.ra-travado").HasAttribute("disabled"));
    }

    /// <summary>
    /// Um dia daqui a N dias que caia em dia de semana: a semente da agenda não atende no fim de
    /// semana, e com o dia fixo o teste reprovava nos dias em que Today+N caía num domingo
    /// ("Nenhuma hora a oferecer neste dia", CI de 11/12/2026). O desvio de +3 sai da faixa
    /// 260–262 usada aqui, então dois testes nunca caem no mesmo dia.
    /// </summary>
    private static DateTime DiaDeAtendimento(int dias)
    {
        var dia = DateTime.Today.AddDays(dias);
        return dia.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? dia.AddDays(3) : dia;
    }

    [Fact]
    public void Voltar_a_aba_depois_de_marcar_comeca_outro_horario()
    {
        var (prof, ana, _) = Semear("Volta");
        var quando = DiaDeAtendimento(261).AddHours(10);
        var janelas = new JanelasDeTeste { Pedido = new PedidoDoAtendimento(quando, prof.Id, null, ana.Id) };
        var sinal = new SinalDeVolta();
        using var ctx = Contexto(janelas);
        var tela = Abrir(ctx, sinal);

        MarcarOQueEstaNaTela(tela, ana);

        // Volta pelo menu, sem pedido: a busca de paciente, não o desfecho da Ana.
        tela.InvokeAsync(sinal.Avisar);
        Esperar(() => !Texto(tela).Contains(ana.Nome));
        Assert.Empty(tela.FindAll(".ra-resultado"));
        Assert.NotEmpty(tela.FindAll("input[placeholder='Nome, CPF ou telefone']"));
    }

    [Fact]
    public void O_vao_da_grade_sem_paciente_depois_de_marcar_volta_a_busca_destravada()
    {
        var (prof, ana, bia) = Semear("Vao");
        var quando = DiaDeAtendimento(262).AddHours(10);
        var janelas = new JanelasDeTeste { Pedido = new PedidoDoAtendimento(quando, prof.Id, null, ana.Id) };
        var sinal = new SinalDeVolta();
        using var ctx = Contexto(janelas);
        var tela = Abrir(ctx, sinal);

        MarcarOQueEstaNaTela(tela, ana);

        janelas.Pedido = new PedidoDoAtendimento(quando.AddHours(2), prof.Id, null);
        tela.InvokeAsync(sinal.Avisar);
        Esperar(() => !Texto(tela).Contains(ana.Nome));

        // Escolhe a próxima pela busca, como a recepção faz: a tela é dela, destravada e sem o desfecho da Ana.
        var linhaDaBia = (IElement?)null;
        Esperar(() =>
        {
            linhaDaBia = tela.FindAll(".quem-linha").FirstOrDefault(l => l.TextContent.Contains(bia.Nome));
            if (linhaDaBia is not null) return true;
            // Acha o campo e digita no mesmo passo: com @bind a tela re-renderiza e o campo antigo perde o evento.
            tela.InvokeAsync(() => tela.Find("input[placeholder='Nome, CPF ou telefone']")
                .InputAsync(new ChangeEventArgs { Value = bia.Nome })).GetAwaiter().GetResult();
            Thread.Sleep(400);
            return false;
        });
        tela.InvokeAsync(() => linhaDaBia!.ClickAsync(new MouseEventArgs())).GetAwaiter().GetResult();
        Esperar(() => tela.FindAll("fieldset.ra-travado").Count > 0 && Texto(tela).Contains(bia.Nome));
        Assert.Empty(tela.FindAll(".ra-resultado"));
        Assert.DoesNotContain("marcado para", Texto(tela));
        Assert.False(tela.Find("fieldset.ra-travado").HasAttribute("disabled"));
    }

    /// <summary>
    /// D60 e D61 (homologação 19/12/2026, F10.3): com o Marcar já aberto, o horário de hoje foi cancelado noutra
    /// aba e a pessoa clicou numa vaga da Grade. A lista "Com horário hoje" seguia com o cancelado (a leitura da
    /// abertura), e a linha "Para … com …" da vaga não aparecia.
    /// </summary>
    [Fact]
    public void A_vaga_da_grade_com_o_Marcar_aberto_rele_a_lista_de_hoje_e_diz_de_que_vaga_se_trata()
    {
        var (prof, ana, _) = Semear("Hoje");
        int horarioDeHoje;
        using (var db = Db())
        {
            var a = new Agendamento { PacienteId = ana.Id, ProfissionalId = prof.Id, DataHora = DateTime.Today.AddHours(23).AddMinutes(30),
                ModalidadePrevista = ModalidadeAtendimento.BsvApenas };
            db.Add(a);
            db.SaveChanges();
            horarioDeHoje = a.Id;
        }
        var janelas = new JanelasDeTeste();
        var sinal = new SinalDeVolta();
        using var ctx = Contexto(janelas);
        var tela = Abrir(ctx, sinal);
        Esperar(() => tela.FindAll(".quem-linha").Any(l => l.TextContent.Contains(ana.Nome)));

        using (var db = Db())
        {
            db.Agendamentos.Single(x => x.Id == horarioDeHoje).Status = StatusAgendamento.Cancelado;
            db.SaveChanges();
        }
        var vaga = DiaDeAtendimento(263).AddHours(11);
        janelas.Pedido = new PedidoDoAtendimento(vaga, prof.Id, null);
        tela.InvokeAsync(sinal.Avisar);

        Esperar(() => !tela.FindAll(".quem-linha").Any(l => l.TextContent.Contains(ana.Nome)));
        Esperar(() => Texto(tela).Contains($"com {prof.NomeCurto}.") || Texto(tela).Contains($"com {prof.Nome}."));
        Assert.Contains($"às {vaga:HH:mm}", Texto(tela));
    }

    /// <summary>
    /// D252 (homologação 23/12/2026): com o Marcar já aberto e rolado, a vaga tocada na Grade abria no meio da busca,
    /// sem o título nem a frase "Para … com …" à vista. O pedido novo rola até o topo desta aba; voltar sem pedido, não.
    /// </summary>
    [Fact]
    public void A_vaga_da_grade_com_a_tela_ja_aberta_comeca_do_topo()
    {
        var (prof, _, _) = Semear("Topo");
        var janelas = new JanelasDeTeste();
        var sinal = new SinalDeVolta();
        using var ctx = Contexto(janelas);
        var tela = Abrir(ctx, sinal);
        Esperar(() => tela.FindAll("input[placeholder='Nome, CPF ou telefone']").Count > 0);
        tela.InvokeAsync(sinal.Avisar);
        Thread.Sleep(300);
        Assert.Empty(ctx.JSInterop.Invocations["clinicaChat.rolarAte"]);

        var vaga = DiaDeAtendimento(264).AddHours(9);
        janelas.Pedido = new PedidoDoAtendimento(vaga, prof.Id, null);
        tela.InvokeAsync(sinal.Avisar);

        Esperar(() => Texto(tela).Contains($"às {vaga:HH:mm}"));
        Esperar(() => ctx.JSInterop.Invocations["clinicaChat.rolarAte"].Count == 1);
        var alvo = (string)ctx.JSInterop.Invocations["clinicaChat.rolarAte"].Single().Arguments[0]!;
        Assert.Contains(AtendimentoDoBalcaoNaTela.Titulo(true), tela.Find($"#{alvo} h1").TextContent);
    }

    // ==================== ajudantes ====================

    private static IRenderedFragment Abrir(TestContext ctx, SinalDeVolta sinal)
        => ctx.Render(b =>
        {
            b.OpenComponent<CascadingValue<SinalDeVolta>>(0);
            b.AddAttribute(1, "Value", sinal);
            b.AddAttribute(2, "ChildContent", (RenderFragment)(c =>
            {
                c.OpenComponent<AtendimentoDoBalcao>(0);
                c.AddAttribute(1, nameof(AtendimentoDoBalcao.Marcar), true);
                c.CloseComponent();
            }));
            b.CloseComponent();
        });

    /// <summary>Marca pelo botão da tela (o rótulo "Marcar …" sem nada faltando) e espera o desfecho.</summary>
    private void MarcarOQueEstaNaTela(IRenderedFragment tela, Paciente paciente)
    {
        Esperar(() => Texto(tela).Contains(paciente.Nome)
                      && tela.FindAll("button.ra-acao").Any(b => !b.HasAttribute("disabled")
                          && !b.ClassList.Contains("ra-acao-falta") && b.TextContent.Trim().StartsWith("Marcar ", StringComparison.Ordinal)));
        // O clique termina numa pergunta (o comprovante de agendamento): o teste não espera o clique,
        // espera a pergunta e responde "não", como quem só marca por telefone.
        var dialogos = _ctxAtual!.Services.GetRequiredService<Dialogos>();
        var botao = tela.FindAll("button.ra-acao").First();
        _ = tela.InvokeAsync(() => botao.ClickAsync(new MouseEventArgs()));
        Esperar(() =>
        {
            if (dialogos.Atual is { } d) tela.InvokeAsync(() => dialogos.Responder(d, false)).GetAwaiter().GetResult();
            return tela.FindAll("button").Any(b => b.TextContent.Trim() == "Marcar outro");
        });
        using var db = Db();
        var marcado = Assert.Single(db.Agendamentos.Where(a => a.PacienteId == paciente.Id));
        // A pílula da hora marcada deixa de ser "livre" ali mesmo (defeito 7 da mesma bateria).
        var rotulo = marcado.DataHora.ToString("HH:mm");
        Esperar(() => tela.FindAll("button.ra-hora").Any(b => b.TextContent.Trim() == rotulo && b.ClassList.Contains("ocupada")));
        Assert.True(tela.Find("fieldset.ra-travado").HasAttribute("disabled"));
    }

    [ThreadStatic] private static IRenderedFragment? _ultimaTela;

    private static string Texto(IRenderedFragment tela) { _ultimaTela = tela; return string.Concat(tela.Nodes.Select(n => n.TextContent)); }

    private (Profissional Prof, Paciente Ana, Paciente Bia) Semear(string sufixo)
    {
        var marca = $"{sufixo}{Guid.NewGuid():N}"[..14];
        using var db = Db();
        var prof = new Profissional { Nome = $"Dra. Ficticia {marca}", NomeCurto = $"Ficticia {marca}" };
        var ana = new Paciente { Nome = $"Ana Ficticia {marca}", ConvenioCodigo = "Particular" };
        var bia = new Paciente { Nome = $"Bia Ficticia {marca}", ConvenioCodigo = "Particular" };
        db.AddRange(prof, ana, bia);
        db.SaveChanges();
        return (prof, ana, bia);
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext? _ctxAtual;

    private TestContext Contexto(JanelasDeTeste janelas)
    {
        var ctx = new TestContext();
        _ctxAtual = ctx;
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
        ctx.Services.AddSingleton<IJanelasDoAtendimento>(janelas);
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
