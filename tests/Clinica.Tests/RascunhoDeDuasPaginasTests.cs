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
/// DUAS PÁGINAS DA MESMA SESSÃO, UM RASCUNHO (D155, CI de 23/12/2026). O Voltar do navegador ou a queda deixam a
/// página velha viva no servidor por alguns minutos, com o relógio do rascunho andando. Ela guardava o texto pela
/// metade por cima do inteiro que a página nova já tinha recuperado e guardado — e quem fechasse o navegador ali
/// reabria com o texto cortado. Vale o que foi ESCRITO por último, não o que gravou por último.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class RascunhoDeDuasPaginasTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private const string Metade = "Paciente fictício refere melhora";
    private const string Inteiro = Metade + " da dor lombar depois da terceira sessão.";

    private readonly BancoDasTelas _banco;
    private readonly ServiceProvider _servicos;

    public RascunhoDeDuasPaginasTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.GerenteVinculadoAProfissional());
        var s = new ServiceCollection();
        s.AddClinica("Host=teste;Database=teste");
        foreach (var d in s.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            s.Remove(d);
        s.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(banco.Conexao));
        _servicos = s.BuildServiceProvider();
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _servicos.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // aberto pela busca: a sessão é quem escreve + o dia
    public async Task A_pagina_velha_nao_guarda_a_metade_por_cima_do_inteiro(bool comHorario)
    {
        var sessao = Sessao(comHorario);
        var velha = await AbrirAsync(sessao);
        Escrever(velha, Metade); // o navegador voltou antes de o relógio guardar

        var nova = await AbrirAsync(sessao);
        Escrever(nova, Inteiro); // a cópia local da aba devolveu o texto inteiro
        await nova.ConferirRascunhoAsync(forcar: true);

        await velha.ConferirRascunhoAsync(forcar: true);
        await velha.ConferirRascunhoAsync(forcar: true); // o descarte da página velha tenta de novo

        Assert.Equal(Inteiro, TextoGuardado(sessao));
        Assert.Equal(Inteiro, (await AbrirAsync(sessao)).Rascunho.TextoEvolucao);
    }

    [Fact]
    public async Task Depois_do_Salvar_a_pagina_velha_nao_abre_um_rascunho_com_o_texto_antigo()
    {
        var sessao = Sessao(comHorario: false);
        var velha = await AbrirAsync(sessao);
        Escrever(velha, Metade);

        var nova = await AbrirAsync(sessao);
        Escrever(nova, Inteiro);
        Assert.True(await nova.TentarSalvarAsync(), nova.Mensagem);

        await velha.ConferirRascunhoAsync(forcar: true);

        Assert.Null(TextoGuardado(sessao));
    }

    [Fact]
    public async Task Quem_volta_a_escrever_na_outra_pagina_continua_guardando()
    {
        var sessao = Sessao(comHorario: true);
        var primeira = await AbrirAsync(sessao);
        Escrever(primeira, Metade);
        var segunda = await AbrirAsync(sessao);
        Escrever(segunda, Inteiro);
        await segunda.ConferirRascunhoAsync(forcar: true);
        await primeira.ConferirRascunhoAsync(forcar: true);

        Escrever(primeira, Metade + ", sem queixa nova.");
        await primeira.ConferirRascunhoAsync(forcar: true);
        Assert.Equal(Metade + ", sem queixa nova.", TextoGuardado(sessao));

        // Um campo sem aviso próprio (a dor) também conta como escrita nova, na conferência que o vê.
        segunda.Rascunho.EvaAntes = 7;
        await segunda.ConferirRascunhoAsync(forcar: true);
        Assert.Equal(Inteiro, TextoGuardado(sessao));
    }

    [Fact]
    public async Task A_mesma_pagina_guarda_quantas_vezes_escrever()
    {
        var sessao = Sessao(comHorario: true);
        var folha = await AbrirAsync(sessao);
        foreach (var texto in new[] { "Um", "Um dois", "Um", "Um dois três" })
        {
            Escrever(folha, texto);
            await folha.ConferirRascunhoAsync(forcar: true);
            Assert.Equal(texto, TextoGuardado(sessao));
        }
    }

    // ==================== Apoio ====================

    private static void Escrever(FolhaDoAtendimento folha, string texto)
    {
        folha.Rascunho.TextoEvolucao = texto;
        folha.TextoEscrito(); // o que o editor avisa a cada mudança
    }

    private async Task<FolhaDoAtendimento> AbrirAsync(ContextoDoPaciente sessao)
    {
        var folha = new FolhaDoAtendimento(_servicos.GetRequiredService<IServiceScopeFactory>(), sessao);
        await folha.CarregarAsync();
        Assert.True(folha.Carregada, folha.Mensagem);
        return folha;
    }

    private string? TextoGuardado(ContextoDoPaciente sessao)
    {
        using var db = Db();
        var conteudo = db.RascunhosEvolucao.AsNoTracking()
            .Where(r => r.PacienteId == sessao.PacienteId && r.EncerradoEm == null)
            .Select(r => r.Conteudo).SingleOrDefault();
        return conteudo is null ? null : ConteudoDoRascunho.Ler(conteudo)!.TextoEvolucao;
    }

    /// <summary>Um paciente PRÓPRIO do teste (fictício), com ou sem horário hoje.</summary>
    private ContextoDoPaciente Sessao(bool comHorario)
    {
        var marca = Guid.NewGuid().ToString("N")[..10];
        using var db = Db();
        var paciente = new Paciente { Nome = $"Teste Duas Paginas {marca}", ConvenioCodigo = "Particular" };
        db.Add(paciente);
        db.SaveChanges();
        if (!comHorario) return new(paciente.Id, paciente.Nome, null, null, null, 1);
        var ag = new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = SessaoUsuario.Atual.ProfissionalId!.Value,
            DataHora = DateTime.Today.AddHours(11), ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
            ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples), Status = StatusAgendamento.Agendado,
            DuracaoMinutos = 30, CriadoPor = "teste", CriadoEm = DateTime.Today
        };
        db.Add(ag);
        db.SaveChanges();
        return new(paciente.Id, paciente.Nome, ag.Id, null, DateOnly.FromDateTime(ag.DataHora), 1);
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
}
