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
/// D63 (homologação 19/12/2026, caso F10.2): remarcar trocando o profissional (ou a sala) deixava no Histórico do
/// horário só "remarcou de 19/12/2026 17:00 para 22/12/2026 10:00". Agora a linha diz também quem atendia e quem
/// passa a atender, e a sala quando muda. SQLite em memória, dados fictícios.
/// </summary>
public sealed class RastroDaRemarcacaoComTrocaTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly AgendaService _agenda;

    public RastroDaRemarcacaoComTrocaTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(repo, new AtendimentoService(repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Fact]
    public async Task Remarcar_trocando_profissional_e_sala_entra_no_historico_do_horario()
    {
        var enf = new Profissional { Nome = "Enfermeira Fictícia", NomeCurto = "Enf Fictícia" };
        var prof = new Profissional { Nome = "Professor Fictício", NomeCurto = "Prof. Fictício" };
        var sala1 = new Sala { Nome = "Sala Fictícia 1" };
        var sala2 = new Sala { Nome = "Sala Fictícia 2" };
        var paciente = new Paciente { Nome = "Paciente Fictícia", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.AddRange(enf, prof, sala1, sala2, paciente);
        await _db.SaveChangesAsync();

        var dia = HoraDaClinica.Agora().Date.AddDays(10);
        var ag = await _agenda.AgendarAsync(paciente.Id, dia.AddHours(10), ModalidadeAtendimento.AcupunturaSimples, null,
            profissionalId: enf.Id, salaId: sala1.Id, duracaoMinutos: 30, particular: true, operador: "hml.recepcao");
        await _agenda.RemarcarAsync(ag.Id, dia.AddDays(3).AddHours(10), null, operador: "hml.recepcao",
            profissionalId: prof.Id, salaId: sala2.Id, manterRecursos: false);
        await _agenda.RemarcarAsync(ag.Id, dia.AddDays(4).AddHours(10), null, operador: "hml.recepcao",
            profissionalId: prof.Id, salaId: sala2.Id, manterRecursos: false);

        var textos = (await _agenda.RastroAsync((await _agenda.ObterAsync(ag.Id))!)).Select(p => p.Texto).ToList();
        textos.Should().Contain(t => t.Contains("remarcou de ")
            && t.Contains("profissional: Enf Fictícia → Prof. Fictício") && t.Contains("sala: Sala Fictícia 1 → Sala Fictícia 2"));
        // A segunda remarcação não trocou nada além da data: a linha não inventa troca.
        textos.Count(t => t.Contains("profissional:")).Should().Be(1);
    }
}
