using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108, formulários do Estoque. D16: depois de registrar os materiais da sessão, o
/// formulário mostra o saldo já com a baixa e não oferece "Tentar baixa novamente" quando nada falhou.
/// D25: no inventário, a contagem igual ao saldo não pede motivo — nada é registrado.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class FormulariosDoEstoqueBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly UsuarioSistema _gerente;

    public FormulariosDoEstoqueBlazorTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        _gerente = new UsuarioSistema
        {
            Nome = "Gestão fictícia", Login = "gestao.d16", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(_gerente);
        db.SaveChanges();
        new SessaoUsuario().Entrar(_gerente);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    [Fact]
    public async Task D16_depois_da_baixa_o_saldo_e_o_de_agora_e_nao_ha_tentar_de_novo()
    {
        int agendamentoId;
        using (var db = Banco())
        {
            var repo = new ClinicaRepositorio(db);
            await new PoliticaMateriaisService(repo).SalvarAsync(ModoMateriais.Gestao, _gerente.Id);
            var inicio = (await new PoliticaMateriaisService(repo).ObterAsync()).AtivadaEm!.Value;
            var estoque = new EstoqueService(repo);
            var agulha = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha fictícia", Uso = UsoEstoque.Procedimentos });
            await estoque.EntrarAsync(agulha.Id, 10m, custoUnitario: 0.2m, data: DateOnly.FromDateTime(inicio).AddDays(-1));
            var p = new Paciente { Nome = "Paciente fictício" };
            var quando = inicio.AddSeconds(1);
            var a = new Agendamento
            {
                Paciente = p, DataHora = quando, Status = StatusAgendamento.Realizado, FimAtendimentoEm = quando.AddMinutes(30),
                Atendimento = new Atendimento { Paciente = p, Data = DateOnly.FromDateTime(quando) }
            };
            db.Add(a);
            await db.SaveChangesAsync();
            agendamentoId = a.Id;
        }

        using var ctx = Contexto();
        var form = ctx.RenderComponent<MateriaisAtendimentoForm>(p => p.Add(x => x.AgendamentoId, agendamentoId));
        Esperar(() => form.Markup.Contains("Disponível: 10 un"));

        form.Find("input[aria-label='Quantidade utilizada de Agulha fictícia']").Change("3");
        form.FindAll("button").Single(b => b.TextContent.Trim() == "Registrar materiais").Click();

        Esperar(() => form.Markup.Contains("Materiais registrados e baixados do estoque."));
        Esperar(() => form.Markup.Contains("Disponível: 7 un"));
        Assert.DoesNotContain("Disponível: 10 un", form.Markup);
        Assert.DoesNotContain(form.FindAll("button"), b => b.TextContent.Contains("Tentar baixa novamente"));
    }

    /// <summary>
    /// D241: com o lote errado a sessão ficava presa, sem ter onde corrigir. O lote que não existe é recusado na hora; o vencido
    /// fica pendente, com os campos ligados, e a correção baixa.
    /// </summary>
    [Fact]
    public async Task D241_o_lote_errado_se_corrige_na_propria_janela_e_a_baixa_sai()
    {
        int agendamentoId;
        using (var db = Banco())
        {
            var repo = new ClinicaRepositorio(db);
            await new PoliticaMateriaisService(repo).SalvarAsync(ModoMateriais.Gestao, _gerente.Id);
            var inicio = (await new PoliticaMateriaisService(repo).ObterAsync()).AtivadaEm!.Value;
            var dia = DateOnly.FromDateTime(inicio);
            var estoque = new EstoqueService(repo);
            var agulha = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha fictícia", Uso = UsoEstoque.Procedimentos, ExigirLote = true });
            await estoque.EntrarAsync(agulha.Id, 10m, custoUnitario: 0.2m, data: dia.AddDays(-1), lote: "BOM", validade: dia.AddDays(400));
            await estoque.EntrarAsync(agulha.Id, 5m, custoUnitario: 0.2m, data: dia.AddDays(-1), lote: "VENCIDO", validade: dia.AddDays(-1));
            var p = new Paciente { Nome = "Paciente fictício" };
            var quando = inicio.AddSeconds(1);
            var a = new Agendamento
            {
                Paciente = p, DataHora = quando, Status = StatusAgendamento.Realizado, FimAtendimentoEm = quando.AddMinutes(30),
                Atendimento = new Atendimento { Paciente = p, Data = DateOnly.FromDateTime(quando) }
            };
            db.Add(a);
            await db.SaveChangesAsync();
            agendamentoId = a.Id;
        }
        const string quantidade = "input[aria-label='Quantidade utilizada de Agulha fictícia']", lote = "input[aria-label='Lote utilizado de Agulha fictícia']";

        using var ctx = Contexto();
        var form = ctx.RenderComponent<MateriaisAtendimentoForm>(p => p.Add(x => x.AgendamentoId, agendamentoId));
        Esperar(() => form.FindAll(lote).Count == 1);

        // O lote que não existe: recusa com os lotes, nada gravado e os campos continuam ligados.
        form.Find(quantidade).Change("2");
        form.Find(lote).Change("ERRADO");
        Botao("Registrar materiais").Click();
        Esperar(() => form.Markup.Contains("O lote ERRADO não existe em Agulha fictícia."));
        Assert.Contains("BOM (10 un", form.Markup);
        Assert.False(form.Find(lote).HasAttribute("disabled"));

        // O vencido: o registro fica pendente e se corrige aqui.
        form.Find(lote).Change("VENCIDO");
        Botao("Registrar materiais").Click();
        Esperar(() => form.FindAll("button").Any(b => b.TextContent.Trim() == "Tentar baixa novamente"));
        Assert.False(form.Find(lote).HasAttribute("disabled"));
        Assert.Contains("corrija na lista e tente a baixa de novo", form.Markup);

        form.Find(lote).Change("BOM");
        Botao("Tentar baixa novamente").Click();
        Esperar(() => form.Markup.Contains("Materiais registrados e baixados do estoque."));
        Assert.True(form.Find(lote).HasAttribute("disabled"));
        using var conferir = Banco();
        Assert.Equal(("BOM", 2m), conferir.Set<MovimentoEstoque>().AsNoTracking().Where(m => m.Tipo == TipoMovimentoEstoque.Saida)
            .AsEnumerable().Select(m => (m.Lote!, m.Quantidade)).Single());

        AngleSharp.Dom.IElement Botao(string rotulo) => form.FindAll("button").Single(b => b.TextContent.Trim() == rotulo);
    }

    [Fact]
    public async Task D25_inventario_com_a_mesma_quantidade_e_sem_motivo_nao_registra_nada()
    {
        int itemId;
        using (var db = Banco())
        {
            var estoque = new EstoqueService(new ClinicaRepositorio(db));
            var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Gaze fictícia", Uso = UsoEstoque.Procedimentos });
            await estoque.EntrarAsync(item.Id, 12m, custoUnitario: 1m, data: DateOnly.FromDateTime(DateTime.Today));
            itemId = item.Id;
        }

        MovimentoEstoque? concluiu = new();
        var chamou = false;
        using var ctx = Contexto();
        var form = ctx.RenderComponent<InventarioEstoqueForm>(p => p
            .Add(x => x.ItemId, itemId).Add(x => x.Item, "Gaze fictícia").Add(x => x.Saldo, 12m).Add(x => x.Unidade, "un")
            .Add(x => x.AoConcluir, (MovimentoEstoque? m) => { concluiu = m; chamou = true; }));
        Esperar(() => form.FindAll("input.campo.valor").Count == 1);

        form.Find("input.campo.valor").Input("12");
        Esperar(() => form.Markup.Contains("Bate com o sistema"));
        Assert.DoesNotContain("Por que a contagem não bateu?", form.Markup);
        form.FindAll("button").Single(b => b.TextContent.Contains("Registrar contagem")).Click();

        Esperar(() => chamou || form.Markup.Contains("sem motivo"));
        Assert.True(chamou, "a contagem que bate não pode ser recusada por falta de motivo");
        Assert.Null(concluiu);
        using var conferir = Banco();
        Assert.Single(await new EstoqueService(new ClinicaRepositorio(conferir)).MovimentosAsync(itemId));
    }

    /// <summary>
    /// Homologação 21/12/2026 (2ª rodada): a saída de rotina de item só de procedimentos nasce desligada, com o porquê
    /// escrito antes do Registrar; a recusa de um tipo some ao trocar de tipo; a validade exigida leva asterisco; a frase
    /// "Saída maior que o saldo…" só aparece fora da entrada; o lote de origem sugere os lotes com saldo.
    /// </summary>
    [Fact]
    public async Task Movimento_diz_antes_o_que_o_item_nao_aceita_e_limpa_a_recusa_ao_trocar_de_tipo()
    {
        int itemId;
        using (var db = Banco())
        {
            var estoque = new EstoqueService(new ClinicaRepositorio(db));
            var item = await estoque.SalvarItemAsync(new ItemEstoque
            {
                Nome = "Cânula fictícia", Uso = UsoEstoque.Procedimentos, ExigirLote = true, ExigirValidade = true
            });
            await estoque.EntrarAsync(item.Id, 5m, data: DateOnly.FromDateTime(DateTime.Today),
                validade: DateOnly.FromDateTime(DateTime.Today).AddYears(1), lote: "CN-7");
            itemId = item.Id;
        }

        using var ctx = Contexto();
        var form = ctx.RenderComponent<MovimentoEstoqueForm>(p => p.Add(x => x.ItemId, itemId).Add(x => x.Item, "Cânula fictícia"));
        Esperar(() => form.Markup.Contains("só de procedimentos"));

        var saida = form.FindAll(".segmentado button").Single(b => b.TextContent.Contains("Saída"));
        Assert.True(saida.HasAttribute("disabled"), "a saída de rotina de item só de procedimentos nasce desligada");
        Assert.Contains("só de procedimentos", saida.GetAttribute("title"));

        // Entrada: validade e lote com asterisco; a frase da saída não aparece.
        var validade = form.FindAll("label.campo-bloco").Single(l => l.TextContent.Contains("Validade do lote"));
        Assert.NotNull(validade.QuerySelector("b.obrigatorio"));
        var lote = form.FindAll("label.campo-bloco").Single(l => l.QuerySelector(".campo-rotulo")!.TextContent.Trim().StartsWith("Lote"));
        Assert.NotNull(lote.QuerySelector("b.obrigatorio"));
        Assert.DoesNotContain("Saída maior que o saldo", form.Markup);

        // A recusa do Registrar (sem quantidade) some ao trocar de tipo.
        form.FindAll("button").Single(b => b.TextContent.Contains("Registrar")).Click();
        Esperar(() => form.Markup.Contains("Informe a quantidade"));
        form.FindAll(".segmentado button").Single(b => b.TextContent.Contains("Perda")).Click();
        Esperar(() => !form.Markup.Contains("Informe a quantidade"));

        // Perda: a frase da saída aparece, e o lote de origem sugere o lote com saldo.
        Assert.Contains("Saída maior que o saldo", form.Markup);
        Assert.Contains("CN-7 — 5 un, vence", form.Markup);
        Assert.NotNull(form.Find("datalist option[value='CN-7']"));
    }

    /// <summary>
    /// Homologação 21/12/2026 (2ª rodada): a contagem mostra a diferença enquanto se digita; achando a menos num item
    /// que exige lote, o motivo é pedido e o lote é opcional (só a contagem que acha a mais traz saldo novo).
    /// </summary>
    [Fact]
    public async Task Inventario_mostra_a_diferenca_e_a_menos_nao_exige_lote()
    {
        int itemId;
        using (var db = Banco())
        {
            var estoque = new EstoqueService(new ClinicaRepositorio(db));
            var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Soro fictício", Uso = UsoEstoque.Ambos, ExigirLote = true });
            await estoque.EntrarAsync(item.Id, 12m, data: DateOnly.FromDateTime(DateTime.Today), lote: "SR-1");
            itemId = item.Id;
        }

        MovimentoEstoque? concluiu = null;
        using var ctx = Contexto();
        var form = ctx.RenderComponent<InventarioEstoqueForm>(p => p
            .Add(x => x.ItemId, itemId).Add(x => x.Item, "Soro fictício").Add(x => x.Saldo, 12m).Add(x => x.Unidade, "un")
            .Add(x => x.AoConcluir, (MovimentoEstoque? m) => concluiu = m));
        Esperar(() => form.FindAll("input.campo.valor").Count == 1);
        Assert.Contains("12 un", form.Markup);

        form.Find("input.campo.valor").Input("10");
        Esperar(() => form.Markup.Contains("Diferença: −2 un"));
        var lote = form.FindAll("label.campo-bloco").Single(l => l.TextContent.Contains("Lote contado"));
        Assert.Null(lote.QuerySelector("b.obrigatorio"));

        form.Find("textarea").Change("dois frascos vencidos descartados");
        form.FindAll("button").Single(b => b.TextContent.Contains("Registrar contagem")).Click();
        Esperar(() => concluiu is not null || form.Markup.Contains("campo-erro") || form.Markup.Contains("aviso erro"));
        Assert.NotNull(concluiu);
        Assert.False(concluiu!.AjusteParaCima);

        form.Find("input.campo.valor").Input("15");
        Esperar(() => form.Markup.Contains("Diferença: +3 un"));
        lote = form.FindAll("label.campo-bloco").Single(l => l.TextContent.Contains("Lote contado"));
        Assert.NotNull(lote.QuerySelector("b.obrigatorio"));
    }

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
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        ctx.Services.AddTelasBlazor();
        return ctx;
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
}
