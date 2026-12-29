using Bunit;
using Clinica.Application;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108 (D176, F7.2): em Consultar guias, "17/12" no De sumia sem aviso e a lista ia de 35 a 245
/// guias. A data sem o ano vale no ano de hoje; o que não é data fica na caixa, com o aviso abaixo dela, e a lista
/// não muda. Dados fictícios.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class DataSemAnoNaConsultaDeGuiasTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");

    public DataSemAnoNaConsultaDeGuiasTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        var gerente = new UsuarioSistema
        {
            Nome = "Gestão fictícia", Login = "gestao.d176", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(gerente);
        var antiga = new Paciente { Nome = "Fictícia Antiga D176", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        var recente = new Paciente { Nome = "Fictícia Recente D176", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        db.AddRange(antiga, recente);
        db.SaveChanges();
        new SessaoUsuario().Entrar(gerente);
        var atendimentos = new AtendimentoService(new ClinicaRepositorio(db));
        atendimentos.LancarAsync(antiga.Id, Hoje.AddYears(-1), ModalidadeAtendimento.AcupunturaSimples).GetAwaiter().GetResult();
        atendimentos.LancarAsync(recente.Id, Hoje, ModalidadeAtendimento.AcupunturaSimples).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    [Theory]
    [InlineData("17/12", 12, 17)]
    [InlineData("1/2", 2, 1)]
    [InlineData("1712", 12, 17)]
    [InlineData("17/12/2025", 12, 17, 2025)]
    [InlineData("17122025", 12, 17, 2025)]
    [InlineData("17/12/25", 12, 17, 2025)]
    public void A_data_do_filtro_aceita_o_dia_e_o_mes_sem_o_ano(string texto, int mes, int dia, int? ano = null)
    {
        var hoje = new DateOnly(2026, 12, 19);
        var (data, erro) = ConsultaDeGuiasNaTela.LerDataDoFiltro(texto, hoje);
        Assert.Null(erro);
        Assert.Equal(new DateOnly(ano ?? 2026, mes, dia), data);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("32/12")]
    [InlineData("17/13")]
    [InlineData("17/12/2")]
    public void O_que_nao_e_data_volta_com_o_aviso_e_nao_como_sem_data(string texto)
    {
        var (data, erro) = ConsultaDeGuiasNaTela.LerDataDoFiltro(texto, new DateOnly(2026, 12, 19));
        Assert.Null(data);
        Assert.Equal(ConsultaDeGuiasNaTela.DataNaoEntendida, erro);
    }

    [Fact]
    public void Em_branco_tira_o_filtro_sem_aviso()
        => Assert.Equal((null, null), ConsultaDeGuiasNaTela.LerDataDoFiltro("  ", new DateOnly(2026, 12, 19)));

    [Fact]
    public void Na_tela_a_data_sem_ano_filtra_e_fica_como_foi_escrita_e_a_invalida_avisa_sem_mudar_a_lista()
    {
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<ConsultaDeGuias>();
        Esperar(() => tela.Markup.Contains("Fictícia Antiga D176") && tela.Markup.Contains("Fictícia Recente D176"));
        var semAno = Hoje.ToString("dd/MM");

        De(tela).Change(semAno);
        Esperar(() => !tela.Markup.Contains("Fictícia Antiga D176"));
        Assert.Contains("Fictícia Recente D176", tela.Markup);
        Assert.Equal(semAno, De(tela).GetAttribute("value"));
        Assert.Contains($"Vale {Hoje:dd/MM/yyyy}.", tela.Markup);

        De(tela).Change("17/13");
        Esperar(() => tela.Markup.Contains(ConsultaDeGuiasNaTela.DataNaoEntendida));
        Assert.Equal("17/13", De(tela).GetAttribute("value"));
        Assert.Contains("Fictícia Recente D176", tela.Markup);
        Assert.DoesNotContain("Fictícia Antiga D176", tela.Markup); // o filtro anterior continua valendo
    }

    private static AngleSharp.Dom.IElement De(IRenderedFragment tela)
        => tela.Find("input[aria-label='Atendimento a partir de (dia/mês/ano)']");

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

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
