using Bunit;
using Clinica.Application;
using Clinica.Application.Formatacao;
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
/// Homologação do PR 108 (D140), Recepção › Pagamentos e Receber pagamento: a recusa ficava na tela depois de
/// corrigir a data, a situação "A receber" era lida duas vezes (selo e linha de baixo) e a parcela 2/2 saía
/// acima da 1/2.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PagamentosDoBalcaoBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly int _pacienteId;
    private readonly int _parcela1;
    private readonly int _parcela2;

    public PagamentosDoBalcaoBlazorTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        var gerente = new UsuarioSistema
        {
            Nome = "Gestão fictícia", Login = "gestao.d140", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(gerente);
        var paciente = new Paciente { Nome = "Fictícia D140", Sexo = Sexo.Feminino };
        db.Add(paciente);
        db.SaveChanges();
        new SessaoUsuario().Entrar(gerente);
        _pacienteId = paciente.Id;

        // As duas parcelas de uma venda: a MESMA data de lançamento, gravadas na ordem 1/2 e 2/2.
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var p1 = new LancamentoFinanceiro { Descricao = "Pacote fictício — parcela 1/2", Tipo = TipoLancamento.Entrada,
            Status = StatusLancamento.Previsto, Valor = 100m, Data = hoje, DataVencimento = hoje, PacienteId = paciente.Id };
        db.Add(p1);
        db.SaveChanges();
        var p2 = new LancamentoFinanceiro { Descricao = "Pacote fictício — parcela 2/2", Tipo = TipoLancamento.Entrada,
            Status = StatusLancamento.Previsto, Valor = 100m, Data = hoje, DataVencimento = hoje.AddMonths(1), PacienteId = paciente.Id };
        db.Add(p2);
        db.SaveChanges();
        _parcela1 = p1.Id;
        _parcela2 = p2.Id;
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    [Fact]
    public async Task D140_a_recusa_some_ao_corrigir_a_situacao_e_lida_uma_vez_e_as_parcelas_ficam_em_ordem()
    {
        // As parcelas da mesma venda saem na ordem do vencimento.
        using (var db = Banco())
        {
            var lista = await new ClinicaRepositorio(db).CobrancasDoPacienteAsync(_pacienteId);
            Assert.Equal([_parcela1, _parcela2], lista.Select(l => l.Id).ToArray());
        }

        // A linha de baixo só aparece quando diz algo a mais que o selo.
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        Assert.Null(PagamentosNaTela.DetalheDaSituacao(new LancamentoFinanceiro { Status = StatusLancamento.Previsto, DataVencimento = hoje }, hoje));
        Assert.Null(PagamentosNaTela.DetalheDaSituacao(new LancamentoFinanceiro { Status = StatusLancamento.Previsto, DataVencimento = hoje.AddDays(-3) }, hoje));
        Assert.StartsWith("Recebido em ", PagamentosNaTela.DetalheDaSituacao(
            new LancamentoFinanceiro { Status = StatusLancamento.Realizado, DataPagamento = hoje, FormaPagamento = FormaPagamento.Pix }, hoje));

        // Recusado, a frase vai embora quando a pessoa mexe no campo.
        using var ctx = Contexto();
        var form = ctx.RenderComponent<ReceberPagamentoForm>(p => p.Add(x => x.PacienteId, _pacienteId).Add(x => x.LancamentoId, _parcela1));
        Esperar(() => form.FindAll("input[type=date]").Count >= 1);
        form.FindAll(".modal-rodape button").Last(b => b.TextContent.Contains("Confirmar recebimento")).Click();
        Esperar(() => form.Markup.Contains("Informe a forma de pagamento."));
        form.FindAll("input[type=date]")[0].Change(hoje.AddDays(-1).ToString("yyyy-MM-dd"));
        Esperar(() => !form.Markup.Contains("Informe a forma de pagamento."));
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
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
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

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho, IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
