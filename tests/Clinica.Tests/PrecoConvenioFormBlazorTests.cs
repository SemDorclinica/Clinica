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
/// Homologação do PR 108, formulário de preço do convênio. D125: no reajuste, o complemento da eletro usa a
/// acupuntura da vigência que se edita, não a de hoje.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PrecoConvenioFormBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");

    public PrecoConvenioFormBlazorTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        var gerente = new UsuarioSistema
        {
            Nome = "Gestão fictícia", Login = "gestao.precos", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(gerente);
        db.SaveChanges();
        new SessaoUsuario().Entrar(gerente);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    [Fact]
    public void D125_no_reajuste_o_complemento_usa_a_acupuntura_da_vigencia_editada()
    {
        int eletroId;
        using (var db = Banco())
        {
            // A acupuntura da Unimed: 106,33 até junho; 120,00 a partir de julho (a de hoje).
            db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m,
                VigenteDe = new DateOnly(2026, 1, 1), VigenteAte = new DateOnly(2026, 6, 30), CriadoPor = "teste" });
            db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Acupuntura, Valor = 120m,
                VigenteDe = new DateOnly(2026, 7, 1), CriadoPor = "teste" });
            var eletro = new PrecoConvenio { ConvenioCodigo = "UnimedPadrao", Tipo = TipoCodigo.Eletroacupuntura, Valor = 243.67m,
                VigenteDe = new DateOnly(2026, 3, 1), VigenteAte = new DateOnly(2026, 6, 30), CriadoPor = "teste" };
            db.PrecosConvenio.Add(eletro);
            db.SaveChanges();
            eletroId = eletro.Id;
        }

        using var ctx = Contexto();
        var form = ctx.RenderComponent<PrecoConvenioForm>(p => p.Add(x => x.PrecoId, eletroId));
        Esperar(() => form.Markup.Contains("COMPLEMENTO"));

        // A vigência editada (março a junho) tem a acupuntura de 106,33: 350,00 − 106,33 = 243,67.
        Assert.Contains("243,67", form.Markup);
        Assert.DoesNotContain("230,00", form.Markup);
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
