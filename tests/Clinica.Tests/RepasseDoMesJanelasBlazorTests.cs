using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// As janelas do Repasse do mês clicadas de verdade (homologação do PR 112). D227: o clique duplo em Estornar abria a
/// pergunta duas vezes. D211: depois de um filtro ou do Detalhar, o Esc não fechava os Atendimentos por profissional.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class RepasseDoMesJanelasBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public RepasseDoMesJanelasBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public async Task D227_o_clique_duplo_em_estornar_abre_uma_pergunta_so()
    {
        // O segundo clique do clique duplo chegava antes de a pergunta aparecer, entrava na fila e abria outra igual
        // depois de a primeira ser respondida.
        var primeiro = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var codigo = $"HE{Guid.NewGuid().ToString("N")[..6]}";
        var medico = await SessoesSemRegraAsync("Dr. Clique Duplo 2212", codigo, Convenio.UnimedPadrao, TipoCodigo.Acupuntura, primeiro);
        using (var db = Db())
        {
            db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = codigo, Tipo = TipoCodigo.Acupuntura, Valor = 100m });
            await db.SaveChangesAsync();
            await new RepasseService(new ClinicaRepositorio(db)).SalvarRegraAsync(new RegraRepasse
            {
                ProfissionalId = medico.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 40m, Ativa = true, VigenteDe = primeiro
            }, "teste");
        }

        using var ctx = Contexto();
        var tela = AbrirORepasse(ctx);
        AbrirOFechar(tela, medico);
        tela.FindAll(".modal input[type='checkbox']").Last().Change(false);
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => { using var leitura = Db(); return leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id && r.CanceladoEm == null); });
        Assentar(tela);

        void CliqueDuploEmEstornar()
        {
            // Cada clique no botão como ele está na tela naquela hora, como no navegador.
            for (var i = 0; i < 2; i++)
                LinhaDoRepasse(tela, medico).QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Estornar").Click();
            Esperar(() => tela.FindAll(".modal textarea").Count == 1);
        }

        // Desistir fecha de vez, e o botão continua servindo.
        CliqueDuploEmEstornar();
        tela.FindAll(".modal-rodape button").Single(b => b.TextContent.Trim() == "Voltar").Click();
        Assentar(tela);
        Assert.Empty(tela.FindAll(".modal"));
        using (var leitura = Db())
            Assert.Null(leitura.RepassesApurados.Single(r => r.ProfissionalId == medico.Id).CanceladoEm);

        // Estornar grava uma vez, com um aviso só e nenhuma pergunta depois.
        CliqueDuploEmEstornar();
        tela.Find(".modal textarea").Input("refazer com o valor novo");
        tela.FindAll(".modal-rodape button").Single(b => b.TextContent.Trim() == "Estornar").Click();
        Esperar(() => { using var leitura = Db(); return leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id && r.CanceladoEm != null); });
        Assentar(tela);
        Assert.Empty(tela.FindAll(".modal"));
        Assert.Single(ctx.Services.GetRequiredService<Notificacoes>().Ativas, n => n.Texto.StartsWith("Repasse estornado", StringComparison.Ordinal));
        Assert.Contains(LinhaDoRepasse(tela, medico).QuerySelectorAll("button"), b => b.TextContent.Trim() == "Fechar");
    }

    [Fact]
    public async Task D211_o_esc_fecha_os_atendimentos_por_profissional_sem_perguntar_e_o_foco_nao_sai_da_janela()
    {
        var medico = await SessoesSemRegraAsync("Dr. Relatório 2212", "Amil", Convenio.Amil, TipoCodigo.Acupuntura, new DateOnly(Hoje.Year, Hoje.Month, 1));
        using var ctx = Contexto();
        var tela = AbrirORepasse(ctx);

        void Abrir()
        {
            tela.FindAll("button").Single(b => b.TextContent.Trim() == "Atendimentos por profissional").Click();
            Esperar(() => tela.FindAll(".modal .rel-prof-tabela").Count == 1);
        }
        void EscFecha()
        {
            tela.Find(".modal-fundo").KeyDown("Escape");
            Assentar(tela);
            Assert.Empty(tela.FindAll(".modal"));
        }

        // Logo ao abrir.
        Abrir();
        EscFecha();

        // Filtro não é dado a perder: nenhuma pergunta de descarte.
        Abrir();
        tela.FindAll(".rel-prof-filtros input[type='date']").First().Change(new DateOnly(Hoje.Year, Hoje.Month, 1).AddDays(-1).ToString("yyyy-MM-dd"));
        Assentar(tela);
        tela.Find(".rel-prof-filtros select").Change(medico.Id.ToString());
        Assentar(tela);
        EscFecha();

        // Detalhar e Ver todos somem com o clique: o foco fica no filtro da janela, onde o Esc chega.
        Abrir();
        var focos = Focos(ctx);
        tela.FindAll(".rel-prof-tabela tbody tr").Single(l => l.TextContent.Contains(medico.Nome)).QuerySelector("button")!.Click();
        Esperar(() => Focos(ctx) > focos);
        FocoNoFiltro(ctx, tela);
        Assert.Empty(tela.FindAll(".modal button").Where(b => b.TextContent.Trim() == "Detalhar"));
        focos = Focos(ctx);
        tela.FindAll(".modal-rodape button").Single(b => b.TextContent.Trim() == "Ver todos").Click();
        Esperar(() => Focos(ctx) > focos);
        FocoNoFiltro(ctx, tela);
        EscFecha();
    }

    // ---------------------------------------------------------------------------------------- apoio

    private const string Foco = "Blazor._internal.domWrapper.focus";

    private static int Focos(TestContext ctx) => ctx.JSInterop.Invocations.Count(i => i.Identifier == Foco);

    /// <summary>O foco pedido foi para o filtro Profissional. Pela referência do formulário: o bUnit perde a do elemento a cada redesenho.</summary>
    private static void FocoNoFiltro(TestContext ctx, IRenderedComponent<Raiz> tela)
    {
        var form = tela.FindComponent<AtendimentosPorProfissionalForm>().Instance;
        var filtro = (ElementReference)typeof(AtendimentosPorProfissionalForm)
            .GetField("_filtro", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
        Assert.Equal(filtro.Id, ((ElementReference)ctx.JSInterop.Invocations.Last(i => i.Identifier == Foco).Arguments[0]!).Id);
    }

    private static readonly DateOnly Hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());

    /// <summary>Abre a tela Repasse no mês atual: nos dez primeiros dias ela abre no mês que acabou.</summary>
    private static IRenderedComponent<Raiz> AbrirORepasse(TestContext ctx)
    {
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes)));
        Assentar(tela);
        if (Clinica.Application.Modelos.FechamentoDoRepasse.MesDeAbertura(Hoje).Month != Hoje.Month)
        {
            tela.Find("button[aria-label='Próximo mês']").Click();
            Assentar(tela);
        }
        return tela;
    }

    private static void AbrirOFechar(IRenderedComponent<Raiz> tela, Profissional medico)
    {
        LinhaDoRepasse(tela, medico).QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Fechar").Click();
        Esperar(() => tela.FindAll(".modal").Count == 1);
    }

    private static AngleSharp.Dom.IElement LinhaDoRepasse(IRenderedComponent<Raiz> tela, Profissional medico)
        => tela.FindAll("section[aria-label='Repasse por profissional'] tbody tr")
            .Single(l => l.QuerySelector("span.principal")?.TextContent.Contains(medico.Nome, StringComparison.Ordinal) == true);

    /// <summary>
    /// Um médico novo e as sessões REALIZADAS dele, de convênio e sem regra nenhuma, nos dias pedidos (o
    /// horário diz quem atendeu, como no Repasse do mês).
    /// </summary>
    private async Task<Profissional> SessoesSemRegraAsync(string nome, string codigo, Convenio familia, TipoCodigo tipo, params DateOnly[] dias)
    {
        var medico = new Profissional { Nome = $"{nome} {Guid.NewGuid().ToString("N")[..6]}" };
        using (var db = Db())
        {
            db.Add(medico);
            await db.SaveChangesAsync();
        }
        await SessoesDoMedicoAsync(medico, codigo, familia, tipo, dias);
        return medico;
    }

    /// <summary>Sessões REALIZADAS de um paciente novo do convênio pedido, atendidas pelo médico, nos dias pedidos.</summary>
    private async Task SessoesDoMedicoAsync(Profissional medico, string codigo, Convenio familia, TipoCodigo tipo, params DateOnly[] dias)
    {
        using var db = Db();
        var paciente = new Paciente { Nome = $"Paciente {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
        db.Add(paciente);
        await db.SaveChangesAsync();
        foreach (var dia in dias.Distinct())
        {
            var atendimento = new Atendimento
            {
                PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 30))
            };
            db.Atendimentos.Add(atendimento);
            await db.SaveChangesAsync();
            db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro,
                DataPrevistaFaturamento = dia, Status = StatusCodigo.Baixado, DataBaixa = dia
            });
            db.Agendamentos.Add(new Agendamento
            {
                PacienteId = paciente.Id, ProfissionalId = medico.Id, AtendimentoId = atendimento.Id,
                DataHora = dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado,
                ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
            });
            await db.SaveChangesAsync();
        }
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext Contexto(HostMudo? host = null)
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
        ctx.Services.AddSingleton<IHostDaTela>(host ?? new HostMudo());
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
        public Task<string?> AbrirPreviaAsync(byte[] pdf, string nomeSugerido) => Task.FromResult<string?>(null);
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
