using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes.SecoesDoPaciente;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O TEXTO ESCRITO ENQUANTO A SESSÃO SALVA NÃO SOME (dez/2026). O Salvar da folha grava, encerra o
/// rascunho, conclui o horário e RELÊ tudo; cada um desses passos espera o banco, e nesse tempo o
/// médico continua digitando. A releitura trocava a folha pelo que acabara de ser gravado: o que foi
/// escrito depois do clique sumia da tela, e o Salvar seguinte gravava o texto antigo.
///
/// O "digitar no meio" é determinístico: o rascunho automático é encerrado logo depois da gravação
/// e ANTES da releitura — o mesmo intervalo em que a pessoa digita —, e é ali que o teste escreve.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class FolhaEscritaDuranteOSalvarTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private readonly BancoDasTelas _banco;
    private readonly ServiceProvider _servicos;
    private Action? _aoEncerrarRascunho;

    public FolhaEscritaDuranteOSalvarTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.GerenteVinculadoAProfissional()); // R1-A17: evolução é de profissional
        var s = new ServiceCollection();
        s.AddClinica("Host=teste;Database=teste");
        foreach (var d in s.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext) ||
                     d.ServiceType == typeof(IRascunhosDaSessao)).ToList())
            s.Remove(d);
        s.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(banco.Conexao));
        s.AddScoped<IRascunhosDaSessao>(p => new RascunhosQueDeixamDigitar(
            new RascunhosDaSessao(p.GetRequiredService<ClinicaDbContext>()), () => _aoEncerrarRascunho?.Invoke()));
        _servicos = s.BuildServiceProvider();
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _servicos.Dispose();
    }

    [Fact]
    public async Task O_que_foi_escrito_durante_o_salvar_continua_na_folha_e_o_proximo_salvar_grava()
    {
        var folha = await FolhaAbertaAsync();
        folha.Rascunho.TextoEvolucao = "Primeira versão.";
        // O médico clicou em Salvar e continuou escrevendo enquanto a gravação corria.
        _aoEncerrarRascunho = () => folha.Rascunho.TextoEvolucao = "Primeira versão. Paciente relata melhora.";

        Assert.True(await folha.TentarSalvarAsync());

        Assert.Equal("Primeira versão. Paciente relata melhora.", folha.Rascunho.TextoEvolucao);
        Assert.True(folha.EscritoDuranteOSalvar);
        Assert.Contains(FolhaDoAtendimento.FraseEscritoDuranteOSalvar, folha.Mensagem);
        var id = folha.EvolucaoId;
        using (var db = Db())
            Assert.Equal("Primeira versão.", db.Evolucoes.Single(e => e.Id == id).TextoEvolucao);

        // O texto novo não está no prontuário, mas o rascunho automático o vê e o guarda.
        await folha.ConferirRascunhoAsync(forcar: true);
        Assert.NotNull(folha.RascunhoGuardadoEm);

        // E o próximo Salvar corrige a MESMA evolução com o texto inteiro.
        _aoEncerrarRascunho = null;
        Assert.True(await folha.TentarSalvarAsync());
        Assert.Equal(id, folha.EvolucaoId);
        Assert.False(folha.EscritoDuranteOSalvar);
        using (var db = Db())
        {
            Assert.Equal("Primeira versão. Paciente relata melhora.", db.Evolucoes.Single(e => e.Id == id).TextoEvolucao);
            Assert.Equal(1, db.Evolucoes.Count(e => e.PacienteId == folha.Contexto.PacienteId && e.CanceladaEm == null));
        }
    }

    [Fact]
    public async Task Sem_escrever_durante_o_salvar_a_folha_mostra_o_gravado_e_nao_avisa_nada()
    {
        var folha = await FolhaAbertaAsync();
        folha.Rascunho.TextoEvolucao = "Sessão sem pressa.";

        Assert.True(await folha.TentarSalvarAsync());

        Assert.Equal("Sessão sem pressa.", folha.Rascunho.TextoEvolucao);
        Assert.False(folha.EscritoDuranteOSalvar);
        Assert.DoesNotContain(FolhaDoAtendimento.FraseEscritoDuranteOSalvar, folha.Mensagem ?? string.Empty);
        Assert.Null(folha.RascunhoGuardadoEm);
    }

    /// <summary>Paciente aberto pela busca (sem horário), PRÓPRIO do teste, com a folha já carregada.</summary>
    private async Task<FolhaDoAtendimento> FolhaAbertaAsync()
    {
        var marca = Guid.NewGuid().ToString("N")[..10];
        Paciente paciente;
        using (var db = Db())
        {
            paciente = new Paciente { Nome = $"Yolanda Digitando {marca}", ConvenioCodigo = "Particular" };
            db.Add(paciente);
            db.SaveChanges();
        }
        var folha = new FolhaDoAtendimento(_servicos.GetRequiredService<IServiceScopeFactory>(),
            new ContextoDoPaciente(paciente.Id, paciente.Nome, null, null, null, 1));
        await folha.CarregarAsync();
        Assert.True(folha.Carregada, folha.Mensagem);
        return folha;
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    /// <summary>O rascunho de verdade, que deixa o teste "digitar" no instante em que o Salvar o encerra.</summary>
    private sealed class RascunhosQueDeixamDigitar(IRascunhosDaSessao real, Action aoEncerrar) : IRascunhosDaSessao
    {
        public Task<DateTime?> GuardarAsync(ChaveDoRascunho chave, string conteudo, int? evolucaoId, string? operador,
            EscritaDaFolha? escrita = null, CancellationToken ct = default)
            => real.GuardarAsync(chave, conteudo, evolucaoId, operador, escrita, ct);

        public Task<RascunhoAberto?> AbertoAsync(ChaveDoRascunho chave, CancellationToken ct = default)
            => real.AbertoAsync(chave, ct);

        public async Task EncerrarAsync(ChaveDoRascunho chave, int evolucaoId, EscritaDaFolha? escrita = null, CancellationToken ct = default)
        {
            await real.EncerrarAsync(chave, evolucaoId, escrita, ct);
            aoEncerrar();
        }
    }
}
