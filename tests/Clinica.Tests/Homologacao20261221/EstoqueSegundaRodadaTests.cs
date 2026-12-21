using Clinica.Application.Formatacao;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261221;

/// <summary>
/// Homologação de 21/12/2026 (2ª rodada), Estoque: as regras que a tela passou a dizer ANTES do Registrar, a busca
/// por palavras, a contagem do inventário com a diferença à vista, as frases de Compras iguais às do CSV e os lotes
/// do "Vence logo" com a unidade e o que sobra do saldo.
/// </summary>
public sealed class EstoqueSegundaRodadaTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 21);
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");

    public EstoqueSegundaRodadaTests()
    {
        _conexao.Open();
        using var db = Banco();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conexao.Dispose();

    private ClinicaDbContext Banco() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);

    private static SaldoItemEstoque Saldo(string nome, decimal saldo, decimal minimo, string unidade = "un", string? local = null)
        => new(1, nome, unidade, saldo, minimo, true, null) { TextoBusca = $"{nome} {local}", LocalArmazenamento = local };

    // ---------- 1. A saída que o item não aceita é dita antes ----------

    [Fact]
    public void Item_so_de_procedimentos_tem_a_saida_de_rotina_recusada_com_o_porque()
    {
        var soProcedimentos = new ItemEstoque { Nome = "Agulha", Uso = UsoEstoque.Procedimentos };
        TelaDoEstoque.RecusaDoTipo(soProcedimentos, TipoMovimentoEstoque.Saida)
            .Should().Contain("só de procedimentos").And.Contain("mude o uso permitido");
        TelaDoEstoque.RecusaDoTipo(soProcedimentos, TipoMovimentoEstoque.Entrada).Should().BeNull();
        TelaDoEstoque.RecusaDoTipo(soProcedimentos, TipoMovimentoEstoque.Perda).Should().BeNull();

        foreach (var uso in new[] { UsoEstoque.Rotina, UsoEstoque.Ambos })
            TelaDoEstoque.RecusaDoTipo(new ItemEstoque { Uso = uso }, TipoMovimentoEstoque.Saida).Should().BeNull(uso.ToString());

        var inativo = new ItemEstoque { Uso = UsoEstoque.Ambos, Ativo = false };
        foreach (var t in new[] { TipoMovimentoEstoque.Entrada, TipoMovimentoEstoque.Saida, TipoMovimentoEstoque.Perda })
            TelaDoEstoque.RecusaDoTipo(inativo, t).Should().StartWith("Item inativo");
    }

    [Fact]
    public async Task A_recusa_da_tela_e_a_mesma_regra_do_servico()
    {
        using var db = Banco();
        var estoque = new EstoqueService(new ClinicaRepositorio(db));
        var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Seringa", Uso = UsoEstoque.Procedimentos });
        await estoque.EntrarAsync(item.Id, 10m, data: Hoje.AddDays(-1));

        TelaDoEstoque.RecusaDoTipo(item, TipoMovimentoEstoque.Saida).Should().NotBeNull();
        var saida = () => estoque.MovimentarAsync(new MovimentoEstoque
        {
            ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Saida, Quantidade = 1, Data = Hoje.AddDays(-1),
            DestinoConsumo = DestinoConsumoEstoque.Rotina, SetorDestino = "Recepção"
        });
        await saida.Should().ThrowAsync<InvalidOperationException>().WithMessage("Consumo de rotina exige*");
    }

    // ---------- 2. Lote e validade da entrada; lotes com saldo para a saída ----------

    [Fact]
    public void Lote_e_validade_da_entrada_sao_exigidos_pelo_item_ou_por_ser_medicamento()
    {
        EstoqueService.ExigeLoteNaEntrada(new ItemEstoque()).Should().BeFalse();
        EstoqueService.ExigeValidadeNaEntrada(new ItemEstoque()).Should().BeFalse();
        EstoqueService.ExigeLoteNaEntrada(new ItemEstoque { ExigirLote = true }).Should().BeTrue();
        EstoqueService.ExigeValidadeNaEntrada(new ItemEstoque { ExigirValidade = true }).Should().BeTrue();
        var remedio = new ItemEstoque { Grupo = GrupoEstoque.Medicamento };
        EstoqueService.ExigeLoteNaEntrada(remedio).Should().BeTrue();
        EstoqueService.ExigeValidadeNaEntrada(remedio).Should().BeTrue();
    }

    [Fact]
    public async Task Os_lotes_com_saldo_saem_do_razao_do_que_vence_primeiro()
    {
        using var db = Banco();
        var estoque = new EstoqueService(new ClinicaRepositorio(db));
        var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Álcool 70%", Unidade = "fr", Uso = UsoEstoque.Ambos });
        await estoque.EntrarAsync(item.Id, 4m, data: Hoje.AddDays(-30), validade: new DateOnly(2027, 6, 1), lote: "AL-2");
        await estoque.EntrarAsync(item.Id, 3m, data: Hoje.AddDays(-20), validade: new DateOnly(2027, 2, 1), lote: "AL-1");
        await estoque.EntrarAsync(item.Id, 2m, data: Hoje.AddDays(-10));
        await estoque.EntrarAsync(item.Id, 1m, data: Hoje.AddDays(-9), validade: new DateOnly(2027, 1, 1), lote: "AL-0");
        await estoque.MovimentarAsync(new MovimentoEstoque
        {
            ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Perda, Quantidade = 1, Lote = "AL-0",
            Observacao = "quebrou", Data = Hoje.AddDays(-5)
        });

        var lotes = await estoque.LotesComSaldoAsync(item.Id);

        lotes.Should().Equal(
            new LoteComSaldo("AL-1", 3m, new DateOnly(2027, 2, 1)),
            new LoteComSaldo("AL-2", 4m, new DateOnly(2027, 6, 1)),
            new LoteComSaldo(null, 2m, null));
        TelaDoEstoque.DescricaoDoLoteComSaldo(lotes[0], "fr").Should().Be("AL-1 — 3 fr, vence 01/02/2027");
        TelaDoEstoque.DescricaoDoLoteComSaldo(lotes[2], "fr").Should().Be("sem nº de lote — 2 fr, sem validade");
    }

    // ---------- 3. Contagem com a diferença à vista ----------

    [Fact]
    public void A_contagem_diz_a_diferenca_antes_de_gravar()
    {
        TelaDoEstoque.Contagem(null, 12m, "un").Should().Be(new ContagemNaTela(null, null));
        TelaDoEstoque.Contagem("abc", 12m, "un").Frase.Should().BeNull();
        TelaDoEstoque.Contagem("-1", 12m, "un").Frase.Should().Be("A contagem não pode ser negativa.");

        var bate = TelaDoEstoque.Contagem("12", 12m, "un");
        bate.TemDiferenca.Should().BeFalse("contagem que bate não pede motivo nem lote");
        bate.Frase.Should().Be("Bate com o sistema: nada será registrado.");

        var aMais = TelaDoEstoque.Contagem("14,5", 12m, "un");
        aMais.Diferenca.Should().Be(2.5m);
        aMais.Frase.Should().Be("Diferença: +2,5 un — a contagem achou a mais, e o acerto soma ao saldo.");

        var aMenos = TelaDoEstoque.Contagem("9", 12m, "fr");
        aMenos.Diferenca.Should().Be(-3m);
        aMenos.Frase.Should().Be("Diferença: −3 fr — a contagem achou a menos, e o acerto tira do saldo.");
    }

    [Fact]
    public async Task Contagem_a_menos_de_item_com_lote_obrigatorio_dispensa_lote_e_validade()
    {
        using var db = Banco();
        var estoque = new EstoqueService(new ClinicaRepositorio(db));
        var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Dipirona", Grupo = GrupoEstoque.Medicamento, Uso = UsoEstoque.Ambos });
        await estoque.EntrarAsync(item.Id, 10m, data: Hoje.AddDays(-3), validade: new DateOnly(2027, 5, 1), lote: "DP-1");

        // A tela não pede lote nem validade quando a contagem acha A MENOS: o serviço aceita assim.
        var acerto = await estoque.AjustarInventarioAsync(item.Id, 8m, "dois frascos quebrados");
        acerto!.AjusteParaCima.Should().BeFalse();

        // Achando A MAIS, o lote entra como saldo novo e é exigido — a mesma regra do formulário.
        var semLote = () => estoque.AjustarInventarioAsync(item.Id, 9m, "achou na prateleira de cima");
        await semLote.Should().ThrowAsync<InvalidOperationException>().WithMessage("*lote*");
    }

    // ---------- 5. Busca por palavras, dentro do chip ----------

    [Fact]
    public void A_busca_exige_todas_as_palavras_e_o_numero_inteiro()
    {
        var arm1 = Saldo("Agulha 0,25 × 30", 10, 0, local: "Armário 1");
        var arm2 = Saldo("Gaze", 10, 0, local: "Armário 2");

        TelaDoEstoque.CasaBusca(arm1, "armário 2").Should().BeFalse("o 2 não está dentro de 0,25");
        TelaDoEstoque.CasaBusca(arm2, "armário 2").Should().BeTrue();
        TelaDoEstoque.CasaBusca(arm2, "armario").Should().BeTrue("sem acento também acha");
        TelaDoEstoque.CasaBusca(arm1, "agu arm").Should().BeTrue("começo de palavra vale");
        TelaDoEstoque.CasaBusca(arm1, "gaze armário").Should().BeFalse("todas as palavras valem juntas");
        TelaDoEstoque.CasaBusca(arm1, "  ").Should().BeTrue();

        Busca.CasaPalavras("PV-AG2530 Álcool 70%", "ag25").Should().BeTrue();
        Busca.CasaPalavras("PV-AG2530 Álcool 70%", "70").Should().BeTrue();
        Busca.CasaPalavras("PV-AG2530 Álcool 70%", "7").Should().BeFalse();
    }

    [Fact]
    public void O_contador_da_busca_conta_dentro_do_chip_ligado()
    {
        TelaDoEstoque.ResumoDaBusca(0, 2, RecorteDoEstoque.AbaixoDoMinimo).Should().Be("Busca: 0 de 2 itens abaixo do mínimo");
        TelaDoEstoque.ResumoDaBusca(1, 1, RecorteDoEstoque.Vencendo).Should().Be("Busca: 1 de 1 item que vence logo");
        TelaDoEstoque.ResumoDaBusca(3, 14, RecorteDoEstoque.Todos).Should().Be("Busca: 3 de 14 itens");
    }

    // ---------- 6. Compras: abaixo do mínimo, e o CSV igual à tela ----------

    [Fact]
    public void Abaixo_do_minimo_nao_se_chama_no_minimo_e_o_csv_diz_o_mesmo()
    {
        var alcool = Saldo("Álcool 70%", 5, 6, "fr");
        TelaDoEstoque.SituacaoDoMinimo(alcool).Should().Be("abaixo do mínimo");
        TelaDoEstoque.SituacaoDoMinimo(Saldo("Álcool 70%", 6, 6, "fr")).Should().Be("no mínimo");
        TelaDoEstoque.SituacaoDoMinimo(Saldo("Álcool 70%", 7, 6, "fr")).Should().BeNull();
        TelaDoEstoque.SituacaoDoMinimo(Saldo("Álcool 70%", 0, 0, "fr")).Should().BeNull("sem mínimo não há alerta");

        var previsao = new PrevisaoDeConsumo(alcool, 0.5m, 10);
        PrevisaoDoEstoque.AcabaEm(previsao).Should().Be("10 dias");
        PrevisaoDoEstoque.AcabaEm(previsao with { DiasAteAcabar = 1 }).Should().Be("1 dia");
        PrevisaoDoEstoque.AcabaEm(previsao with { DiasAteAcabar = 0 }).Should().Be("hoje");

        var cabecalho = PrevisaoDoEstoque.CabecalhoCsv.ToList();
        var linha = PrevisaoDoEstoque.LinhasCsv([previsao]).Single();
        linha.Should().HaveCount(cabecalho.Count);
        linha[cabecalho.IndexOf("Situação")].Should().Be("abaixo do mínimo");
        linha[cabecalho.IndexOf("Acaba em")].Should().Be("10 dias", "a célula não repete o cabeçalho");
    }

    // ---------- 7. Vence logo: a unidade e o resto do saldo ----------

    [Fact]
    public void Os_lotes_que_vencem_dizem_a_unidade_e_o_saldo_que_fica_de_fora()
    {
        var alcool = Saldo("Álcool 70%", 9, 0, "fr");
        var lotes = new[] { new ValidadeProxima(1, "Álcool 70%", Hoje.AddDays(20), 7, null) };

        TelaDoEstoque.DescricaoDosLotes(lotes, alcool, Hoje).Should().Be(
            "sem nº de lote · 7 fr · vence em 20 dias | outros 2 fr vencem depois de 60 dias ou não têm validade");
        TelaDoEstoque.DescricaoDosLotes(lotes, alcool with { Saldo = 7 }, Hoje).Should().Be("sem nº de lote · 7 fr · vence em 20 dias");
    }

    // ---------- 8. Plurais de verdade ----------

    [Fact]
    public void Plural_de_verdade_sem_parenteses()
    {
        Plural.Contar(1, "item", "itens").Should().Be("1 item");
        Plural.Contar(0, "item", "itens").Should().Be("0 itens");
        Plural.Contar(1234, "movimento", "movimentos").Should().Be("1.234 movimentos");
        Plural.Palavra(2, "vence", "vencem").Should().Be("vencem");
    }

    // ---------- 4. Linha de item inativo ----------

    [Fact]
    public void Botao_da_linha_inativa_nao_herda_o_cinza_da_linha()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var css = File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Ativos/css/clinica.css"));
        css.Should().Contain("table.lista tr.apagada td .botao:not(.primario):not(.perigo):not(.contorno-perigo){color:var(--texto-primario)}");
    }
}
