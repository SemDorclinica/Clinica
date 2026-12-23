using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>Estoque da nova Gestão (21/12/2026): a nota com vários itens vira UMA conta, e o estorno é um movimento contrário.</summary>
public sealed class ComprasEEstornoDoEstoqueTests : IDisposable
{
    private readonly SqliteConnection _conexao = new("DataSource=:memory:");
    private readonly ClinicaDbContext _db;
    private readonly EstoqueService _estoque;
    private readonly DateOnly _hoje = DateOnly.FromDateTime(DateTime.Today);

    public ComprasEEstornoDoEstoqueTests()
    {
        _conexao.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);
        _db.Database.EnsureCreated();
        _estoque = new(new ClinicaRepositorio(_db));
    }

    public void Dispose() { _db.Dispose(); _conexao.Dispose(); }

    private Task<ItemEstoque> Item(string nome, bool exigeLote = false) => _estoque.SalvarItemAsync(new ItemEstoque
    {
        Nome = nome, Uso = UsoEstoque.Ambos, ExigirLote = exigeLote, ExigirValidade = exigeLote, UnidadeCompra = "cx", FatorCompra = 10
    });

    private async Task<decimal> Saldo(int itemId) => (await _estoque.SaldosAsync()).Single(s => s.ItemId == itemId).Saldo;

    [Fact]
    public async Task A_nota_com_varios_itens_vira_uma_conta_so()
    {
        var agulha = await Item("Agulha fictícia");
        var gaze = await Item("Gaze fictícia");
        var conta = await _estoque.ReceberCompraAsync(
            [new(agulha.Id, 2, 30.55m, EmUnidadeCompra: true), new(gaze.Id, 5, 1.10m)],
            " Fornecedor Teste ", "NF-77", _hoje, _hoje.AddDays(30), operador: "teste");

        _db.ChangeTracker.Clear();
        var unica = await _db.Set<LancamentoFinanceiro>().SingleAsync();
        unica.Id.Should().Be(conta.Id);
        unica.Valor.Should().Be(66.60m);
        unica.Status.Should().Be(StatusLancamento.Previsto);
        unica.DataVencimento.Should().Be(_hoje.AddDays(30));
        unica.Contraparte.Should().Be("Fornecedor Teste");
        unica.DocumentoReferencia.Should().Be("NF-77");
        unica.Descricao.Should().Be("Compra de Agulha fictícia e mais 1 — Fornecedor Teste");
        (await _db.Set<MovimentoEstoque>().ToListAsync()).Should().HaveCount(2).And.OnlyContain(m => m.LancamentoFinanceiroId == conta.Id);
        (await Saldo(agulha.Id)).Should().Be(20);

        var compra = (await _estoque.ComprasRecebidasAsync(_hoje, _hoje)).Should().ContainSingle().Subject;
        compra.Valor.Should().Be(66.60m);
        compra.Itens.Should().Equal("Agulha fictícia (2 cx)", "Gaze fictícia (5 un)");
        compra.Quem.Should().Be("teste");
    }

    [Fact]
    public async Task Uma_linha_recusada_nao_deixa_nada_gravado_e_diz_qual_item()
    {
        var gaze = await Item("Gaze fictícia");
        var soro = await Item("Soro fictício", exigeLote: true);
        var receber = () => _estoque.ReceberCompraAsync([new(gaze.Id, 5, 1m), new(soro.Id, 1, 9m)], "Fornecedor", null, _hoje, _hoje);
        await receber.Should().ThrowAsync<InvalidOperationException>().WithMessage("Soro fictício: *lote*");
        (await _db.Set<MovimentoEstoque>().AsNoTracking().CountAsync()).Should().Be(0);
        (await _db.Set<LancamentoFinanceiro>().AsNoTracking().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_compra_exige_item_fornecedor_e_forma_quando_ja_paga()
    {
        var gaze = await Item("Gaze fictícia");
        ItemDaCompra[] um = [new(gaze.Id, 5, 1m)];
        await FluentActions.Awaiting(() => _estoque.ReceberCompraAsync([], "F", null, _hoje, _hoje)).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => _estoque.ReceberCompraAsync(um, " ", null, _hoje, _hoje)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*fornecedor*");
        await FluentActions.Awaiting(() => _estoque.ReceberCompraAsync(um, "F", null, _hoje, _hoje, pago: true)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*paga*");
        var paga = await _estoque.ReceberCompraAsync(um, "F", null, _hoje, _hoje, pago: true, forma: FormaPagamento.Pix);
        paga.Status.Should().Be(StatusLancamento.Realizado);
    }

    [Fact]
    public void O_formulario_ignora_linha_em_branco_e_aponta_a_errada()
    {
        LinhaDaCompraDigitada boa = new() { ItemId = 1, Quantidade = "2", Custo = "12,50", Lote = " L1 " };
        var (itens, recusa) = LinhaDaCompraDigitada.LerTodas([boa, new()]);
        recusa.Should().BeNull();
        itens.Should().Equal(new ItemDaCompra(1, 2m, 12.5m, false, "L1"));
        itens[0].Total.Should().Be(25m);
        LinhaDaCompraDigitada.LerTodas([boa, new() { ItemId = 2, Quantidade = "1" }]).Recusa.Should().Be("Linha 2: informe o custo unitário, como 12,50.");
        LinhaDaCompraDigitada.LerTodas([new() { Quantidade = "1" }]).Recusa.Should().Be("Linha 1: escolha o item.");
        LinhaDaCompraDigitada.LerTodas([new()]).Recusa.Should().Be("Inclua ao menos um item na compra.");
    }

    [Fact]
    public async Task O_estorno_da_perda_devolve_o_saldo_ao_lote_e_so_acontece_uma_vez()
    {
        var soro = await Item("Soro fictício", exigeLote: true);
        var validade = _hoje.AddDays(200);
        await _estoque.EntrarAsync(soro.Id, 10, 2m, _hoje, validade, "L1");
        var perda = await _estoque.MovimentarAsync(new MovimentoEstoque
            { ItemEstoqueId = soro.Id, Tipo = TipoMovimentoEstoque.Perda, Quantidade = 4, Lote = "L1", Observacao = "quebrou", Data = _hoje }, "teste");
        (await Saldo(soro.Id)).Should().Be(6);

        await FluentActions.Awaiting(() => _estoque.EstornarMovimentoAsync(perda.Id, " ")).Should().ThrowAsync<InvalidOperationException>().WithMessage("*por que*");
        var estorno = await _estoque.EstornarMovimentoAsync(perda.Id, "frasco achado", "teste");

        (await Saldo(soro.Id)).Should().Be(10);
        estorno.Lote.Should().Be("L1");
        estorno.Validade.Should().Be(validade);
        TelaDoEstoque.EhEstorno(estorno).Should().BeTrue();
        TelaDoEstoque.Detalhe(estorno).Should().Contain("frasco achado").And.NotContain("contagem");
        await FluentActions.Awaiting(() => _estoque.EstornarMovimentoAsync(perda.Id, "de novo")).Should().ThrowAsync<InvalidOperationException>().WithMessage("*já foi estornado*");
        await FluentActions.Awaiting(() => _estoque.EstornarMovimentoAsync(estorno.Id, "de novo")).Should().ThrowAsync<InvalidOperationException>();

        var linhas = TelaDoEstoque.Movimentos(await _estoque.MovimentosNoPeriodoAsync(_hoje, _hoje), RecorteDosMovimentos.Todos, null);
        linhas.Single(l => l.MovimentoId == estorno.Id).Tipo.Should().Be("Estorno");
        linhas.Single(l => l.MovimentoId == perda.Id).RecusaDoEstorno.Should().NotBeNull();
    }

    [Fact]
    public async Task O_estorno_da_entrada_nao_deixa_saldo_negativo_e_a_compra_com_conta_e_recusada()
    {
        var gaze = await Item("Gaze fictícia");
        var entrada = await _estoque.EntrarAsync(gaze.Id, 10, 1m, _hoje);
        await _estoque.PerderAsync(gaze.Id, 3, "molhou", _hoje);
        await FluentActions.Awaiting(() => _estoque.EstornarMovimentoAsync(entrada.Id, "não chegou")).Should().ThrowAsync<InvalidOperationException>().WithMessage("*saldo*");
        (await Saldo(gaze.Id)).Should().Be(7);

        await _estoque.ReceberCompraAsync([new(gaze.Id, 5, 1m)], "Fornecedor", null, _hoje, _hoje);
        var daCompra = (await _estoque.MovimentosAsync(gaze.Id)).Single(m => m.LancamentoFinanceiroId is not null);
        await FluentActions.Awaiting(() => _estoque.EstornarMovimentoAsync(daCompra.Id, "errado")).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Contas a pagar*");
    }

    [Fact]
    public void O_consumo_da_sessao_nao_se_estorna_e_o_numero_do_movimento_nao_se_confunde()
    {
        MovimentoEstoque sessao = new() { Id = 1, ItemEstoqueId = 1, Tipo = TipoMovimentoEstoque.Saida, Quantidade = 1, AtendimentoId = 5, Data = _hoje };
        TelaDoEstoque.RecusaDoEstorno(sessao, []).Should().Contain("sessão");
        MovimentoEstoque rotina = new() { Id = 1, ItemEstoqueId = 1, Tipo = TipoMovimentoEstoque.Saida, Quantidade = 1, Data = _hoje };
        MovimentoEstoque doDoze = new() { Id = 20, ItemEstoqueId = 1, Tipo = TipoMovimentoEstoque.Ajuste, AjusteParaCima = true, Observacao = TelaDoEstoque.InicioDoEstorno(12) + " x", Data = _hoje };
        TelaDoEstoque.RecusaDoEstorno(rotina, [doDoze]).Should().BeNull("o estorno do #12 não é o do #1");
    }

    [Fact]
    public async Task A_mesma_compra_enviada_de_novo_devolve_a_conta_que_ja_existe()
    {
        var agulha = await Item("Agulha fictícia");
        var gaze = await Item("Gaze fictícia");
        var pedido = Guid.NewGuid();
        ItemDaCompra[] itens = [new(agulha.Id, 2, 30.55m, EmUnidadeCompra: true), new(gaze.Id, 5, 1.10m)];
        Task<LancamentoFinanceiro> Enviar(DateOnly vencimento)
            => _estoque.ReceberCompraAsync(itens, "Fornecedor", null, _hoje, vencimento, operador: "teste", pedido: pedido);

        var primeira = await Enviar(_hoje.AddDays(30));
        _db.ChangeTracker.Clear();
        (await Enviar(_hoje.AddDays(30))).Id.Should().Be(primeira.Id);
        await FluentActions.Awaiting(() => Enviar(_hoje.AddDays(60))).Should().ThrowAsync<InvalidOperationException>().WithMessage("*outros dados*");

        (await _db.Set<LancamentoFinanceiro>().AsNoTracking().CountAsync()).Should().Be(1);
        (await _db.Set<MovimentoEstoque>().AsNoTracking().CountAsync()).Should().Be(2);
        (await Saldo(agulha.Id)).Should().Be(20);
        (await Saldo(gaze.Id)).Should().Be(5);
    }

    [Fact]
    public async Task A_mesma_nota_digitada_de_novo_e_recusada_e_a_entrega_do_resto_passa()
    {
        var agulha = await Item("Agulha fictícia");
        var gaze = await Item("Gaze fictícia");
        ItemDaCompra a = new(agulha.Id, 2, 30.55m, EmUnidadeCompra: true), g = new(gaze.Id, 5, 1.10m);
        await _estoque.ReceberCompraAsync([a, g], "Fornecedor", "NF-77", _hoje, _hoje, pedido: Guid.NewGuid());

        // Mesmos itens em outra ordem, num formulário novo.
        await FluentActions.Awaiting(() => _estoque.ReceberCompraAsync([g, a], "fornecedor", " NF-77 ", _hoje, _hoje, pedido: Guid.NewGuid()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*já foi recebida*");
        // A mesma nota entregue em partes tem outros itens; e sem nota não há como dizer que é a mesma.
        await _estoque.ReceberCompraAsync([g], "Fornecedor", "NF-77", _hoje, _hoje, pedido: Guid.NewGuid());
        await _estoque.ReceberCompraAsync([a], "Fornecedor", null, _hoje, _hoje, pedido: Guid.NewGuid());
        await _estoque.ReceberCompraAsync([a], "Fornecedor", null, _hoje, _hoje, pedido: Guid.NewGuid());
        (await _db.Set<LancamentoFinanceiro>().AsNoTracking().CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task O_custo_medio_esquece_a_entrada_errada_que_foi_estornada()
    {
        var gaze = await Item("Gaze fictícia");
        await _estoque.EntrarAsync(gaze.Id, 10, 1m, _hoje);
        var errada = await _estoque.EntrarAsync(gaze.Id, 10, 100m, _hoje);
        RazaoEstoque.Calcular(await _estoque.MovimentosAsync(gaze.Id)).CustoMedio.Should().Be(50.5m);

        await _estoque.EstornarMovimentoAsync(errada.Id, "preço errado", "teste");
        var razao = RazaoEstoque.Calcular(await _estoque.MovimentosAsync(gaze.Id));
        razao.Saldo.Should().Be(10);
        razao.CustoMedio.Should().Be(1m);
    }

    [Fact]
    public async Task O_estorno_da_perda_total_volta_com_o_custo_de_antes()
    {
        var gaze = await Item("Gaze fictícia");
        await _estoque.EntrarAsync(gaze.Id, 10, 2m, _hoje);
        var perda = await _estoque.PerderAsync(gaze.Id, 10, "molhou", _hoje);
        await _estoque.EstornarMovimentoAsync(perda.Id, "estava seco", "teste");
        var razao = RazaoEstoque.Calcular(await _estoque.MovimentosAsync(gaze.Id));
        razao.Saldo.Should().Be(10);
        razao.CustoMedio.Should().Be(2m);
    }

    [Fact]
    public void So_o_estorno_diz_qual_movimento_ele_desfez()
    {
        MovimentoEstoque estorno = new() { Id = 20, Tipo = TipoMovimentoEstoque.Ajuste, AjusteParaCima = true, Observacao = TelaDoEstoque.InicioDoEstorno(12) + " x" };
        TelaDoEstoque.MovimentoEstornado(estorno).Should().Be(12);
        TelaDoEstoque.MovimentoEstornado(new() { Id = 21, Tipo = TipoMovimentoEstoque.Ajuste, Observacao = "contagem" }).Should().BeNull();
        TelaDoEstoque.MovimentoEstornado(new() { Id = 22, Tipo = TipoMovimentoEstoque.Saida, Observacao = TelaDoEstoque.InicioDoEstorno(12) }).Should().BeNull();
    }
}
