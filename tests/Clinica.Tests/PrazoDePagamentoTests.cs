using Clinica.Application.Servicos;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>O prazo de pagamento por operadora (#15): nasce vazio, grava, troca e remove.</summary>
public class PrazoDePagamentoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ParametrosService _parametros;

    public PrazoDePagamentoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _parametros = new ParametrosService(new ClinicaRepositorio(_db));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task Nasce_vazio_e_guarda_o_prazo_com_a_referencia()
    {
        (await _parametros.PrazosDePagamentoAsync()).Should().BeEmpty();

        await _parametros.DefinirPrazoDePagamentoAsync("UNIMED", 30, "EnvioDoLote");

        var lido = await _parametros.PrazosDePagamentoAsync();
        lido["unimed"].Should().Be(new PrazoDePagamento(30, "EnvioDoLote"));
    }

    [Fact]
    public async Task Dias_zero_ou_nulo_remove_e_valor_fora_da_faixa_e_recusado()
    {
        await _parametros.DefinirPrazoDePagamentoAsync("AMIL", 45, "Atendimento");
        await _parametros.DefinirPrazoDePagamentoAsync("AMIL", null, "Atendimento");
        (await _parametros.PrazosDePagamentoAsync()).Should().BeEmpty();

        var act = () => _parametros.DefinirPrazoDePagamentoAsync("AMIL", 400, "Atendimento");
        await act.Should().ThrowAsync<InvalidOperationException>();
        var ref_ = () => _parametros.DefinirPrazoDePagamentoAsync("AMIL", 30, "Qualquer");
        await ref_.Should().ThrowAsync<InvalidOperationException>();
    }
}
