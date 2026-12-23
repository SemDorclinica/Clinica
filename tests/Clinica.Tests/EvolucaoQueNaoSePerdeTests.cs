using AngleSharp.Dom;
using Bunit;
using Clinica.Application;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Componentes.SecoesDoPaciente;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// D155 (homologação do PR 108, 19/12/2026, #276): o texto da evolução se perdia no Voltar do navegador e saía
/// CORTADO depois de uma queda do circuito — a tela mostrava o texto inteiro e o prontuário gravava o que o último
/// aviso do editor tinha levado. Aqui, a folha do médico de verdade (bUnit) com o módulo JS do editor simulado:
/// a cópia local da aba volta ao reabrir, o Salvar relê o campo antes de gravar, e o vazio não vai por cima de
/// um rascunho. O robô do CI (tools/responsivo/evolucao-na-queda.mjs) faz o mesmo no navegador de verdade.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class EvolucaoQueNaoSePerdeTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private const string ModuloDoEditor = "./js/editor-texto-clinico.js";
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public EvolucaoQueNaoSePerdeTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.GerenteVinculadoAProfissional());
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    // ==================== A regra de quando a cópia volta ====================

    [Fact]
    public void A_copia_volta_so_com_texto_diferente_e_mais_nova_que_a_do_servidor()
    {
        var gravado = new DateTime(2026, 12, 19, 10, 10, 0);
        // O servidor ficou com o texto cortado; a aba tem o inteiro, escrito depois.
        Assert.True(EditorTextoClinico.DeveRecuperar("Salvo 10:10; FIM", gravado.AddSeconds(30), true, "Salvo 10:10;", gravado));
        // O servidor nunca recebeu a última mudança: volta, mesmo que o rascunho automático tenha gravado o velho DEPOIS.
        Assert.True(EditorTextoClinico.DeveRecuperar("metade 1 metade 2", gravado.AddSeconds(-3), false, "metade 1", gravado));
        // O servidor sem nada: voltar não perde nada, qualquer que seja a hora.
        Assert.True(EditorTextoClinico.DeveRecuperar("texto do Voltar", gravado.AddHours(-1), true, "", gravado));
        Assert.True(EditorTextoClinico.DeveRecuperar("texto do Voltar", gravado, true, null, null));
        // Confirmada e o servidor é mais novo (escrito em outro lugar depois): fica o do servidor.
        Assert.False(EditorTextoClinico.DeveRecuperar("antigo da aba", gravado.AddMinutes(-5), true, "novo do servidor", gravado));
        // Igual (só a quebra de linha muda) ou vazia: nada volta — a cópia nunca apaga o que o servidor tem.
        Assert.False(EditorTextoClinico.DeveRecuperar("linha 1\r\nlinha 2", gravado.AddMinutes(1), false, "linha 1\nlinha 2", gravado));
        Assert.False(EditorTextoClinico.DeveRecuperar("  ", gravado.AddMinutes(1), false, "texto", gravado));
    }

    // ==================== A folha de verdade ====================

    /// <summary>O Voltar no meio da digitação: a aba guardou o texto, o servidor não. Reaberta, a folha traz o texto e avisa.</summary>
    [Fact]
    public void A_copia_local_mais_nova_volta_ao_reabrir_com_o_aviso_rascunho_recuperado()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        var modulo = Modulo(ctx);
        const string escrito = "Paciente refere melhora da dor lombar. Texto escrito antes do Voltar.";
        modulo.Setup<EditorTextoClinico.CopiaDoNavegador?>("ligar", _ => true)
            .SetResult(new([new TrechoTexto(escrito)], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Confirmado: false));
        var tela = new TelaFalsa();

        var secao = Renderizar(ctx, ContextoDe(paciente, agendamento), tela);

        Esperar(() => secao.FindComponents<EditorTextoClinico>().Count > 0
                      && secao.FindComponent<EditorTextoClinico>().Instance.Texto == escrito);
        var folha = tela.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);
        Esperar(() => secao.Markup.Contains("Rascunho recuperado"));
        Assert.Equal(escrito, folha.Rascunho.TextoEvolucao);
        // O texto voltou inteiro ao servidor: a marca do que falta sai, e não avisa à toa na próxima vez.
        Assert.Equal(folha.ChaveDaCopiaLocal, modulo.Invocations["chegou"].Single().Arguments[0]);
        Assert.True(folha.TemAlteracaoNaoGravada); // o F5/Voltar pergunta, e o rascunho automático guarda no servidor
        // A chave da cópia é por usuário e por sessão: a mesma que a folha deu ao editor.
        var ligar = modulo.Invocations["ligar"].Single();
        Assert.Equal(folha.ChaveDaCopiaLocal, ligar.Arguments[4]);
        Assert.Contains($":{paciente.Id}:{agendamento.Id}:", folha.ChaveDaCopiaLocal);
    }

    /// <summary>
    /// A queda E o navegador fechado (reteste de 23/12/2026): a cópia da aba se foi, só ficou a hora do que não chegou.
    /// A folha não inventa texto nem diz que recuperou tudo: avisa, em vermelho, que falta o fim antes do Salvar.
    /// </summary>
    [Fact]
    public void O_navegador_fechado_antes_do_envio_avisa_que_o_fim_do_texto_nao_chegou()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        var modulo = Modulo(ctx);
        var escritoEm = new DateTimeOffset(DateTime.Today.AddHours(8).AddMinutes(19));
        modulo.Setup<EditorTextoClinico.CopiaDoNavegador?>("ligar", _ => true)
            .SetResult(new(null, escritoEm.ToUnixTimeMilliseconds(), Confirmado: false));
        var tela = new TelaFalsa();

        var secao = Renderizar(ctx, ContextoDe(paciente, agendamento), tela);

        Esperar(() => secao.Markup.Contains("Pode faltar o fim da evolução"));
        var folha = tela.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);
        Assert.Equal(RascunhoAutomatico.FimNaoChegou(escritoEm.LocalDateTime), folha.Mensagem);
        Assert.Equal($"Pode faltar o fim da evolução, escrito em {DateTime.Today:dd/MM} às 08:19: o navegador fechou antes de o "
                     + "sistema receber. Confira e complete o texto antes de salvar.", folha.Mensagem);
        Assert.True(folha.MensagemEhErro);
        Assert.True(string.IsNullOrEmpty(folha.Rascunho.TextoEvolucao));
        Assert.DoesNotContain("Rascunho recuperado", secao.Markup);
        // A marca fica até a pessoa escrever ou salvar: reabrir sem mexer avisa de novo.
        Assert.Empty(modulo.Invocations["chegou"]);
    }

    /// <summary>
    /// O Voltar com a rede caída (CI de 23/12/2026): a página velha segue viva no servidor com o texto pela metade, a
    /// nova recupera o inteiro da aba e o guarda. A velha não o troca pela metade — é o editor que marca a vez.
    /// </summary>
    [Fact]
    public async Task A_pagina_que_o_navegador_largou_nao_troca_o_texto_recuperado_pela_metade()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        var modulo = Modulo(ctx);
        var telaVelha = new TelaFalsa();
        var velha = Renderizar(ctx, ContextoDe(paciente, agendamento), telaVelha);
        Digitar(velha, new TrechoTexto("Dor lombar"));

        modulo.Setup<EditorTextoClinico.CopiaDoNavegador?>("ligar", _ => true)
            .SetResult(new([new TrechoTexto("Dor lombar, melhora de noite.")], DateTimeOffset.Now.ToUnixTimeMilliseconds(), Confirmado: false));
        var telaNova = new TelaFalsa();
        var nova = Renderizar(ctx, ContextoDe(paciente, agendamento), telaNova);
        var folhaNova = telaNova.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);
        Esperar(() => folhaNova.Rascunho.TextoEvolucao == "Dor lombar, melhora de noite.");

        await nova.InvokeAsync(() => folhaNova.ConferirRascunhoAsync(forcar: true));
        Esperar(() => folhaNova.RascunhoGuardadoEm is not null);
        var folhaVelha = telaVelha.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);
        await velha.InvokeAsync(() => folhaVelha.ConferirRascunhoAsync(forcar: true));

        using var db = Db();
        var guardado = db.RascunhosEvolucao.Single(r => r.PacienteId == paciente.Id && r.EncerradoEm == null);
        Assert.Equal("Dor lombar, melhora de noite.", ConteudoDoRascunho.Ler(guardado.Conteudo)!.TextoEvolucao);
    }

    /// <summary>
    /// A queda do circuito segundos depois de digitar (F11.4): o último aviso que chegou ao servidor tem o texto
    /// cortado, o campo tem o inteiro. O Salvar relê o campo e grava o inteiro — e apaga a cópia local.
    /// </summary>
    [Fact]
    public void O_Salvar_rele_o_campo_e_grava_o_texto_inteiro_mesmo_com_o_aviso_perdido_na_queda()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        var modulo = Modulo(ctx);
        const string inteiro = "Sessão de acupuntura sem intercorrências. Salvo 10:10; FIM-GESTAO-10 com o texto inteiro.";
        modulo.Setup<EditorTextoClinico.LeituraDoCampo?>("lerParaGravar", _ => true)
            .SetResult(new([new TrechoTexto(inteiro)], 42));
        var tela = new TelaFalsa();
        var secao = Renderizar(ctx, ContextoDe(paciente, agendamento), tela);
        Esperar(() => Botao(secao, "Salvar sessão") is { } b && !b.HasAttribute("disabled"));

        // O que chegou ao servidor antes da queda: o texto pela metade.
        Digitar(secao, new TrechoTexto("Sessão de acupuntura sem intercorrências. Salvo 10:10;"));
        Botao(secao, "Salvar sessão")!.Click();

        Esperar(() =>
        {
            using var db = Db();
            return db.Evolucoes.Any(e => e.PacienteId == paciente.Id && e.CanceladaEm == null);
        });
        using (var db = Db())
            Assert.Equal(inteiro, db.Evolucoes.Single(e => e.PacienteId == paciente.Id && e.CanceladaEm == null).TextoEvolucao);
        Esperar(() => modulo.Invocations["apagarCopia"].Count > 0);
        Assert.Equal(inteiro, modulo.Invocations["apagarCopia"].Single().Arguments[1]);
    }

    /// <summary>O Salvar não grava às cegas: sem conseguir reler o campo (a conexão caiu de vez), recusa e diz o que fazer.</summary>
    [Fact]
    public void Sem_conseguir_reler_o_campo_o_Salvar_nao_grava_e_diz_por_que()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        var modulo = Modulo(ctx);
        modulo.Setup<EditorTextoClinico.LeituraDoCampo?>("lerParaGravar", _ => true)
            .SetException(new Microsoft.JSInterop.JSDisconnectedException("queda simulada"));
        var tela = new TelaFalsa();
        var secao = Renderizar(ctx, ContextoDe(paciente, agendamento), tela);
        Esperar(() => Botao(secao, "Salvar sessão") is { } b && !b.HasAttribute("disabled"));
        Digitar(secao, new TrechoTexto("Texto pela metade"));

        Botao(secao, "Salvar sessão")!.Click();

        var folha = tela.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);
        Esperar(() => folha.Mensagem == EditorTextoClinico.FraseNaoConferiu);
        Assert.True(folha.MensagemEhErro);
        using var db = Db();
        Assert.False(db.Evolucoes.Any(e => e.PacienteId == paciente.Id));
    }

    /// <summary>A sessão tinha rascunho com texto e o campo ficou vazio: o Salvar recusa, nunca grava a evolução vazia como completa.</summary>
    [Fact]
    public void O_Salvar_recusa_a_evolucao_vazia_quando_havia_rascunho_com_texto()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        var modulo = Modulo(ctx);
        modulo.Setup<EditorTextoClinico.CopiaDoNavegador?>("ligar", _ => true)
            .SetResult(new([new TrechoTexto("Rascunho que estava na aba")], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), false));
        modulo.Setup<EditorTextoClinico.LeituraDoCampo?>("lerParaGravar", _ => true).SetResult(new([], 7));
        var tela = new TelaFalsa();
        var secao = Renderizar(ctx, ContextoDe(paciente, agendamento), tela);
        Esperar(() => secao.Markup.Contains("Rascunho recuperado"));
        Esperar(() => Botao(secao, "Salvar sessão") is { } b && !b.HasAttribute("disabled"));
        // EVA preenchida: a sessão TEM o que gravar, e é por isso que o vazio iria como completo.
        var folha = tela.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);
        folha.Rascunho.EvaAntes = 6;
        Digitar(secao);

        Botao(secao, "Salvar sessão")!.Click();

        Esperar(() => folha.Mensagem == RascunhoAutomatico.EvolucaoVaziaComRascunho);
        Assert.True(folha.MensagemEhErro);
        using var db = Db();
        Assert.False(db.Evolucoes.Any(e => e.PacienteId == paciente.Id));
    }

    /// <summary>
    /// D145 (homologação 19/12, F8.2): a frase vermelha da recusa do Salvar ficava no rodapé com a EVA e a evolução já
    /// preenchidas, até o próximo Salvar. Agora sai na primeira conferência depois de a folha mudar.
    /// </summary>
    [Fact]
    public async Task A_frase_da_recusa_do_Salvar_sai_quando_a_pessoa_preenche_a_folha()
    {
        var (paciente, agendamento) = Semear();
        using var ctx = Contexto();
        Modulo(ctx);
        var tela = new TelaFalsa();
        var secao = Renderizar(ctx, ContextoDe(paciente, agendamento), tela);
        Esperar(() => Botao(secao, "Salvar sessão") is { } b && !b.HasAttribute("disabled"));
        var folha = tela.Guardado(FolhaDoAtendimento.Chave, () => (FolhaDoAtendimento)null!);

        Botao(secao, "Salvar sessão")!.Click();
        Esperar(() => folha.MensagemEhErro && secao.Markup.Contains("Registre ao menos a dor (EVA)"));

        // A conferência sem mudança não tira a frase: ela ainda vale.
        await secao.InvokeAsync(() => folha.ConferirRascunhoAsync());
        Assert.Contains("Registre ao menos a dor (EVA)", secao.Markup);

        folha.Rascunho.EvaAntes = 6;
        folha.Rascunho.EvaDepois = 3;
        await secao.InvokeAsync(() => folha.ConferirRascunhoAsync());
        Esperar(() => !secao.Markup.Contains("Registre ao menos a dor (EVA)"));
        Assert.Null(folha.Mensagem);
        Assert.False(folha.MensagemEhErro);
    }

    // ==================== Apoio ====================

    private static BunitJSModuleInterop Modulo(TestContext ctx)
    {
        var modulo = ctx.JSInterop.SetupModule(ModuloDoEditor);
        modulo.Mode = JSRuntimeMode.Loose;
        return modulo;
    }

    private static ContextoDoPaciente ContextoDe(Paciente paciente, Agendamento agendamento)
        => new(paciente.Id, paciente.Nome, agendamento.Id, null, DateOnly.FromDateTime(agendamento.DataHora), 1);

    private static IRenderedFragment Renderizar(TestContext ctx, ContextoDoPaciente contexto, ITelaDoPaciente tela)
        => ctx.Render(b =>
        {
            b.OpenComponent<CascadingValue<ContextoDoPaciente>>(0);
            b.AddAttribute(1, "Value", contexto);
            b.AddAttribute(2, "IsFixed", true);
            b.AddAttribute(3, "ChildContent", (RenderFragment)(b2 =>
            {
                b2.OpenComponent<CascadingValue<ITelaDoPaciente>>(0);
                b2.AddAttribute(1, "Value", tela);
                b2.AddAttribute(2, "IsFixed", true);
                b2.AddAttribute(3, "ChildContent", (RenderFragment)(b3 =>
                {
                    b3.OpenComponent<SecaoAtendimento>(0);
                    b3.CloseComponent();
                }));
                b2.CloseComponent();
            }));
            b.CloseComponent();
        });

    /// <summary>O aviso que o módulo JS manda a cada tecla (o que CHEGOU ao servidor).</summary>
    private static void Digitar(IRenderedFragment f, params TrechoTexto[] trechos)
    {
        Esperar(() => f.FindComponents<EditorTextoClinico>().Count > 0);
        var editor = f.FindComponent<EditorTextoClinico>();
        editor.InvokeAsync(() => editor.Instance.Mudou(trechos.ToList())).GetAwaiter().GetResult();
    }

    private static IElement? Botao(IRenderedFragment f, string rotulo)
        => f.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == rotulo);

    /// <summary>Um paciente e um horário de HOJE, próprios do teste (dados fictícios).</summary>
    private (Paciente Paciente, Agendamento Agendamento) Semear()
    {
        var marca = Guid.NewGuid().ToString("N")[..10];
        using var db = Db();
        var prof = new Profissional { Nome = $"Dra. Queda {marca}", NomeCurto = $"Queda {marca}" };
        var paciente = new Paciente { Nome = $"Teste Evolucao Queda {marca}", ConvenioCodigo = "Particular" };
        db.AddRange(prof, paciente);
        db.SaveChanges();
        var ag = new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = prof.Id, DataHora = DateTime.Today.AddHours(11).AddMinutes(30),
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
            ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples), Status = StatusAgendamento.Agendado,
            DuracaoMinutos = 30, CriadoPor = "teste", CriadoEm = DateTime.Today
        };
        db.Add(ag);
        db.SaveChanges();
        return (paciente, ag);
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

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            try { if (condicao()) return; }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
            catch (ElementNotFoundException) { }
            Thread.Sleep(25);
        }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    private sealed class TelaFalsa : ITelaDoPaciente
    {
        private readonly Dictionary<string, object> _guardados = [];
        public Task RelerCabecalhoAsync() => Task.CompletedTask;
        public void IrPara(string secao, int subAba = 0) { }
        public T Guardado<T>(string chave, Func<T> criar) where T : class
        {
            if (_guardados.TryGetValue(chave, out var o) && o is T t) return t;
            var novo = criar();
            _guardados[chave] = novo;
            return novo;
        }
        public void AvisarMudanca() { }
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
