using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O setor Estoque e compras com três abas (21/12/2026, Lucas: "no máximo 3 em estoque e compras"): Abaixo do
/// mínimo e Validades viraram chips da aba Estoque, e o Inventário um chip da aba Movimentos, que agora é o registro
/// de movimentos de TODOS os itens. O que cada chip mostra e conta mora em <see cref="TelaDoEstoque"/>.
/// </summary>
public sealed class RecortesDoEstoqueTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 21);
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly EstoqueService _estoque;

    public RecortesDoEstoqueTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _estoque = new EstoqueService(new ClinicaRepositorio(_db));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private static SaldoItemEstoque Saldo(int id, decimal saldo, decimal minimo, bool ativo = true, string nome = "Item")
        => new(id, $"{nome} {id}", "un", saldo, minimo, ativo, null) { TextoBusca = $"{nome} {id}" };

    [Theory]
    [InlineData("saldos", RecorteDoEstoque.Todos, null)]
    [InlineData("minimo", RecorteDoEstoque.AbaixoDoMinimo, null)]
    [InlineData("validades", RecorteDoEstoque.Vencendo, null)]
    [InlineData("movimentos", null, RecorteDosMovimentos.Todos)]
    [InlineData("inventario", null, RecorteDosMovimentos.Inventario)]
    [InlineData("compras", null, null)]
    [InlineData(null, null, null)]
    public void Cada_chave_antiga_abre_no_recorte_certo(string? foco, RecorteDoEstoque? estoque, RecorteDosMovimentos? movimentos)
        => TelaDoEstoque.RecorteDaChave(foco).Should().Be((estoque, movimentos));

    [Fact]
    public void Os_chips_do_estoque_filtram_e_contam_a_mesma_lista()
    {
        var saldos = new[]
        {
            Saldo(1, 5, 10),              // abaixo do mínimo
            Saldo(2, 50, 10),             // folgado, mas com lote vencendo
            Saldo(3, 0, 10, ativo: false) // inativo: nunca "repor"
        };
        var validades = new[] { new ValidadeProxima(2, "Item 2", Hoje.AddDays(10), 8, "L1") };

        TelaDoEstoque.ItensDoRecorte(saldos, validades, RecorteDoEstoque.Todos, null).Select(s => s.ItemId).Should().Equal(1, 2, 3);
        TelaDoEstoque.ItensDoRecorte(saldos, validades, RecorteDoEstoque.AbaixoDoMinimo, null).Select(s => s.ItemId).Should().Equal(1);
        TelaDoEstoque.ItensDoRecorte(saldos, validades, RecorteDoEstoque.Vencendo, null).Select(s => s.ItemId).Should().Equal(2);
        TelaDoEstoque.ContarItens(saldos, validades, RecorteDoEstoque.AbaixoDoMinimo).Should().Be(1);
        // A busca vale dentro do chip.
        TelaDoEstoque.ItensDoRecorte(saldos, validades, RecorteDoEstoque.Todos, "Item 3").Select(s => s.ItemId).Should().Equal(3);
    }

    [Fact]
    public void Os_lotes_do_item_vem_do_que_vence_primeiro_e_se_descrevem_em_palavras()
    {
        var validades = new[]
        {
            new ValidadeProxima(2, "Álcool", Hoje.AddDays(20), 8, "AL-2"),
            new ValidadeProxima(2, "Álcool", Hoje.AddDays(-3), 2, null),
            new ValidadeProxima(9, "Outro", Hoje, 1, "X")
        };
        var lotes = TelaDoEstoque.LotesDoItem(validades, 2);
        lotes.Select(l => l.Lote).Should().Equal(null, "AL-2");
        TelaDoEstoque.DescricaoDoLote(lotes[0], Hoje).Should().Be("sem nº de lote · 2 · VENCIDO");
        TelaDoEstoque.DescricaoDoLote(lotes[1], Hoje).Should().Be("lote AL-2 · 8 · vence em 20 dias");
    }

    [Fact]
    public void O_periodo_dos_movimentos_recusa_o_invertido_e_o_longo_demais()
    {
        TelaDoEstoque.RecusaDoPeriodoMovimentos(Hoje.AddDays(-30), Hoje).Should().BeNull();
        TelaDoEstoque.RecusaDoPeriodoMovimentos(Hoje, Hoje).Should().BeNull();
        TelaDoEstoque.RecusaDoPeriodoMovimentos(Hoje, Hoje.AddDays(-1)).Should().Be("A data final é anterior à inicial.");
        TelaDoEstoque.RecusaDoPeriodoMovimentos(Hoje.AddDays(-TelaDoEstoque.MaximoDiasMovimentos + 1), Hoje).Should().BeNull();
        TelaDoEstoque.RecusaDoPeriodoMovimentos(Hoje.AddDays(-TelaDoEstoque.MaximoDiasMovimentos), Hoje).Should().Contain("366 dias");
    }

    [Fact]
    public void Os_chips_dos_movimentos_separam_por_tipo_e_o_inventario_e_o_acerto_pela_contagem()
    {
        var item = new ItemEstoque { Id = 1, Nome = "Agulha", Unidade = "un" };
        var movimentos = new List<MovimentoEstoque>
        {
            new() { Id = 5, ItemEstoqueId = 1, Item = item, Tipo = TipoMovimentoEstoque.Ajuste, Quantidade = 2, AjusteParaCima = true, Data = Hoje },
            new() { Id = 4, ItemEstoqueId = 1, Item = item, Tipo = TipoMovimentoEstoque.Perda, Quantidade = 1, Observacao = "caiu no chão", Data = Hoje },
            new() { Id = 3, ItemEstoqueId = 1, Item = item, Tipo = TipoMovimentoEstoque.Saida, Quantidade = 10, Data = Hoje.AddDays(-1) },
            new() { Id = 2, ItemEstoqueId = 1, Item = item, Tipo = TipoMovimentoEstoque.Entrada, Quantidade = 100, Lote = "LT-1", Data = Hoje.AddDays(-2), CriadoPor = "Bianca" }
        };

        TelaDoEstoque.ContarMovimentos(movimentos, RecorteDosMovimentos.Todos).Should().Be(4);
        foreach (var r in new[] { RecorteDosMovimentos.Entradas, RecorteDosMovimentos.Saidas, RecorteDosMovimentos.Perdas, RecorteDosMovimentos.Inventario })
            TelaDoEstoque.ContarMovimentos(movimentos, r).Should().Be(1, r.ToString());

        var inventario = TelaDoEstoque.Movimentos(movimentos, RecorteDosMovimentos.Inventario, null).Should().ContainSingle().Subject;
        inventario.Tipo.Should().Be("Inventário");
        inventario.Movimento.Should().Be("+2 un"); // a contagem que achou a mais SOMA ao saldo
        inventario.Acrescimo.Should().BeTrue();

        var todas = TelaDoEstoque.Movimentos(movimentos, RecorteDosMovimentos.Todos, null);
        todas.Select(l => l.MovimentoId).Should().Equal(5, 4, 3, 2); // a ordem do repositório: mais recente primeiro
        todas[1].EhPerda.Should().BeTrue();
        todas[2].Movimento.Should().Be("−10 un");
        todas[3].Quem.Should().Be("Bianca");
        todas[2].Quem.Should().Be("—");

        // A busca casa o item e o detalhe (o lote, o motivo).
        TelaDoEstoque.Movimentos(movimentos, RecorteDosMovimentos.Todos, "lt-1").Select(l => l.MovimentoId).Should().Equal(2);
        TelaDoEstoque.Movimentos(movimentos, RecorteDosMovimentos.Todos, "chão").Select(l => l.MovimentoId).Should().Equal(4);
        TelaDoEstoque.Movimentos(movimentos, RecorteDosMovimentos.Saidas, "agulha").Select(l => l.MovimentoId).Should().Equal(3);
    }

    /// <summary>A consulta do registro roda de verdade (tradução em runtime): todos os itens, com o item junto, no período.</summary>
    [Fact]
    public async Task O_registro_le_os_movimentos_de_todos_os_itens_no_periodo()
    {
        var agulha = await _estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha", Unidade = "un" }, "teste");
        var luva = await _estoque.SalvarItemAsync(new ItemEstoque { Nome = "Luva", Unidade = "par" }, "teste");
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        await _estoque.EntrarAsync(agulha.Id, 100, data: hoje.AddDays(-40), operador: "teste");
        await _estoque.EntrarAsync(agulha.Id, 50, data: hoje.AddDays(-2), operador: "teste");
        await _estoque.EntrarAsync(luva.Id, 20, data: hoje.AddDays(-1), operador: "teste");

        var lidos = await _estoque.MovimentosNoPeriodoAsync(hoje.AddDays(-30), hoje);

        lidos.Select(m => m.Item!.Nome).Should().Equal("Luva", "Agulha");
        TelaDoEstoque.Movimentos(lidos, RecorteDosMovimentos.Entradas, null).Select(l => l.Movimento).Should().Equal("+20 par", "+50 un");
        await FluentActions.Awaiting(() => _estoque.MovimentosNoPeriodoAsync(hoje, hoje.AddDays(-1)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("A data final é anterior à inicial.");
    }
}
