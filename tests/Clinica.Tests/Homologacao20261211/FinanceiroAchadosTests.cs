using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// Achados do Financeiro na homologação de 11/12/2026, cada um reproduzido no banco de teste
/// (SQLite em memória). Dados fictícios.
/// </summary>
public class FinanceiroAchadosTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly FinanceiroService _financeiro;
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);

    public FinanceiroAchadosTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _financeiro = new FinanceiroService(_repo);
    }

    private async Task<Paciente> PacienteAsync()
    {
        var p = new Paciente { Nome = "Paciente Ficticio", Convenio = Convenio.Personalizado, ConvenioCodigo = "particular" };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p;
    }

    // ---------- B9: Receber (recepção) e Baixar (conta) com a data apagada ----------

    [Fact]
    public async Task B9_receber_na_recepcao_com_data_vazia_e_recusado()
    {
        var p = await PacienteAsync();
        var conta = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Sessão", 350,
            StatusLancamento.Previsto, pacienteId: p.Id, dataVencimento: Hoje);

        var acao = () => new PagamentosRecepcaoService(_repo, new TaxaService(_repo))
            .ReceberAsync(p.Id, conta.Id, 350, default, FormaPagamento.Pix, "hml.recepcao");

        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage("Informe a data do pagamento.");
        (await _repo.ObterLancamentoAsync(conta.Id))!.Status.Should().Be(StatusLancamento.Previsto);
    }

    [Fact]
    public async Task B9_baixar_conta_com_data_vazia_ou_ano_errado_e_recusado()
    {
        var conta = await _financeiro.LancarAsync(Hoje, TipoLancamento.Saida, "Conta ficticia", 1,
            StatusLancamento.Previsto, dataVencimento: Hoje);

        await FluentActions.Awaiting(() => _financeiro.RealizarAsync(conta.Id, default(DateOnly), FormaPagamento.Pix))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Informe a data do pagamento.");
        await FluentActions.Awaiting(() => _financeiro.RealizarAsync(conta.Id, new DateOnly(1999, 12, 1), FormaPagamento.Pix))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ano errado*");
        (await _repo.ObterLancamentoAsync(conta.Id))!.Status.Should().Be(StatusLancamento.Previsto);
    }

    // ---------- B11: Vender pacote com a Data da compra apagada ----------

    [Fact]
    public async Task B11_venda_de_pacote_com_data_vazia_e_recusada_e_nada_entra_no_caixa()
    {
        var p = await PacienteAsync();
        var pacotes = new PacoteService(_repo);
        var catalogo = await pacotes.SalvarCatalogoAsync(new PacoteCatalogo
        {
            Nome = "Pacote ficticio", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 1m, ValidadeDias = 180
        });

        await FluentActions.Awaiting(() => pacotes.VenderAsync(p.Id, catalogo.Id, default(DateOnly), 1m,
                pagamento: PagamentoDaVenda.AVista(FormaPagamento.Pix)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Informe a data da compra.");
        _db.PacotesPaciente.Should().BeEmpty();
        _db.Lancamentos.Should().BeEmpty();

        // Com a data preenchida, a validade conta a partir DELA: nasce ativo.
        var venda = await pacotes.VenderAsync(p.Id, catalogo.Id, Hoje, 1m,
            pagamento: PagamentoDaVenda.AVista(FormaPagamento.Pix));
        venda.DataCompra.Should().Be(Hoje);
        venda.ValidoAte.Should().Be(Hoje.AddDays(180));
    }

    // ---------- A11/B12: movimento de estoque com data no futuro ----------

    private async Task<ItemEstoque> ItemComSaldoAsync(EstoqueService estoque)
    {
        var item = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Agulha ficticia", Unidade = "un" });
        await estoque.MovimentarAsync(new MovimentoEstoque
        {
            ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Entrada, Quantidade = 100, Data = Hoje.AddDays(-5)
        });
        return item;
    }

    [Theory]
    [InlineData(2030, 1, 1, "*não pode ser no futuro*")]
    [InlineData(1999, 12, 31, "*ano errado*")]
    public async Task A11_movimento_com_data_futura_ou_ano_errado_e_recusado(int a, int m, int d, string frase)
    {
        var estoque = new EstoqueService(_repo);
        var item = await ItemComSaldoAsync(estoque);
        await FluentActions.Awaiting(() => estoque.PerderAsync(item.Id, 1, "quebrou (ficticio)", new DateOnly(a, m, d)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage(frase);
    }

    [Fact]
    public async Task B12_perda_gravada_no_futuro_nao_trava_hoje_e_pode_ter_a_data_corrigida()
    {
        var estoque = new EstoqueService(_repo);
        var item = await ItemComSaldoAsync(estoque);
        // O que a homologação deixou no banco antes desta correção: uma perda em 01/01/2030.
        var futura = new MovimentoEstoque
        {
            ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Perda, Quantidade = 1,
            Data = new DateOnly(2030, 1, 1), Observacao = "perda ficticia", CriadoEm = DateTime.Now
        };
        _db.MovimentosEstoque.Add(futura);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        // Hoje volta a aceitar entrada.
        await estoque.MovimentarAsync(new MovimentoEstoque
        {
            ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Entrada, Quantidade = 1, Data = Hoje
        });

        // A data da perda futura é corrigida, com trilha.
        await estoque.CorrigirDataFuturaAsync(futura.Id, Hoje, "ano digitado errado", "hml.gerente");
        _db.ChangeTracker.Clear();
        var corrigida = await _db.MovimentosEstoque.SingleAsync(x => x.Id == futura.Id);
        corrigida.Data.Should().Be(Hoje);
        corrigida.Observacao.Should().Contain("Data corrigida de 01/01/2030");
        _db.Auditoria.Should().Contain(e => e.Acao == "EstoqueDataCorrigida");

        // Movimento que já está no passado não se corrige por aqui.
        await FluentActions.Awaiting(() => estoque.CorrigirDataFuturaAsync(futura.Id, Hoje, "de novo"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Só a data de movimento lançado no futuro*");
    }

    [Fact]
    public async Task B12_recusa_por_movimento_posterior_nomeia_o_movimento()
    {
        var estoque = new EstoqueService(_repo);
        var item = await ItemComSaldoAsync(estoque);
        await estoque.PerderAsync(item.Id, 1, "quebrou (ficticio)", Hoje);

        await FluentActions.Awaiting(() => estoque.MovimentarAsync(new MovimentoEstoque
            {
                ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Entrada, Quantidade = 1, Data = Hoje.AddDays(-1)
            }))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"Há uma perda de 1 un em {Hoje:dd/MM/yyyy}, depois desta data*");
    }

    // ---------- B13: conferir pelo código o recibo impresso ----------

    [Fact]
    public async Task B13_codigo_do_recibo_confere_valido_e_depois_cancelado()
    {
        var p = await PacienteAsync();
        var pago = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Sessão", 120,
            StatusLancamento.Realizado, FormaPagamento.Pix, pacienteId: p.Id);
        var documentos = new DocumentoFinanceiroService(_repo);
        var recibo = await documentos.EmitirReciboDoLancamentoAsync(pago.Id, "Paciente Ficticio");

        var achado = await documentos.PorCodigoAsync($"  {recibo.CodigoVerificacao.ToLowerInvariant()} ");
        achado.Should().NotBeNull();
        ConferenciaPeloCodigo.Achado(achado!).Should().StartWith($"Recibo {recibo.Numero} · ").And.EndWith("· válido");

        await documentos.CancelarAsync(recibo.Id, "emitido em duplicidade (ficticio)");
        _db.ChangeTracker.Clear();
        ConferenciaPeloCodigo.Achado((await documentos.PorCodigoAsync(recibo.CodigoVerificacao))!)
            .Should().Contain("CANCELADO em").And.Contain("emitido em duplicidade (ficticio)");
        (await documentos.PorCodigoAsync("ZZZZZ-ZZZZZ")).Should().BeNull();
    }

    // ---------- A44 / A45: taxa e tributo iguais no mesmo período ----------

    [Fact]
    public async Task A44_segunda_taxa_igual_comecando_no_mesmo_dia_e_recusada()
    {
        var taxas = new TaxaService(_repo);
        TaxaCartao Nova(decimal pct) => new()
        {
            Adquirente = "Maq Ficticia", Modalidade = ModalidadeCartao.CreditoAVista, Percentual = pct,
            DiasParaReceber = 30, VigenteDe = new DateOnly(2026, 12, 1), VigenteAte = new DateOnly(2026, 12, 31)
        };
        await taxas.SalvarAsync(Nova(2m));

        await FluentActions.Awaiting(() => taxas.SalvarAsync(Nova(3m)))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Já existe uma taxa de 2% para Maq Ficticia*de 01/12/2026 a 31/12/2026*");

        // Renegociação (começa depois) e outra maquininha continuam aceitas.
        var renegociada = Nova(3m);
        renegociada.VigenteDe = new DateOnly(2026, 12, 15);
        await taxas.SalvarAsync(renegociada);
        var outraMaquininha = Nova(3m);
        outraMaquininha.Adquirente = "Outra Maq Ficticia";
        await taxas.SalvarAsync(outraMaquininha);
    }

    [Fact]
    public async Task A45_segundo_ISS_no_mesmo_periodo_e_recusado_e_o_reajuste_encadeado_passa()
    {
        var tributos = new TributoService(_repo);
        Tributo Iss(decimal pct, DateOnly de, DateOnly ate) => new()
        {
            Sigla = "iss", Nome = "ISS ficticio", Percentual = pct, BasePercentual = 100m, VigenteDe = de, VigenteAte = ate
        };
        await tributos.SalvarAsync(Iss(2m, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));

        await FluentActions.Awaiting(() => tributos.SalvarAsync(Iss(5m, new DateOnly(2026, 12, 15), new DateOnly(2027, 1, 31))))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Já existe ISS de 2% valendo de 01/12/2026 a 31/12/2026*");

        await tributos.SalvarAsync(Iss(5m, new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31)));
    }

    // ---------- A37: "Usar sessão" à mão e depois "Debitar pacote" na agenda ----------

    [Fact]
    public async Task A37_debito_manual_do_dia_e_ligado_ao_atendimento_e_nao_debita_de_novo()
    {
        var p = await PacienteAsync();
        var pacotes = new PacoteService(_repo);
        var catalogo = await pacotes.SalvarCatalogoAsync(new PacoteCatalogo
        {
            Nome = "Pacote ficticio", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 1350m, ValidadeDias = 180
        });
        var pacote = await pacotes.VenderAsync(p.Id, catalogo.Id, Hoje.AddDays(-10), 1350m);

        // 1) Particular e pacotes › Usar sessão (sem atendimento).
        var manual = await pacotes.ConsumirAsync(pacote.Id, Hoje, observacao: "Baixa manual pela tela de Pacotes");
        (await pacotes.TemDebitoManualNoDiaAsync(p.Id, Hoje)).Should().BeTrue();

        // 2) Agenda › Debitar pacote no atendimento concluído do mesmo dia.
        var atendimento = new Atendimento { PacienteId = p.Id, Data = Hoje };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        var consumo = await pacotes.ConsumirPorAtendimentoAsync(p.Id, atendimento.Id, Hoje, operador: "hml.recepcao");

        consumo!.Id.Should().Be(manual.Id, "o débito manual é ligado a este atendimento");
        consumo.AtendimentoId.Should().Be(atendimento.Id);
        _db.ChangeTracker.Clear();
        (await pacotes.DoPacienteAsync(p.Id, Hoje)).Single().SaldoSessoes.Should().Be(9, "uma sessão real, um débito");
        (await pacotes.TemDebitoManualNoDiaAsync(p.Id, Hoje)).Should().BeFalse();
        _db.Auditoria.Should().Contain(e => e.Acao == "PacoteConsumoLigado");

        // Um SEGUNDO atendimento no mesmo dia é outra sessão: esse debita.
        var outro = new Atendimento { PacienteId = p.Id, Data = Hoje };
        _db.Atendimentos.Add(outro);
        await _db.SaveChangesAsync();
        (await pacotes.ConsumirPorAtendimentoAsync(p.Id, outro.Id, Hoje))!.Id.Should().NotBe(manual.Id);
        _db.ChangeTracker.Clear();
        (await pacotes.DoPacienteAsync(p.Id, Hoje)).Single().SaldoSessoes.Should().Be(8);
    }

    // ---------- A38: a compra do pacote não é o "preço da sessão" ----------

    [Fact]
    public async Task A38_compra_de_pacote_nao_vira_valor_sugerido_da_sessao()
    {
        var p = await PacienteAsync();
        await _financeiro.LancarAsync(Hoje.AddDays(-20), TipoLancamento.Entrada, "Sessão", 150,
            StatusLancamento.Realizado, FormaPagamento.Pix, pacienteId: p.Id);
        var pacotes = new PacoteService(_repo);
        var catalogo = await pacotes.SalvarCatalogoAsync(new PacoteCatalogo
        {
            Nome = "Pacote ficticio", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 1350m, ValidadeDias = 180
        });
        await pacotes.VenderAsync(p.Id, catalogo.Id, Hoje, 1350m, pagamento: PagamentoDaVenda.AVista(FormaPagamento.Pix));
        _db.Lancamentos.Should().Contain(l => l.Valor == 1350m && l.PacotePacienteId != null);

        (await _repo.UltimoRecebimentoDoPacienteAsync(p.Id))!.Valor.Should().Be(150m);
    }

    // ---------- A16: Fechar e conferir com repasse maior que o recebido ----------

    private static ItemRepasseElegivel GuiaPaga(string chave, decimal recebido, decimal repasse) => new(
        chave, OrigemItemRepasse.Convenio, NaturezaItemRepasse.Credito, ProfissionalId: 1, AtendimentoId: 1,
        CodigoFaturamentoId: 1, LancamentoReceitaId: 1, ItemEstornadoId: null, PacienteId: 1, Paciente: "Paciente Ficticio",
        DataAtendimento: new DateOnly(2026, 12, 1), ConvenioCodigo: "ficticio", ConvenioNome: "Convenio Ficticio",
        TipoGuia: null, Descricao: "Sessão", NumeroGuia: "990001", ReferenciaPagamento: null,
        DataRecebimento: new DateOnly(2026, 12, 5), ValorRecebido: recebido, RegraRepasseId: 1,
        RegraDescricao: "R$ 8.000,00 por guia", Valor: repasse, Bloqueio: BloqueioItemRepasse.Nenhum);

    [Fact]
    public void A16_fechamento_lista_as_guias_e_avisa_quando_o_repasse_passa_do_recebido()
    {
        var errada = new PreviaRepasseProfissional(1, "Profissional Ficticio", null,
            [GuiaPaga("a", 300m, 8000m), GuiaPaga("b", 300m, 8000m)], [], []);

        RepasseNaTela.GuiasDoFechamento(errada).Should().HaveCount(2);
        RepasseNaTela.AvisoAcimaDoRecebido(errada).Should()
            .Contain("2 guias têm repasse MAIOR").And.Contain("16.000,00").And.Contain("600,00 recebidos");

        var certa = new PreviaRepasseProfissional(1, "Profissional Ficticio", null,
            [GuiaPaga("a", 300m, 80m)], [], []);
        RepasseNaTela.AvisoAcimaDoRecebido(certa).Should().BeNull();
    }

    // ---------- A43: receitas automáticas "Sem categoria" e sem como trocar ----------

    [Fact]
    public async Task A43_receita_automatica_nasce_na_categoria_da_origem_e_a_categoria_pode_ser_trocada()
    {
        var p = await PacienteAsync();
        var pacoteCat = await _financeiro.CriarCategoriaAsync("pacote", "Venda de pacotes", TipoLancamento.Entrada);
        var outras = await _financeiro.CriarCategoriaAsync("E9", "Outras receitas", TipoLancamento.Entrada);
        var aluguel = await _financeiro.CriarCategoriaAsync("S1", "Aluguel", TipoLancamento.Saida);

        var pacotes = new PacoteService(_repo);
        var catalogo = await pacotes.SalvarCatalogoAsync(new PacoteCatalogo
        {
            Nome = "Pacote ficticio", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 500m, ValidadeDias = 180
        });
        await pacotes.VenderAsync(p.Id, catalogo.Id, Hoje, 500m, pagamento: PagamentoDaVenda.AVista(FormaPagamento.Pix));
        _db.Lancamentos.Single(l => l.PacotePacienteId != null).CategoriaFinanceiraId.Should().Be(pacoteCat.Id);

        // Lançamento manual sem vínculo continua "Sem categoria": esse a pessoa classifica.
        var manual = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Venda avulsa ficticia", 40,
            StatusLancamento.Realizado, FormaPagamento.Dinheiro);
        manual.CategoriaFinanceiraId.Should().BeNull();

        // E agora se classifica depois, com trilha.
        await _financeiro.TrocarCategoriaAsync(manual.Id, outras.Id, "hml.gerente");
        _db.ChangeTracker.Clear();
        _db.Lancamentos.Single(l => l.Id == manual.Id).CategoriaFinanceiraId.Should().Be(outras.Id);
        _db.Auditoria.Should().Contain(e => e.Acao == "LancamentoCategoriaTrocada" && e.Detalhe!.Contains("Sem categoria → Outras receitas"));

        // Categoria de saída numa entrada é recusada, com a frase dizendo por quê.
        await FluentActions.Awaiting(() => _financeiro.TrocarCategoriaAsync(manual.Id, aluguel.Id, "hml.gerente"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*Aluguel é de saída*entrada*");
    }

    [Fact]
    public void A43_codigo_da_origem_de_cada_lancamento_automatico()
    {
        Clinica.Domain.Regras.CategoriaPorOrigem.Codigo(new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, PacotePacienteId = 1 })
            .Should().Be("PACOTE");
        Clinica.Domain.Regras.CategoriaPorOrigem.Codigo(new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, CodigoFaturamentoId = 1 })
            .Should().Be("CONVENIO");
        Clinica.Domain.Regras.CategoriaPorOrigem.Codigo(new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, AtendimentoId = 1 })
            .Should().Be("PARTICULAR");
        Clinica.Domain.Regras.CategoriaPorOrigem.Codigo(new LancamentoFinanceiro { Tipo = TipoLancamento.Saida, AtendimentoId = 1 })
            .Should().BeNull();
        Clinica.Domain.Regras.CategoriaPorOrigem.Codigo(new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada })
            .Should().BeNull();
    }

    // ---------- A41: competência 31/12/9999 aceita numa conta a pagar ----------

    [Fact]
    public async Task A41_conta_com_competencia_longe_do_vencimento_e_recusada()
    {
        var contas = new ContasService(_repo);
        var venc = Hoje.AddDays(10);

        var ano9999 = () => contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel", 900m, venc,
            competencia: new DateOnly(9999, 12, 31));
        await ano9999.Should().ThrowAsync<InvalidOperationException>().WithMessage("*competência*confira o ano*");

        var trezeMeses = () => contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel", 900m, venc,
            competencia: venc.AddMonths(-13));
        await trezeMeses.Should().ThrowAsync<InvalidOperationException>().WithMessage("*mais de 12 meses do vencimento*");

        var semVencimento = () => contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel", 900m, default);
        await semVencimento.Should().ThrowAsync<InvalidOperationException>().WithMessage("*vencimento*");

        _db.Lancamentos.Should().BeEmpty();

        var ok = await contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel", 900m, venc,
            competencia: venc.AddMonths(-1));
        ok.Data.Should().Be(venc.AddMonths(-1));
        ContasDaTela.Contexto(ok).Should().Contain($"competência {venc.AddMonths(-1):MM}/{venc.AddMonths(-1).Year}");
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
