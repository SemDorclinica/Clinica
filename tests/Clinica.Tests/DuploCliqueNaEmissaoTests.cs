using AngleSharp.Dom;
using Bunit;
using Bunit.Rendering;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Formularios.Recepcao;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Clique duplo e triplo nos botões de emissão (homologação 12/12/2026). No HML, o 2º clique de
/// "Emitir e imprimir" da declaração mostrava "Já existe um documento com este número": a trava
/// do <see cref="DocumentoForm"/> subia DEPOIS da pergunta do comparecimento (um await), e o
/// Blazor deixa o clique seguinte correr nesse intervalo. Os cliques aqui chegam no MESMO
/// despacho, antes de a tela se redesenhar — como no navegador. A afirmação é sobre o BANCO
/// (um documento só) e sobre a tela (nenhum erro, uma pergunta só).
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class DuploCliqueNaEmissaoTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public DuploCliqueNaEmissaoTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Declaracao_de_comparecimento_com_varios_cliques_sai_uma_vez_sem_erro_e_pergunta_uma_vez(int cliques)
    {
        // Sem horário na agenda do dia: a folha PERGUNTA antes de emitir — é o await que abria a janela do 2º clique.
        var paciente = Semear($"Decl{cliques}");
        using var ctx = Contexto();
        DocumentoForm.Emitido? emitido = null;
        var form = ctx.RenderComponent<DocumentoForm>(p => p
            .Add(x => x.PacienteId, paciente.Id).Add(x => x.Tipo, TipoDocumentoClinico.Comparecimento)
            .Add(x => x.AoConcluir, e => emitido = e));
        EsperarCarregado(form);

        var perguntas = VariosCliquesRespondendo(ctx, form, "Emitir e imprimir", cliques, () => emitido is not null);

        Assert.Equal(["Conferir o comparecimento"], perguntas);
        Assert.DoesNotContain("Já existe", form.Markup, StringComparison.Ordinal);
        using var db = Db();
        Assert.Single(db.DocumentosClinicos.Where(d => d.PacienteId == paciente.Id));
    }

    [Fact]
    public void Enquanto_a_declaracao_espera_a_resposta_o_botao_esta_apagado_dizendo_Emitindo()
    {
        var paciente = Semear("DeclRotulo");
        using var ctx = Contexto();
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();
        var form = ctx.RenderComponent<DocumentoForm>(p => p
            .Add(x => x.PacienteId, paciente.Id).Add(x => x.Tipo, TipoDocumentoClinico.Comparecimento));
        EsperarCarregado(form);

        Esperar(() => form.FindAll("button").Any(b => b.TextContent.Trim() == "Emitir e imprimir" && !b.HasAttribute("disabled")));
        _ = form.InvokeAsync(() => form.FindAll("button").First(b => b.TextContent.Trim() == "Emitir e imprimir").ClickAsync(new MouseEventArgs()));
        Esperar(() => dialogos.Atual is not null);

        var botao = form.FindAll("button").Single(b => b.TextContent.Trim() == "Emitindo…");
        Assert.True(botao.HasAttribute("disabled"));

        // "Voltar e conferir": nada sai, e o botão volta.
        var d = dialogos.Atual!;
        form.InvokeAsync(() => dialogos.Responder(d, false)).GetAwaiter().GetResult();
        Esperar(() => form.FindAll("button").Any(b => b.TextContent.Trim() == "Emitir e imprimir" && !b.HasAttribute("disabled")));
        using var db = Db();
        Assert.Empty(db.DocumentosClinicos.Where(x => x.PacienteId == paciente.Id));
    }

    [Fact]
    public void Orcamento_livre_com_tres_cliques_sai_uma_vez()
    {
        var paciente = Semear("Orc3");
        using var ctx = Contexto();
        string? numero = null;
        var form = ctx.RenderComponent<OrcamentoLivreForm>(p => p
            .Add(x => x.PacienteId, paciente.Id).Add(x => x.Paciente, paciente.Nome)
            .Add(x => x.AoConcluir, (string n) => numero = n));
        form.Find("input[aria-label='Descrição']").Input("Sessão de acupuntura");
        form.Find("input[aria-label='Valor unitário']").Input("150,00");

        VariosCliquesRespondendo(ctx, form, "Emitir e imprimir", 3, () => numero is not null);

        using var db = Db();
        Assert.Single(db.DocumentosFinanceiros.Where(d => d.PacienteId == paciente.Id && d.Tipo == TipoDocumentoFinanceiro.Orcamento));
    }

    // ==================== ajudantes ====================

    /// <summary>
    /// Os cliques no MESMO despacho, sobre o mesmo botão; responde "sim" a cada pergunta até o
    /// documento sair e mais um segundo inteiro (o clique da fila teria a vez dele). Devolve os títulos.
    /// </summary>
    private List<string> VariosCliquesRespondendo(TestContext ctx, IRenderedFragment tela, string rotulo, int cliques, Func<bool> saiu)
    {
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();
        var perguntas = new List<string>();
        Esperar(() => AcharBotao(tela, rotulo) is not null);
        _ = tela.InvokeAsync(() =>
        {
            var botao = AcharBotao(tela, rotulo)
                ?? throw new InvalidOperationException($"O botão \"{rotulo}\" sumiu antes dos cliques.");
            for (var i = 0; i < cliques; i++) _ = botao.ClickAsync(new MouseEventArgs());
        });
        void Responder()
        {
            if (dialogos.Atual is not { } d) return;
            perguntas.Add(d.Titulo);
            tela.InvokeAsync(() => dialogos.Responder(d, true)).GetAwaiter().GetResult();
        }
        void AgoraNao()
        {
            // Papel que pode ir ao paciente pergunta "Enviar agora?": "Agora não" não envia nada.
            try { tela.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Agora não")?.Click(); }
            catch (Exception e) when (e is ElementNotFoundException or ArgumentException or UnknownEventHandlerIdException) { }
        }
        Esperar(() => { Responder(); AgoraNao(); return saiu(); });
        var fim = DateTime.UtcNow.AddSeconds(1);
        while (DateTime.UtcNow < fim) { Responder(); AgoraNao(); Thread.Sleep(25); }
        return perguntas;
    }

    private static IElement? AcharBotao(IRenderedFragment tela, string rotulo)
        => tela.FindAll("button").FirstOrDefault(b => !b.HasAttribute("disabled") && b.TextContent.Trim() == rotulo);

    /// <summary>Um profissional e um paciente PRÓPRIOS do teste, sem horário na agenda, e a direção "entrou" ligada ao profissional.</summary>
    private Paciente Semear(string sufixo)
    {
        var marca = $"{sufixo}{Guid.NewGuid():N}"[..14];
        using var db = Db();
        var prof = new Profissional { Nome = $"Dra. Duplo {marca}", NomeCurto = $"Duplo {marca}", RegistroConselho = "CRM-SP 12345", Ativo = true };
        var paciente = new Paciente { Nome = $"Zilda Duplo {marca}", ConvenioCodigo = "Particular", Endereco = "Rua Fictícia, 1" };
        db.AddRange(prof, paciente);
        db.SaveChanges();
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Nome = prof.Nome, Login = $"duplo.{marca}", Perfil = PerfilAcesso.Gerente, ProfissionalId = prof.Id, Ativo = true
        });
        return paciente;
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
        return ctx;
    }

    private static void EsperarCarregado(IRenderedFragment form)
        => Esperar(() => form.FindAll(".df-folha").Count > 0 && form.FindAll(".esqueleto").Count == 0);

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
        throw new TimeoutException($"A condição não aconteceu a tempo (linha {linha}): {qual}");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        // Abrir o PDF leva um instante de verdade (o leitor abre): com o SQLite respondendo na hora, sem esta
        // espera o 1º clique terminaria inteiro antes do 2º, e o teste veria três emissões SEGUIDAS, não juntas.
        public async Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) { await Task.Delay(300); return null; }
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
