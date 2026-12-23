using Bunit;
using Clinica.Application;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Tests.Homologacao20261222;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D266 (homologação do PR 112): no pagamento parcial, a data do que falta é exigida, mas o campo não tinha o asterisco e, em
/// Contas, chamava-se "O resto vence em" enquanto o aviso pedia o "novo vencimento do saldo". As duas janelas usam o mesmo
/// nome do aviso e a marca de obrigatório.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class VencimentoDoSaldoObrigatorioTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public VencimentoDoSaldoObrigatorioTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task O_vencimento_do_saldo_tem_o_nome_do_aviso_e_a_marca_de_obrigatorio(bool emContas)
    {
        using var ctx = Contexto();
        int paciente, lancamento;
        using (var escopo = ctx.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            var p = new Paciente { Nome = "Fictícia D266 " + emContas, Sexo = Sexo.Feminino };
            db.Add(p);
            await db.SaveChangesAsync();
            var hoje = DateOnly.FromDateTime(DateTime.Today);
            var l = new LancamentoFinanceiro { Descricao = "Sessão fictícia", Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Previsto,
                Valor = 100m, Data = hoje, DataVencimento = hoje, PacienteId = p.Id };
            db.Add(l);
            await db.SaveChangesAsync();
            (paciente, lancamento) = (p.Id, l.Id);
        }

        IRenderedFragment tela = emContas
            ? ctx.RenderComponent<RecebimentoForm>(p => p.Add(x => x.LancamentoId, lancamento))
            : ctx.RenderComponent<ReceberPagamentoForm>(p => p.Add(x => x.PacienteId, paciente).Add(x => x.LancamentoId, lancamento));
        tela.WaitForAssertion(() => tela.FindAll("input[inputmode=decimal]").Should().NotBeEmpty(), Prazo);
        tela.Markup.Should().NotContain("Novo vencimento do saldo", "o valor inteiro não deixa saldo");

        await tela.Find("input[inputmode=decimal]").InputAsync(new ChangeEventArgs { Value = "40,00" });
        tela.WaitForAssertion(() =>
        {
            var rotulo = tela.FindAll(".campo-rotulo").Should().ContainSingle(r => r.TextContent.Contains("Novo vencimento do saldo")).Subject;
            rotulo.QuerySelector(".obrigatorio").Should().NotBeNull();
        }, Prazo);
        tela.Markup.Should().NotContain("O resto vence em");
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
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        return ctx;
    }
}
