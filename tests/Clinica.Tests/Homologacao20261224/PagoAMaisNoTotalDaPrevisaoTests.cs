using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Tests.Homologacao20261222;
using Clinica.Tests.Homologacao20261223;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261224;

/// <summary>
/// D288 (homologação do PR 112): em Previsão e recebimento, a coluna Diferença mostra -R$ 5,00 no convênio que pagou a mais,
/// e o Total não abate esse valor dos outros (D112): somando a coluna, a conta não fechava com o Total e nada explicava.
/// O Total continua o mesmo e diz embaixo quanto foi pago além do previsto, com a frase do cartão.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PagoAMaisNoTotalDaPrevisaoTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly TestContext _ctx = new();

    public PagoAMaisNoTotalDaPrevisaoTests()
    {
        System.Globalization.CultureInfo.CurrentCulture = new("pt-BR");
        System.Globalization.CultureInfo.CurrentUICulture = new("pt-BR");
        _conexao.Open();
        using (var db = Db()) db.Database.EnsureCreated();
        new SessaoUsuario().Entrar(new UsuarioSistema
            { Nome = "Direção (teste)", Login = "direcao", Perfil = PerfilAcesso.Gerente, SenhaHash = "-", SenhaSalt = "-", Ativo = true });

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d => d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>)
                     || d.ServiceType == typeof(DbContextOptions) || d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(new HostDoNavegador());
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
        _conexao.Dispose();
    }

    [Theory]
    [InlineData(105, true)]
    [InlineData(100, false)]
    [InlineData(60, false)]
    public async Task O_total_diz_o_pago_a_mais_so_quando_ha_e_a_conta_nao_muda(int pagoPelaAmil, bool aParte)
    {
        await Sessao("Amil", Convenio.Amil, 100m);
        await Sessao("Petrobras", Convenio.Petrobras, 200m);
        using (var db = Db())
        {
            db.Add(new LancamentoFinanceiro
            {
                Descricao = "Pagamento do convênio", Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = pagoPelaAmil,
                Data = new DateOnly(Hoje.Year, Hoje.Month, 1), DataPagamento = Hoje, ConvenioCodigo = "Amil"
            });
            await db.SaveChangesAsync();
        }

        var tela = _ctx.RenderComponent<PrevisaoPorConvenioEFaixa>();
        tela.WaitForAssertion(() => tela.FindAll("tfoot").Should().ContainSingle(), Prazo);

        var total = tela.Find("tfoot td[data-rotulo=Diferença]");
        var frase = $"{Formato.Dinheiro(5m)} pago além do previsto, à parte";
        var falta = Formato.Dinheiro(200m + Math.Max(0, 100 - pagoPelaAmil));
        total.FirstChild!.TextContent.Trim().Should().Be(falta, "o que a Amil pagou a mais não abate o que falta da Petrobras");
        string[] notas = aParte ? [frase] : [];
        total.QuerySelectorAll(".secundario").Select(e => e.TextContent).Should().Equal(notas);

        var cartao = tela.FindComponents<Kpi>().Single(k => k.Instance.Rotulo == "Diferença").Instance;
        cartao.Valor.Should().Be(falta);
        cartao.Nota.Should().Be(aParte ? $"ainda a receber · {frase}" : "ainda a receber");
    }

    /// <summary>Com a largura da frase na conta da coluna, a 1024 px o selo e o atalho de todas as linhas quebravam.</summary>
    [Fact]
    public void A_frase_nao_alarga_a_coluna_na_tabela_larga()
        => ClassesSoCompactoTests.Css("telas/previsao-convenio.css").Should()
            .Contain("> tfoot td.numero .secundario{display:flex;justify-content:flex-end;contain:inline-size;white-space:nowrap}");

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    /// <summary>Uma sessão de hoje no convênio, com o preço pedido na tabela dele.</summary>
    private async Task Sessao(string codigo, Convenio convenio, decimal preco)
    {
        using var db = Db();
        var repo = new ClinicaRepositorio(db);
        var paciente = new Paciente { Nome = $"Paciente {codigo} (teste)", Convenio = convenio, ConvenioCodigo = codigo };
        await repo.AdicionarPacienteAsync(paciente);
        await repo.SalvarAsync();
        var lancado = await new AtendimentoService(repo).LancarAsync(paciente.Id, Hoje, ModalidadeAtendimento.AcupunturaSimples);
        foreach (var c in lancado.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
        // O código que sobra muda de convênio para convênio: o preço é o do código que a sessão gerou.
        db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = codigo, Tipo = lancado.Atendimento.Codigos.First().Tipo, Valor = preco });
        await repo.SalvarAsync();
    }
}
