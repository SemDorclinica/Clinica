using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// D223 (homologação de 21/12/2026): o clique duplo em Registrar conta gravava uma conta só, porque a chave de
/// idempotência segura, mas avisava duas vezes "Conta a pagar registrada.". O segundo clique já estava na fila quando o
/// formulário se soltava. Agora ele segue ocupado até quem abriu fechar, e o ato é anunciado uma vez.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ContaNovaCliqueDuploTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private readonly BancoDasTelas _banco;
    private readonly TestContext _ctx = new();

    public ContaNovaCliqueDuploTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        _ctx.Services.AddTelasBlazor();
    }

    public void Dispose()
    {
        _ctx.Dispose();
        new SessaoUsuario().Entrar(new UsuarioSistema());
    }

    [Fact]
    public async Task O_segundo_clique_nao_anuncia_a_mesma_conta_outra_vez()
    {
        var avisos = 0;
        var form = Preenchido("TESTE duplo clique", "12,34", () => avisos++);

        await Registrar(form).ClickAsync(new());
        form.WaitForAssertion(() => avisos.Should().Be(1), TimeSpan.FromSeconds(10));
        await Registrar(form).ClickAsync(new());

        avisos.Should().Be(1);
        Contas("TESTE duplo clique").Should().Be(1);
    }

    [Fact]
    public async Task Depois_de_uma_recusa_o_formulario_continua_aceitando_o_clique()
    {
        var avisos = 0;
        var form = Preenchido("TESTE recusa", "", () => avisos++);

        await Registrar(form).ClickAsync(new());
        form.Markup.Should().Contain("Informe o valor da conta");
        avisos.Should().Be(0);

        await form.Find("input.campo.valor").InputAsync(new ChangeEventArgs { Value = "20,00" });
        await Registrar(form).ClickAsync(new());
        form.WaitForAssertion(() => avisos.Should().Be(1), TimeSpan.FromSeconds(10));
        Contas("TESTE recusa").Should().Be(1);
    }

    private IRenderedComponent<ContaForm> Preenchido(string descricao, string valor, Action aoConcluir)
    {
        var form = _ctx.RenderComponent<ContaForm>(p => p
            .Add(f => f.ComecaComoSaida, true)
            .Add(f => f.AoConcluir, (bool _) => aoConcluir()));
        form.Find("input.campo[maxlength='200']").Input(descricao);
        form.Find("input.campo.valor").Input(valor);
        return form;
    }

    private static AngleSharp.Dom.IElement Registrar(IRenderedComponent<ContaForm> form)
        => form.Find(".modal-rodape .botao.primario");

    private int Contas(string descricao)
    {
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
        return db.Lancamentos.Count(l => l.Descricao == descricao);
    }
}
