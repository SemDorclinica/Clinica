using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108 (D76): nos formulários Marcar enviado, Registrar retorno e Registrar glosa, apagar a data
/// deixava o campo com 01/01/0001 (o @bind num DateOnly não anulável). O campo fica vazio e Salvar pede a data.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class DatasDosFormulariosDoFaturamentoBlazorTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly UsuarioSistema _gerente;
    private readonly int _loteId;
    private readonly int _codigoId;

    public DatasDosFormulariosDoFaturamentoBlazorTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
        _gerente = new UsuarioSistema
        {
            Nome = "Gestão fictícia", Login = "gestao.d76", Perfil = PerfilAcesso.Gerente,
            SenhaHash = "-", SenhaSalt = "-", Ativo = true, DeveTrocarSenha = false
        };
        db.Add(_gerente);
        var paciente = new Paciente { Nome = "Fictícia D76", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        db.Add(paciente);
        db.SaveChanges();
        new SessaoUsuario().Entrar(_gerente);

        // Uma guia baixada, num lote: o mínimo para os três formulários abrirem com o campo de data.
        var repo = new ClinicaRepositorio(db);
        var r = new AtendimentoService(repo).LancarAsync(paciente.Id, new DateOnly(2026, 7, 10), ModalidadeAtendimento.AcupunturaSimples)
            .GetAwaiter().GetResult();
        var codigo = r.Atendimento.Codigos.First();
        new FaturamentoService(repo).DarBaixaAsync(codigo.Id, new DateOnly(2026, 7, 11), "7601", "sec", null).GetAwaiter().GetResult();
        _codigoId = codigo.Id;
        _loteId = new LoteTissService(repo, new ParametrosService(repo))
            .CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null).GetAwaiter().GetResult()!.Id;
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _conexao.Dispose();
    }

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    [Theory]
    [InlineData("envio", "Marcar enviado", "Informe a data do envio")]
    [InlineData("retorno", "Registrar retorno", "Informe a data do retorno")]
    [InlineData("glosa", "Registrar glosa", "Informe a data da glosa")]
    public async Task D76_apagar_a_data_deixa_o_campo_vazio_e_salvar_pede_a_data(string formulario, string botao, string pedido)
    {
        if (formulario == "retorno")
        {
            using var db = Banco();
            var lote = db.LotesTiss.Single(l => l.Id == _loteId);
            lote.Status = StatusLoteTiss.Enviado;
            lote.DataEnvio = DateOnly.FromDateTime(DateTime.Today);
            db.SaveChanges();
        }
        using var ctx = Contexto();
        IRenderedFragment form = formulario switch
        {
            "envio" => ctx.RenderComponent<EnvioLoteForm>(p => p.Add(x => x.LoteId, _loteId).Add(x => x.NumeroLote, 1)),
            "retorno" => ctx.RenderComponent<RetornoLoteForm>(p => p.Add(x => x.LoteId, _loteId).Add(x => x.NumeroLote, 1)),
            _ => ctx.RenderComponent<GlosaForm>(p => p.Add(x => x.CodigoId, _codigoId).Add(x => x.Descricao, "Guia 7601"))
        };
        Esperar(() => form.FindAll("input[type=date]").Count == 1);

        // Achar e disparar juntos: um redesenho entre os dois troca o id do evento.
        await form.InvokeAsync(() => form.Find("input[type=date]").Change(""));
        Esperar(() => form.Find("input[type=date]").GetAttribute("value") is null or "");
        Assert.DoesNotContain("0001-01-01", form.Markup);

        await form.InvokeAsync(() => form.FindAll(".modal-rodape button").Last(b => b.TextContent.Contains(botao)).Click());
        Esperar(() => form.Markup.Contains(pedido));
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
