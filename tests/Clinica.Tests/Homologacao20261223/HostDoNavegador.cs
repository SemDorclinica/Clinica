using System.Text;
using Bunit;
using Clinica.Application;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>Um arquivo que a tela mandou gravar: na web, "download:&lt;nome&gt;"; no aplicativo, o caminho.</summary>
internal sealed record ArquivoGravado(string Caminho, byte[] Conteudo)
{
    public string Texto => Encoding.UTF8.GetString(Conteudo);
}

/// <summary>
/// O hospedeiro da web em miniatura: salvar é baixar, e pasta não existe. Com <see cref="NoNavegador"/> falso ele faz o
/// papel do aplicativo, que pergunta a <see cref="Pasta"/> (nula = a pessoa desistiu da janela).
/// </summary>
internal sealed class HostDoNavegador : IHostDaTela
{
    public bool NoNavegador { get; init; } = true;
    public string? Pasta { get; init; }
    public string? FalhaAoGravar { get; init; }
    /// <summary>Segura a resposta do download, para o teste clicar no meio dele.</summary>
    public Task Segurar { get; init; } = Task.CompletedTask;
    public int PastasPedidas { get; private set; }
    public List<ArquivoGravado> Baixados { get; } = [];

    public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
    public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
    public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
    public Task<bool> CopiarAsync(string t) => Task.FromResult(true);
    public Task<bool> NavegarAsync(string c) => Task.FromResult(false);
    public Task<bool> AbrirEnderecoAsync(string u) => Task.FromResult(false);
    public Task<bool> AbrirFichaDoPacienteAsync(int p) => Task.FromResult(false);
    public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e)
        => Task.FromResult<string?>("download:" + (n.EndsWith(e, StringComparison.OrdinalIgnoreCase) ? n : n + e));
    public Task<string?> PerguntarPastaAsync(string t) { PastasPedidas++; return Task.FromResult(Pasta); }

    public async Task<string?> GravarArquivoAsync(string caminho, byte[] conteudo)
    {
        if (FalhaAoGravar is null) Baixados.Add(new(caminho, conteudo));
        await Segurar;
        return FalhaAoGravar;
    }

    /// <summary>A tela de verdade sobre o banco do teste, com o hospedeiro dado.</summary>
    public static TestContext Contexto(BancoDasTelas banco, IHostDaTela host)
    {
        var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton(host);
        return ctx;
    }
}
