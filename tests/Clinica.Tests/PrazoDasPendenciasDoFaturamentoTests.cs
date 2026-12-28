using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// D44 (homologação do PR 108): a frase "ainda no prazo" das Pendências e baixas e dos Relatórios de guias do app
/// Faturamento. As contagens da Mesa e da Gestão › Pendências saíram em 21/12/2026 (Lucas: "Guias não é baseamento
/// para nada"): guia a pedir ao paciente é assunto só do app Faturamento.
/// </summary>
public sealed class PrazoDasPendenciasDoFaturamentoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public PrazoDasPendenciasDoFaturamentoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    [Fact]
    public async Task D44_mes_que_ja_passou_nao_tem_guia_no_prazo_e_a_nota_some()
    {
        var atendimentos = new AtendimentoService(_repo);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício C")).Id, new DateOnly(2026, 6, 30), ModalidadeAtendimento.AcupunturaComEletro);

        var relatorio = await new RelatorioService(_repo).GerarAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), new DateOnly(2026, 7, 10));

        relatorio.Resumo.Pendentes.Should().Be(2);
        relatorio.Resumo.AindaNoPrazo.Should().Be(0);
        PendenciasDoMes.FraseAindaNoPrazo(relatorio.Resumo.AindaNoPrazo).Should().BeNull();
        PendenciasDoMes.FraseAindaNoPrazo(3).Should().Be("3 ainda no prazo");
    }

    private async Task<Paciente> Paciente(string nome)
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
