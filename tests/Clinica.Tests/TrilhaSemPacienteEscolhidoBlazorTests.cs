using Bunit;
using Clinica.Application.Abstracoes;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PreviaBlazor;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// G9-A1 / G1-A5 (rodada 2, reteste de leigo na HML, dez/2026): na Auditoria, um nome DIGITADO e não
/// escolhido não pode consultar a trilha de todos — a tela diz "Escolha o paciente". No reteste isso falhou
/// 2 vezes em ~50, sempre com a HML lenta: a pessoa digitava e clicava Consultar enquanto a carga inicial
/// ainda lia. Aqui o banco é LENTO de propósito (como a HML carregada), e a pessoa age no meio da carga.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class TrilhaSemPacienteEscolhidoBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly TestContext _ctx = new();

    public TrilhaSemPacienteEscolhidoBlazorTests(BancoDasTelas banco)
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(banco.Conexao).AddInterceptors(new LentidaoDeRede()));
        CrmDeMentira.Registrar(_ctx.Services);
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
    }

    private IRenderedComponent<Raiz> Renderizar()
        => _ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, typeof(Clinica.Ui.Blazor.Telas.TrilhaDeAuditoria)));

    private static void Digitar(IRenderedComponent<Raiz> tela, string texto)
        => tela.WaitForAssertion(() => tela.Find(".aud-seletor input").Input(texto), Prazo);

    private static void Consultar(IRenderedComponent<Raiz> tela)
        => tela.WaitForAssertion(() => tela.FindAll("button").First(b => b.TextContent.Trim() == "Consultar").Click(), Prazo);

    /// <summary>Espera o HTML parar de mudar (a carga inicial que ainda estava no ar termina aqui).</summary>
    private static void Assentar(IRenderedComponent<Raiz> tela)
    {
        var prazo = DateTime.UtcNow + Prazo;
        var anterior = string.Empty;
        var estavel = 0;
        while (DateTime.UtcNow < prazo)
        {
            Thread.Sleep(50);
            var agora = tela.Markup;
            estavel = agora == anterior ? estavel + 1 : 0;
            anterior = agora;
            if (estavel >= 6) return;
        }
    }

    private static void ExigirOAvisoSemALista(IRenderedComponent<Raiz> tela)
    {
        tela.Markup.Should().Contain("Escolha o paciente na lista antes de consultar");
        tela.FindAll(".aud-resumo").Should().BeEmpty("a lista de TODOS, com um nome no campo, seria lida como a daquela pessoa");
    }

    [Fact]
    public void Digitar_e_consultar_durante_a_carga_inicial_avisa_e_nao_mostra_a_lista_de_todos()
    {
        var tela = Renderizar();
        Digitar(tela, "Paciente");
        Consultar(tela);
        Assentar(tela);
        ExigirOAvisoSemALista(tela);
    }

    [Fact]
    public void Digitar_durante_a_carga_e_consultar_depois_avisa_e_nao_mostra_a_lista_de_todos()
    {
        var tela = Renderizar();
        Digitar(tela, "Paciente");
        Assentar(tela);
        Consultar(tela);
        Assentar(tela);
        ExigirOAvisoSemALista(tela);
    }

    [Fact]
    public void Digitar_depois_da_carga_e_consultar_avisa_e_tira_a_lista_que_estava_na_tela()
    {
        var tela = Renderizar();
        Assentar(tela);
        Digitar(tela, "Paciente");
        Consultar(tela);
        Assentar(tela);
        ExigirOAvisoSemALista(tela);
    }

    /// <summary>Cada consulta espera 30 ms: as leituras cedem a vez, como na HML carregada.</summary>
    private sealed class LentidaoDeRede : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>>
            ReaderExecutingAsync(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await Task.Delay(30, cancellationToken);
            return result;
        }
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
