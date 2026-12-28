using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// Não conformidade é guia DOCUMENTADA e parada, não pendência (Gerente v2 #108): ela aparece como
/// linha cinza (<c>EhNaoConformidade</c>) e NÃO entra no total do contador (badge, "guias paradas").
/// </summary>
public class NaoConformidadeForaDoContadorTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly PendenciaService _pendencias;

    public NaoConformidadeForaDoContadorTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _pendencias = new PendenciaService(_repo);
    }

    [Fact]
    public async Task Guia_em_nao_conformidade_sai_do_total_e_aparece_so_como_linha_cinza()
    {
        var p = new Paciente { Nome = "Paciente", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var dia = new DateOnly(2026, 7, 10);
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, dia, ModalidadeAtendimento.AcupunturaComEletro);
        var referencia = dia.AddDays(60);

        var antes = await _pendencias.TotalPendenciasAsync(referencia);
        antes.Should().BeGreaterThan(0, "o 2º código em aberto, muito atrasado, é pendência");

        foreach (var c in r.Atendimento.Codigos.Where(c => c.Status == StatusCodigo.Aberto))
            c.MarcarNaoConformidade("Guia não obtida");
        await _db.SaveChangesAsync();

        (await _pendencias.CodigosPendentesAsync(referencia)).Should().BeEmpty();
        (await _pendencias.TotalPendenciasAsync(referencia)).Should().Be(0);
        var cinzas = await _pendencias.NaoConformidadesComoPendenciaAsync(referencia);
        cinzas.Should().NotBeEmpty().And.OnlyContain(x => x.EhNaoConformidade);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
