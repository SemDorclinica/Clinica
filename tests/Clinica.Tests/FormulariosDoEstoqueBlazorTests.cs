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
            .Add(x => x.ItemId, itemId).Add(x => x.Item, "Gaze fictícia").Add(x => x.SaldoAtual, "12 un")
            .Add(x => x.AoConcluir, (MovimentoEstoque? m) => { concluiu = m; chamou = true; }));
        Esperar(() => form.FindAll("input.campo.valor").Count == 1);

        form.Find("input.campo.valor").Change("12");
        form.FindAll("button").Single(b => b.TextContent.Contains("Registrar contagem")).Click();

        Esperar(() => chamou || form.Markup.Contains("sem motivo"));
        Assert.True(chamou, "a contagem que bate não pode ser recusada por falta de motivo");
        Assert.Null(concluiu);
        using var conferir = Banco();
        Assert.Single(await new EstoqueService(new ClinicaRepositorio(conferir)).MovimentosAsync(itemId));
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
