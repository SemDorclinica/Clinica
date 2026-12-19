using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Compras pelo consumo médio (Gerente v2, 18/12/2026): o que vai acabar antes de bater no mínimo,
/// e o item sem mínimo que está acabando. Só a saída conta como consumo.
/// </summary>
public sealed class PrevisaoDoEstoqueTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 18);

    private static SaldoItemEstoque Item(decimal saldo, decimal minimo = 0m, bool ativo = true)
        => new(1, "Agulha", "un", saldo, minimo, ativo, 0.30m);

    private static MovimentoEstoque Mov(TipoMovimentoEstoque tipo, decimal qtd, DateOnly data)
        => new() { ItemEstoqueId = 1, Tipo = tipo, Quantidade = qtd, Data = data };

    [Fact]
    public void Consumo_medio_de_90_dias_preve_quando_o_saldo_acaba()
    {
        // 900 un de saída em 90 dias = 10 por dia; 120 no saldo = 12 dias.
        var movimentos = new[]
        {
            Mov(TipoMovimentoEstoque.Entrada, 1020, Hoje.AddDays(-200)),
            Mov(TipoMovimentoEstoque.Saida, 450, Hoje.AddDays(-60)),
            Mov(TipoMovimentoEstoque.Saida, 450, Hoje.AddDays(-5)),
            Mov(TipoMovimentoEstoque.Saida, 999, Hoje.AddDays(-120)), // fora da janela
        };

        var p = PrevisaoDoEstoque.Calcular(Item(120), movimentos, Hoje);

        p.ConsumoPorDia.Should().Be(10m);
        p.ConsumoPorMes.Should().Be(300m);
        p.DiasAteAcabar.Should().Be(12);
        p.AcabaLogo.Should().BeTrue();
        p.PedeCompra.Should().BeTrue("o item não tem mínimo, mas acaba em 12 dias");
        PrevisaoDoEstoque.AcabaEm(p).Should().Be("acaba em 12 dias");
        // Cobre 60 dias de consumo: 600 − 120 no saldo.
        PrevisaoDoEstoque.SugestaoDeCompra(p).Should().Be(480m);
    }

    [Fact]
    public void Perda_e_acerto_de_inventario_nao_sao_consumo()
    {
        var movimentos = new[]
        {
            Mov(TipoMovimentoEstoque.Entrada, 500, Hoje.AddDays(-100)),
            Mov(TipoMovimentoEstoque.Perda, 300, Hoje.AddDays(-10)),
            Mov(TipoMovimentoEstoque.Ajuste, 50, Hoje.AddDays(-3)),
        };

        var p = PrevisaoDoEstoque.Calcular(Item(150), movimentos, Hoje);

        p.DiasAteAcabar.Should().BeNull();
        p.PedeCompra.Should().BeFalse();
        PrevisaoDoEstoque.AcabaEm(p).Should().Be("—");
    }

    [Fact]
    public void Item_novo_divide_pelo_tempo_que_existe_e_historico_curto_nao_vira_media()
    {
        // Primeiro movimento há 20 dias: 200 de saída em 20 dias = 10 por dia, não 200/90.
        var novo = new[] { Mov(TipoMovimentoEstoque.Entrada, 600, Hoje.AddDays(-19)), Mov(TipoMovimentoEstoque.Saida, 200, Hoje) };
        PrevisaoDoEstoque.Calcular(Item(400), novo, Hoje).ConsumoPorDia.Should().Be(10m);

        // Cinco dias de vida não dizem o ritmo do mês.
        var recente = new[] { Mov(TipoMovimentoEstoque.Entrada, 100, Hoje.AddDays(-4)), Mov(TipoMovimentoEstoque.Saida, 90, Hoje) };
        PrevisaoDoEstoque.Calcular(Item(10), recente, Hoje).DiasAteAcabar.Should().BeNull();
    }

    [Fact]
    public void Movimento_lancado_adiantado_nao_entra_na_media()
    {
        var movimentos = new[]
        {
            Mov(TipoMovimentoEstoque.Entrada, 1000, Hoje.AddDays(-100)),
            Mov(TipoMovimentoEstoque.Saida, 90, Hoje.AddDays(-1)),
            Mov(TipoMovimentoEstoque.Saida, 9000, Hoje.AddDays(3)),
        };

        PrevisaoDoEstoque.Calcular(Item(910), movimentos, Hoje).ConsumoPorDia.Should().Be(1m);
    }

    [Fact]
    public void Compras_traz_o_que_acaba_primeiro_e_depois_o_que_so_bateu_no_minimo()
    {
        var acaba = new PrevisaoDeConsumo(Item(20) with { ItemId = 2, Nome = "Álcool" }, 2m, 10);
        var noMinimo = new PrevisaoDeConsumo(Item(5, minimo: 10) with { ItemId = 3, Nome = "Luva" }, 0m, null);
        var folgado = new PrevisaoDeConsumo(Item(500) with { ItemId = 4, Nome = "Algodão" }, 1m, 500);
        var inativo = new PrevisaoDeConsumo(Item(1, ativo: false) with { ItemId = 5, Nome = "Velho" }, 1m, 1);

        PrevisaoDoEstoque.ParaComprar([folgado, noMinimo, inativo, acaba]).Select(p => p.Item.Nome)
            .Should().Equal("Álcool", "Luva");
        // Sem consumo, a sugestão é a regra de sempre (dobro do mínimo − saldo).
        PrevisaoDoEstoque.SugestaoDeCompra(noMinimo).Should().Be(15m);
    }

    [Fact]
    public async Task O_servico_le_os_movimentos_de_cada_item_ativo()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        await using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var estoque = new EstoqueService(new ClinicaRepositorio(db));
        var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha", Unidade = "un", EstoqueMinimo = 0 }, "teste");
        await estoque.EntrarAsync(item.Id, 1000, 0.30m, Hoje.AddDays(-89));
        await estoque.BaixarAsync(item.Id, 900, data: Hoje.AddDays(-1));

        var previsao = (await estoque.PrevisaoDeConsumoAsync(Hoje)).Single();

        previsao.ConsumoPorDia.Should().Be(10m);
        previsao.DiasAteAcabar.Should().Be(10);
        previsao.PedeCompra.Should().BeTrue();
    }
}
