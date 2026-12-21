using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D175 (F10.12): o relatório de evolução e a anamnese emitidos pelo profissional na central de Documentos saíam como
/// "balcão", sem o profissional (DocumentosDaRecepcao.EmitirMontadaAsync não o passava). Agora saem no nome do
/// profissional da sessão; sem profissional no login, a tela pergunta de quem é. Dados fictícios.
/// </summary>
public sealed class MontadaComOProfissionalTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly DocumentoClinicoService _documentos;
    private readonly ProntuarioService _prontuario;

    public MontadaComOProfissionalTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(_db);
        _prontuario = new ProntuarioService(repo);
        _documentos = new DocumentoClinicoService(repo, _prontuario, new ConsentimentoService(repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Theory]
    [InlineData(TipoDocumentoClinico.RelatorioEvolucao)]
    [InlineData(TipoDocumentoClinico.Anamnese)]
    public async Task A_folha_montada_sai_no_nome_do_profissional(TipoDocumentoClinico tipo)
    {
        var paciente = new Paciente { Nome = "Paciente Fictício", Convenio = Convenio.UnimedIntercambio };
        var prof = new Profissional { Nome = "Prof. Fictício", RegistroConselho = "CRM-SP 000002" };
        _db.Pacientes.Add(paciente);
        _db.Profissionais.Add(prof);
        await _db.SaveChangesAsync();
        await _prontuario.SalvarAsync(new Evolucao
        {
            PacienteId = paciente.Id, ProfissionalId = prof.Id, Data = new DateOnly(2026, 12, 18),
            QueixaPrincipal = "Queixa fictícia", Conduta = "Conduta fictícia", TextoEvolucao = "Evolução fictícia."
        }, "hml.profissional");

        var doc = await CentralDeDocumentosNaTela.EmitirMontadaAsync(_documentos, tipo, paciente.Id, prof.Id, "hml.profissional");

        _db.ChangeTracker.Clear();
        _db.DocumentosClinicos.Single(d => d.Id == doc.Id).ProfissionalId.Should().Be(prof.Id, "não sai como balcão");
    }

    /// <summary>A tela passa o profissional da sessão e, sem ele, pergunta de quem é — pela mesma rotina.</summary>
    [Fact]
    public void A_central_emite_pela_rotina_com_o_profissional_e_pergunta_sem_ele()
    {
        var tela = Ler("src/Clinica.Ui.Blazor/Telas/Recepcao/DocumentosDaRecepcao.razor");
        tela.Should().Contain("CentralDeDocumentosNaTela.EmitirMontadaAsync(")
            .And.Contain("var profissionalId = SessaoUsuario.Atual.ProfissionalId;")
            .And.Contain("CentralDeDocumentosNaTela.DeQuemEAMontada")
            .And.NotContain("EmitirRelatorioEvolucaoAsync(p.Id, operador:")
            .And.NotContain("EmitirAnamneseAsync(p.Id, operador:");
    }

    private static string Ler(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado."), rel));
    }
}
