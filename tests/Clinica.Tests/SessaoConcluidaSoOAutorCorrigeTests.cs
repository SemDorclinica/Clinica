using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação 11/12/2026 — R1-B1, R6-B1, R6-B2 e R7-A1 do Clínico: a gerente reescreveu, pela
/// gestão, a evolução e a EVA de uma sessão que a médica tinha concluído no posto; o posto e o
/// PDF passaram a mostrar o texto novo sob o nome da médica, sem marca de correção. E duas abas
/// abertas na mesma sessão sobrescreviam uma à outra sem aviso.
/// </summary>
public class SessaoConcluidaSoOAutorCorrigeTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ProntuarioService _prontuario;

    public SessaoConcluidaSoOAutorCorrigeTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _prontuario = new ProntuarioService(_repo);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<(int Paciente, int Medica, int Enfermeira)> CenarioAsync()
    {
        var p = new Paciente { Nome = "Fictícia R1B1", Sexo = Sexo.Feminino };
        var medica = new Profissional { Nome = "Dra. Fictícia" };
        var enfermeira = new Profissional { Nome = "Enf. Fictícia" };
        _db.AddRange(p, medica, enfermeira);
        await _db.SaveChangesAsync();
        return (p.Id, medica.Id, enfermeira.Id);
    }

    /// <summary>A sessão da médica, escrita e com o horário já concluído.</summary>
    private async Task<Evolucao> SessaoConcluidaAsync(int paciente, int medica, bool concluida = true)
    {
        var ag = new Agendamento
        {
            PacienteId = paciente, ProfissionalId = medica, DataHora = DateTime.Today.AddHours(9),
            ModalidadePrevista = ModalidadeAtendimento.Consulta,
            Status = concluida ? StatusAgendamento.Realizado : StatusAgendamento.Agendado,
            FimAtendimentoEm = concluida ? DateTime.Today.AddHours(10) : null
        };
        _db.Add(ag);
        await _db.SaveChangesAsync();
        var e = await _prontuario.SalvarAsync(new Evolucao
        {
            PacienteId = paciente, ProfissionalId = medica, AgendamentoId = ag.Id,
            Data = DateOnly.FromDateTime(DateTime.Today), EvaAntes = 7, EvaDepois = 3,
            TextoEvolucao = "Texto original da médica."
        }, operador: "hml.medica");
        _db.ChangeTracker.Clear();
        return e;
    }

    private static Evolucao Copia(Evolucao e, int? profissionalId, string texto, int evaDepois) => new()
    {
        Id = e.Id, PacienteId = e.PacienteId, AgendamentoId = e.AgendamentoId, Data = e.Data,
        ProfissionalId = profissionalId, EvaAntes = e.EvaAntes, EvaDepois = evaDepois, TextoEvolucao = texto
    };

    [Fact]
    public async Task Gerente_sem_profissional_nao_reescreve_sessao_concluida_da_medica()
    {
        var (paciente, medica, _) = await CenarioAsync();
        var e = await SessaoConcluidaAsync(paciente, medica);

        var reescrever = () => _prontuario.SalvarAsync(
            Copia(e, profissionalId: null, "Reescrito pela gerente.", 0), operador: "hml.gerente");

        await reescrever.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*só quem a escreveu pode corrigi-la*");
        _db.ChangeTracker.Clear();
        var lida = await _prontuario.ObterAsync(e.Id);
        lida!.TextoEvolucao.Should().Be("Texto original da médica.");
        lida.EvaDepois.Should().Be(3);
    }

    [Fact]
    public async Task Outro_profissional_tambem_nao_reescreve_sessao_concluida()
    {
        var (paciente, medica, enfermeira) = await CenarioAsync();
        var e = await SessaoConcluidaAsync(paciente, medica);

        var reescrever = () => _prontuario.SalvarAsync(
            Copia(e, enfermeira, "Reescrito pela enfermeira.", 1), operador: "hml.enfermagem");

        await reescrever.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*só quem a escreveu pode corrigi-la*");
    }

    [Fact]
    public async Task Autora_corrige_e_a_correcao_fica_versionada_com_marca()
    {
        var (paciente, medica, _) = await CenarioAsync();
        var e = await SessaoConcluidaAsync(paciente, medica);

        await _prontuario.SalvarAsync(Copia(e, medica, "Texto corrigido pela médica.", 2),
            operador: "hml.medica", motivoDaCorrecao: "erro de digitação");
        _db.ChangeTracker.Clear();

        var versoes = await _prontuario.VersoesAsync(e.Id);
        versoes.Should().ContainSingle().Which.TextoEvolucao.Should().Be("Texto original da médica.");
        MarcaDeCorrecao.Texto(versoes).Should().StartWith("corrigida por hml.medica em ");
    }

    [Fact]
    public async Task Sessao_ainda_aberta_continua_editavel_por_quem_atende()
    {
        var (paciente, medica, enfermeira) = await CenarioAsync();
        var e = await SessaoConcluidaAsync(paciente, medica, concluida: false);

        var salvar = () => _prontuario.SalvarAsync(
            Copia(e, enfermeira, "Complemento durante a sessão.", 3), operador: "hml.enfermagem");

        await salvar.Should().NotThrowAsync("a trava é da sessão CONCLUÍDA, não da sessão em curso");
    }

    [Fact]
    public async Task Segunda_aba_com_leitura_velha_nao_sobrescreve()
    {
        var (paciente, medica, _) = await CenarioAsync();
        var e = await SessaoConcluidaAsync(paciente, medica, concluida: false);
        var lidaNaAbaA = ProntuarioService.UltimaAlteracao(e);

        // A aba B grava primeiro.
        var b = await _prontuario.SalvarAsync(Copia(e, medica, "Gravado pela aba B.", 2),
            operador: "hml.medica", alteradaEmLida: lidaNaAbaA);
        _db.ChangeTracker.Clear();

        // A aba A, aberta antes, tenta gravar por cima.
        var gravarA = () => _prontuario.SalvarAsync(Copia(e, medica, "Gravado pela aba A.", 1),
            operador: "hml.medica", alteradaEmLida: lidaNaAbaA);

        await gravarA.Should().ThrowAsync<InvalidOperationException>().WithMessage("*alterada em outra tela*");
        _db.ChangeTracker.Clear();
        (await _prontuario.ObterAsync(b.Id))!.TextoEvolucao.Should().Be("Gravado pela aba B.");
    }

    [Fact]
    public void Marca_de_correcao_diz_quem_quando_e_quantas()
    {
        MarcaDeCorrecao.Texto(0, "x", DateTime.Now).Should().BeNull();
        MarcaDeCorrecao.Texto(2, "hml.medica", new DateTime(2026, 12, 11, 8, 5, 0))
            .Should().Be("corrigida por hml.medica em 11/12/2026 08:05 (2 correções)");
        MarcaDeCorrecao.Texto(1, null, null).Should().Be("corrigida por operador não registrado");
    }
}
