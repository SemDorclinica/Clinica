using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PrepararHomologacao;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Os dados financeiros fictícios da homologação (21/12/2026) gravam sem erro, só uma vez, e o Repasse e o caixa
/// conseguem ler o que entrou: é a garantia de que o ensaio da migration não vai registrar uma semente quebrada.
/// </summary>
public sealed class SementeFinanceiraDeTesteTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;

    public SementeFinanceiraDeTesteTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task Semeia_uma_vez_e_o_repasse_e_o_caixa_leem()
    {
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var resumo = SementeFinanceiraDeTeste.Semear(_db, hoje);
        resumo.Should().NotBeNull();
        SementeFinanceiraDeTeste.Semear(_db, hoje).Should().BeNull("a marca impede a segunda vez");

        _db.Set<Profissional>().Count(p => p.Nome.EndsWith("(teste)")).Should().Be(3);
        _db.Set<LancamentoFinanceiro>().Count(l => l.CriadoPor == SementeFinanceiraDeTeste.Marca).Should().BeGreaterThan(100);
        _db.Set<LancamentoFinanceiro>().Any(l => l.Status == StatusLancamento.Previsto && l.Tipo == TipoLancamento.Saida && l.DataVencimento < hoje)
            .Should().BeTrue("há conta a pagar vencida");
        _db.Set<ParcelaRecebivelCartao>().Count().Should().Be(3);

        var repo = new ClinicaRepositorio(_db);
        var mesPassado = new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(-1);
        var linhas = await new RepasseService(repo).DoMesAsync(mesPassado);
        foreach (var nome in new[] { "Helena", "Marcos", "Bianca" })
            linhas.Should().Contain(l => l.Profissional.Contains(nome) && l.Itens.Sum(i => i.Valor) > 0m, $"{nome} tem repasse a apurar");

        var caixa = await new FinanceiroService(repo).ResumoAsync(mesPassado, hoje);
        caixa.Should().NotBeNull();
    }
}
