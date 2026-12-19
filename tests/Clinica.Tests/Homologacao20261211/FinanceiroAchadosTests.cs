using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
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
[Collection(ColecaoDiagnostico.Nome)]
public class FinanceiroAchadosTests : IDisposable
{
    private readonly bool _semLogin = SessaoSemLogin.Zerar();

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

    // ---------- A39: recibo ao paciente pela guia que o convênio pagou ----------

    [Fact]
    public async Task A39_receita_do_convenio_nao_vira_recibo_ao_paciente()
    {
        var p = await PacienteAsync();
        var doConvenio = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Guia paga ficticia", 80,
            StatusLancamento.Realizado, FormaPagamento.Convenio, pacienteId: p.Id);
        DocumentoFinanceiroService.ReceitaDeConvenio(doConvenio).Should().BeTrue();
        var documentos = new DocumentoFinanceiroService(_repo);
        var recibo = () => documentos.EmitirReciboDoLancamentoAsync(doConvenio.Id);
        await recibo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*convênio*não há recibo*");

        var doPaciente = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Sessão", 120,
            StatusLancamento.Realizado, FormaPagamento.Pix, pacienteId: p.Id);
        DocumentoFinanceiroService.ReceitaDeConvenio(doPaciente).Should().BeFalse();
        (await documentos.EmitirReciboDoLancamentoAsync(doPaciente.Id)).Should().NotBeNull();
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

    // ---------- A22/A10: extrato OFX com vírgula decimal, FITID repetido e data fora do período ----------

    [Theory]
    [InlineData("-150.00", -150.00)]
    [InlineData("150,00", 150.00)]
    [InlineData("-1.250,00", -1250.00)]
    [InlineData("1,250.00", 1250.00)]
    [InlineData("1250", 1250)]
    public void A22_valor_do_ofx_com_virgula_ou_ponto(string texto, double esperado)
        => Clinica.Domain.LeitorOfx.LerValor(texto).Should().Be((decimal)esperado);

    [Fact]
    public void A10_A22_ofx_diz_o_que_ficou_de_fora()
    {
        var ofx = "<OFX><DTSTART>20261201<DTEND>20261210"
            + "<STMTTRN><DTPOSTED>20261202<TRNAMT>1.250,00<FITID>F1<MEMO>Pix</STMTTRN>"
            + "<STMTTRN><DTPOSTED>20261202<TRNAMT>1.250,00<FITID>F1<MEMO>Pix</STMTTRN>"
            + "<STMTTRN><DTPOSTED>20261203<TRNAMT>12,5,0<FITID>F2<MEMO>Pix</STMTTRN>"
            + "<STMTTRN><DTPOSTED>20261220<TRNAMT>80.00<FITID>F3<MEMO>Pix</STMTTRN></OFX>";
        var extrato = Clinica.Domain.LeitorOfx.Ler(ofx);

        extrato.Linhas.Select(l => l.Valor).Should().Equal(1250m, 80m);
        extrato.Avisos.Should().Contain(a => a.Contains("1 linha não pôde ser lida") && a.Contains("12,5,0"));
        extrato.Avisos.Should().Contain(a => a.Contains("1 linha repetida"));
        extrato.Avisos.Should().Contain(a => a.Contains("fora do período"));
    }

    // ---------- A29: Adiar 7 dias a partir do vencimento ----------

    [Fact]
    public async Task A29_adiar_soma_ao_vencimento_futuro_e_a_hoje_quando_vencida()
    {
        ContasService.NovoVencimentoAoAdiar(Hoje.AddDays(30), Hoje, 7).Should().Be(Hoje.AddDays(37));
        ContasService.NovoVencimentoAoAdiar(Hoje.AddDays(-3), Hoje, 7).Should().Be(Hoje.AddDays(7));

        var contas = new ContasService(_repo);
        var conta = await contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel", 900m, Hoje.AddDays(30));
        (await contas.AdiarAsync(conta.Id, 7, "hml.gerente")).Should().Be(Hoje.AddDays(37));
        _db.Auditoria.Should().Contain(a => a.Acao == "ContaReagendada" && a.Detalhe!.Contains(Hoje.AddDays(30).ToString("dd/MM/yyyy")));
    }

    // ---------- A23/A24: pacote — parcela antes da venda, sessão antes da compra ----------

    [Fact]
    public async Task A23_A24_parcela_antes_da_venda_e_sessao_antes_da_compra_sao_recusadas()
    {
        var p = await PacienteAsync();
        var pacotes = new PacoteService(_repo);
        var catalogo = await pacotes.SalvarCatalogoAsync(new PacoteCatalogo
        {
            Nome = "Pacote ficticio", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 900m, ValidadeDias = 180
        });
        var pacote = await pacotes.VenderAsync(p.Id, catalogo.Id, Hoje.AddDays(-2), 900m,
            pagamento: PagamentoDaVenda.APrazo(3, Hoje.AddDays(28)));
        var parcela = _db.Lancamentos.AsNoTracking().First(l => l.PacotePacienteId == pacote.Id && l.Status == StatusLancamento.Previsto);

        var recepcao = () => new PagamentosRecepcaoService(_repo, new TaxaService(_repo))
            .ReceberAsync(p.Id, parcela.Id, parcela.Valor, new DateOnly(2020, 1, 1), FormaPagamento.Pix, "hml.recepcao");
        await recepcao.Should().ThrowAsync<InvalidOperationException>().WithMessage("*anterior à venda do pacote*");

        var financeiro = () => _financeiro.RealizarAsync(parcela.Id, new DateOnly(2020, 1, 1), FormaPagamento.Pix);
        await financeiro.Should().ThrowAsync<InvalidOperationException>().WithMessage("*anterior à venda do pacote*");

        var sessao = () => pacotes.ConsumirAsync(pacote.Id, Hoje.AddDays(-3));
        await sessao.Should().ThrowAsync<InvalidOperationException>().WithMessage("*compra do pacote*");
        (await pacotes.ConsumirAsync(pacote.Id, Hoje.AddDays(-2))).Should().NotBeNull();
    }

    // ---------- A8: Novo lançamento "Realizado" no futuro ----------

    [Fact]
    public async Task A8_lancamento_realizado_no_futuro_ou_sem_data_e_recusado()
    {
        var futuro = () => _financeiro.LancarAsync(Hoje.AddDays(1), TipoLancamento.Entrada, "Sessão", 100m, StatusLancamento.Realizado, FormaPagamento.Pix);
        await futuro.Should().ThrowAsync<InvalidOperationException>().WithMessage("*data*");
        // Sessão futura paga hoje na marcação: competência no futuro, dinheiro movido hoje.
        (await _financeiro.LancarAsync(Hoje.AddDays(4), TipoLancamento.Entrada, "Sessão", 100m, StatusLancamento.Realizado,
            FormaPagamento.Pix, dataPagamento: Hoje)).Status.Should().Be(StatusLancamento.Realizado);
        var pagoNoFuturo = () => _financeiro.LancarAsync(Hoje.AddDays(4), TipoLancamento.Entrada, "Sessão", 100m,
            StatusLancamento.Realizado, FormaPagamento.Pix, dataPagamento: Hoje.AddDays(2));
        await pagoNoFuturo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*pagamento*");
        var vazia =() => _financeiro.LancarAsync(default, TipoLancamento.Entrada, "Sessão", 100m, StatusLancamento.Previsto);
        await vazia.Should().ThrowAsync<InvalidOperationException>().WithMessage("*data*");
        (await _financeiro.LancarAsync(Hoje.AddDays(10), TipoLancamento.Entrada, "Sessão", 100m, StatusLancamento.Previsto))
            .Status.Should().Be(StatusLancamento.Previsto);
    }

    // ---------- A2: o mesmo número de guia em atendimentos diferentes ----------

    private async Task<int> CodigoAbertoAsync(string nome, Convenio convenio)
    {
        var p = new Paciente { Nome = nome, Convenio = convenio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, new DateOnly(2026, 7, 10), ModalidadeAtendimento.AcupunturaSimples);
        return r.Atendimento.Codigos.First().Id;
    }

    [Fact]
    public async Task A2_baixa_com_numero_ja_usado_em_outra_guia_avisa_e_grava()
    {
        var fat = new FaturamentoService(_repo);
        var primeira = await CodigoAbertoAsync("Ficticio Um", Convenio.UnimedIntercambio);
        var segunda = await CodigoAbertoAsync("Ficticio Dois", Convenio.UnimedIntercambio);
        var outroConvenio = await CodigoAbertoAsync("Ficticio Tres", Convenio.Personalizado);

        (await fat.DarBaixaAsync(primeira, new DateOnly(2026, 7, 11), "111222333", "hml.gerente", null)).Should().BeNull();
        var aviso = await fat.DarBaixaAsync(segunda, new DateOnly(2026, 7, 11), "111222333", "hml.gerente", null);
        aviso.Should().Contain("111222333").And.Contain("Ficticio Um").And.Contain("10/07/2026");
        (await _repo.ObterCodigoAsync(segunda))!.Baixado.Should().BeTrue("é aviso, não recusa");

        // Convênio diferente tem numeração própria: não avisa.
        (await fat.DarBaixaAsync(outroConvenio, new DateOnly(2026, 7, 11), "111222333", "hml.gerente", null)).Should().BeNull();

        PainelPendenciasFaturamento.AvisoDoLote(2, [], ["Guia X: " + aviso])
            .Should().StartWith("2 guia(s) baixada(s). 1 guia(s) baixada(s) com número que já está em outra guia");
    }

    // ---------- A3: rodada com data futura perdia os números digitados ----------

    [Fact]
    public void A3_data_da_baixa_errada_e_recusada_antes_de_gravar_e_sem_restante_nao_diz_que_processou()
    {
        var comNumero = new List<LinhaDaRodada> { new() { CodigoId = 1, Descricao = "Guia 1", Situacao = "", NumeroGuia = "123" } };
        var semNumero = new List<LinhaDaRodada> { new() { CodigoId = 1, Descricao = "Guia 1", Situacao = "" } };

        DecisoesDaRodada.ImpedimentoDaData(comNumero, new DateOnly(2030, 1, 1)).Should().Contain("nada foi gravado");
        DecisoesDaRodada.ImpedimentoDaData(comNumero, new DateOnly(1999, 1, 1)).Should().Contain("nada foi gravado");
        DecisoesDaRodada.ImpedimentoDaData(comNumero, Hoje).Should().BeNull();
        DecisoesDaRodada.ImpedimentoDaData(semNumero, new DateOnly(2030, 1, 1)).Should().BeNull();

        DecisoesDaRodada.ResumoDasFalhas(["• Guia 1: x", "• Guia 2: y"], decididas: 2).Should().Contain("Nada foi gravado").And.NotContain("O restante");
        DecisoesDaRodada.ResumoDasFalhas(["• Guia 1: x"], decididas: 3).Should().Contain("O restante foi processado");
    }

    // ---------- A27: Pix de R$ 0,00 e acima do limite do BR Code ----------

    [Fact]
    public void A27_pix_que_arredonda_para_zero_ou_passa_do_limite_e_recusado()
    {
        var pix = new PixService();
        var zero = () => pix.Gerar("ficticio@exemplo.com", "Clinica Ficticia", "Rio", 0.001m);
        zero.Should().Throw<InvalidOperationException>().WithMessage("*R$ 0,00*");
        var grande = () => pix.Gerar("ficticio@exemplo.com", "Clinica Ficticia", "Rio", 99_999_999_999m);
        grande.Should().Throw<InvalidOperationException>().WithMessage("*máximo*");
        pix.Gerar("ficticio@exemplo.com", "Clinica Ficticia", "Rio", PixService.ValorMaximo).CopiaECola.Should().Contain("5413" + "9999999999.99");
        pix.Gerar("ficticio@exemplo.com", "Clinica Ficticia", "Rio", 0.01m).CopiaECola.Should().Contain("54040.01");
    }

    // ---------- A17/A28: convênio sem nome duplicando "Personalizado"; TUSS com letras ----------

    [Fact]
    public void A17_A28_convenio_sem_nome_que_repete_outro_e_tuss_fora_do_padrao_sao_recusados()
    {
        var existente = new ConvenioCadastro { Codigo = "personalizado", Nome = ConvenioInfo.NomeExibicaoPadrao(Convenio.Personalizado), Familia = Convenio.Personalizado };
        var semNome = new ConvenioCadastro { Codigo = "novo-1", Nome = "", Familia = Convenio.Personalizado };
        ConfiguracoesFaturamentoNaTela.ConferirAntesDeSalvar([existente, semNome], [], [])
            .Should().Contain("mesmo nome");

        var tuss = new Dictionary<TipoCodigo, string?> { [TipoCodigo.Acupuntura] = "abc", [TipoCodigo.Consulta] = new string('1', 40) };
        ConfiguracoesFaturamentoNaTela.ConferirAntesDeSalvar([], [], [], tuss)
            .Should().Contain("8 números").And.Contain("Acupuntura").And.Contain("Consulta");
        ConfiguracoesFaturamentoNaTela.ConferirAntesDeSalvar([], [], [],
            new Dictionary<TipoCodigo, string?> { [TipoCodigo.Acupuntura] = "31601014", [TipoCodigo.Consulta] = "" })
            .Should().BeNull();
    }

    // ---------- A25: pacote de 99999 sessões válido por 273 anos ----------
    // Os tetos são os de TetosDoParticular (R1-A12/A13 da Recepção, #53): um lugar só.

    [Fact]
    public async Task A25_pacote_com_sessoes_ou_validade_absurdas_e_recusado()
    {
        var pacotes = new PacoteService(_repo);
        var sessoes = () => pacotes.SalvarCatalogoAsync(new PacoteCatalogo { Nome = "HML muitas", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 99999, Valor = 100, ValidadeDias = 90 });
        await sessoes.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no máximo 200 sessões*");
        var validade = () => pacotes.SalvarCatalogoAsync(new PacoteCatalogo { Nome = "HML longo", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 100, ValidadeDias = 99999 });
        await validade.Should().ThrowAsync<InvalidOperationException>().WithMessage("*5 anos*");
        (await pacotes.SalvarCatalogoAsync(new PacoteCatalogo { Nome = "HML normal", Tipo = TipoPacote.Sessoes, SessoesIncluidas = 10, Valor = 100, ValidadeDias = 365 }))
            .Id.Should().BeGreaterThan(0);
    }

    // ---------- A31: duas regras de repasse iguais valendo no mesmo período ----------

    [Fact]
    public async Task A31_regra_de_repasse_igual_e_sobreposta_e_recusada_e_o_reajuste_continua()
    {
        var medica = new Profissional { Nome = "Dra. Teste HML" };
        _db.Profissionais.Add(medica);
        await _db.SaveChangesAsync();
        var repasse = new RepasseService(_repo);
        RegraRepasse Regra(decimal valor, DateOnly de) => new()
        {
            ProfissionalId = medica.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor,
            ConvenioCodigo = "particular", VigenteDe = de, Ativa = true
        };

        var primeira = await repasse.SalvarRegraAsync(Regra(80, new DateOnly(2026, 1, 1)), "hml.gerente");
        var repetida = () => repasse.SalvarRegraAsync(Regra(90, new DateOnly(2026, 1, 1)), "hml.gerente");
        await repetida.Should().ThrowAsync<InvalidOperationException>().WithMessage("*regra igual*Reajuste*");

        // Outro convênio não conflita; o reajuste encerra a anterior e não é barrado.
        var outroConvenio = Regra(90, new DateOnly(2026, 1, 1));
        outroConvenio.ConvenioCodigo = "UnimedPadrao";
        await repasse.SalvarRegraAsync(outroConvenio, "hml.gerente");
        await repasse.ReajustarRegraAsync(primeira.Id, 90, null, new DateOnly(2026, 6, 1), "hml.gerente");
    }

    // ---------- D82 (PR 108): regra que paga tem convênio do cadastro ----------

    [Fact]
    public async Task D82_regra_ativa_com_convenio_fora_do_cadastro_e_recusada_e_a_do_cadastro_grava_o_codigo_dele()
    {
        var medica = new Profissional { Nome = "Dra. Teste HML" };
        _db.Profissionais.Add(medica);
        await _db.SaveChangesAsync();
        var repasse = new RepasseService(_repo);
        RegraRepasse Regra(string convenio, TipoCodigo? tipo = TipoCodigo.Consulta, bool ativa = true) => new()
        {
            ProfissionalId = medica.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 70,
            ConvenioCodigo = convenio, TipoGuia = tipo, VigenteDe = new DateOnly(2026, 12, 1), Ativa = ativa
        };

        // O texto que o atalho gravava (D82) não é convênio nenhum.
        await FluentActions.Awaiting(() => repasse.SalvarRegraAsync(Regra("_preConvenio"), "hml.gerente"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*_preConvenio*não está no cadastro*");
        (await _repo.RegrasRepasseAsync(medica.Id)).Should().BeEmpty();

        // O código vem como a sessão o tem ("PARTICULAR"); a regra grava o do cadastro.
        (await repasse.SalvarRegraAsync(Regra("PARTICULAR"), "hml.gerente")).ConvenioCodigo.Should().Be(ConvenioCadastro.CodigoParticular);

        // Onde o particular do cadastro foi criado à mão com outro código, o particular do repasse continua valendo.
        _db.Convenios.Add(new ConvenioCadastro { Codigo = "PART", Nome = "Particular", Familia = Convenio.Personalizado, Ativo = true });
        await _db.SaveChangesAsync();
        (await repasse.SalvarRegraAsync(Regra("PARTICULAR", tipo: null), "hml.gerente")).ConvenioCodigo.Should().Be(RegraDoRepasse.CodigoParticular);

        // A regra errada que já existe ainda sai de cena: desativada, ela grava.
        (await repasse.SalvarRegraAsync(Regra("_preConvenio", ativa: false), "hml.gerente")).Ativa.Should().BeFalse();
    }

    // ---------- A14 / A36: Caixa e Fluxo de caixa pela mesma data ----------

    [Fact]
    public async Task A14_parcela_que_vence_meses_depois_sai_do_mes_atual_e_aparece_na_projecao()
    {
        var mesQueVem = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(2).AddDays(9);
        var parcela = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Parcela ficticia 3/3", 300,
            StatusLancamento.Previsto, dataVencimento: mesQueVem);

        var inicioMes = new DateOnly(Hoje.Year, Hoje.Month, 1);
        (await _repo.LancamentosNoPeriodoAsync(inicioMes, inicioMes.AddMonths(1).AddDays(-1)))
            .Should().NotContain(l => l.Id == parcela.Id, "o previsto entra no mês do vencimento, não no da competência");
        (await _repo.LancamentosNoPeriodoAsync(new DateOnly(mesQueVem.Year, mesQueVem.Month, 1), mesQueVem))
            .Should().Contain(l => l.Id == parcela.Id);

        var fluxo = new FluxoCaixaService(_repo);
        var semFuturo = await fluxo.ProjecaoAsync(Hoje, 2);
        semFuturo.Sum(m => m.EntradasPrevistas).Should().Be(0);
        var comFuturo = await fluxo.ProjecaoAsync(Hoje, 2, mesesAFrente: 3);
        comFuturo.Should().HaveCount(5);
        comFuturo.Single(m => m.Ano == mesQueVem.Year && m.Mes == mesQueVem.Month).EntradasPrevistas.Should().Be(300);
    }

    [Fact]
    public async Task A36_cartao_por_categoria_soma_o_mesmo_que_a_tabela_mes_a_mes()
    {
        var mesPassado = new DateOnly(Hoje.Year, Hoje.Month, 1).AddMonths(-1);
        // Competência no mês passado, paga neste: a tabela a põe neste mês; o cartão também.
        await _financeiro.LancarAsync(mesPassado.AddDays(4), TipoLancamento.Entrada, "Sessão ficticia", 200,
            StatusLancamento.Realizado, dataPagamento: Hoje, formaPagamento: FormaPagamento.Pix);
        await _financeiro.LancarAsync(mesPassado.AddDays(5), TipoLancamento.Entrada, "Sessão ficticia 2", 50,
            StatusLancamento.Realizado, dataPagamento: mesPassado.AddDays(5), formaPagamento: FormaPagamento.Pix);

        var fluxo = new FluxoCaixaService(_repo);
        var inicio = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var categorias = await fluxo.PorCategoriaAsync(inicio, inicio.AddMonths(1).AddDays(-1));
        var mes = (await fluxo.ProjecaoAsync(Hoje, 1)).Single();

        categorias.Where(c => c.Tipo == TipoLancamento.Entrada).Sum(c => c.Total).Should().Be(200).And.Be(mes.EntradasRealizadas);
    }

    // ---------- A34 (volta no D83): a regra do atalho começa no dia da sessão sem regra ----------

    [Fact]
    public async Task A34_regra_que_comeca_depois_da_sessao_nao_a_alcanca_e_a_do_atalho_tira_o_grupo_de_sessoes_sem_regra()
    {
        var mes = new DateOnly(2026, 11, 1);
        var dia = new DateOnly(2026, 11, 20);
        var medica = new Profissional { Nome = "Dra. Teste HML" };
        var paciente = new Paciente { Nome = "Paciente Ficticio", Convenio = Convenio.Amil, ConvenioCodigo = "Amil" };
        _db.AddRange(medica, paciente);
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Amil", Tipo = TipoCodigo.Consulta, Valor = 120m });
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = dia.ToDateTime(new TimeOnly(14, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Consulta, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = dia, Status = StatusCodigo.Baixado, DataBaixa = dia
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = medica.Id, AtendimentoId = atendimento.Id,
            DataHora = dia.ToDateTime(new TimeOnly(14, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        await _db.SaveChangesAsync();
        var repasse = new RepasseService(_repo);
        async Task<IReadOnlyList<SessoesSemRegraDoMedico>> SemRegraAsync() => SessoesSemRegraNaTela.Agrupar(await repasse.DoMesAsync(mes));

        var grupo = (await SemRegraAsync()).Single().Convenios.Single();
        grupo.PrimeiraSessao.Should().Be(dia);

        RegraRepasse Regra(DateOnly de, int id = 0) => new()
        {
            Id = id, ProfissionalId = medica.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 80,
            ConvenioCodigo = grupo.ConvenioCodigo, TipoGuia = grupo.Tipo, VigenteDe = de, Ativa = true
        };

        // A regra que começa "hoje" (11/12, o dia da homologação) não alcança a sessão de 20/11: o grupo continua.
        var deHoje = await repasse.SalvarRegraAsync(Regra(new DateOnly(2026, 12, 11)), "hml.gerente");
        (await SemRegraAsync()).Should().ContainSingle();

        // Começando na primeira sessão do grupo, como o atalho abre, a sessão entra no repasse e o grupo sai.
        await repasse.SalvarRegraAsync(Regra(grupo.PrimeiraSessao, deHoje.Id), "hml.gerente");
        (await SemRegraAsync()).Should().BeEmpty();
        (await repasse.DoMesAsync(mes)).Single().Itens.Single().Valor.Should().Be(80m);
    }

    // ---------- A35: dinheiro em dia já conferido ----------

    [Fact]
    public void A35_recusa_do_dia_conferido_diz_o_que_fazer_conforme_quem_tenta()
    {
        var dia = new DateOnly(2026, 12, 10);
        FechamentoCaixaService.RecusaDiaConferido(dia, podeReabrir: true).Should().Contain("Reabra o dia");
        FechamentoCaixaService.RecusaDiaConferido(dia, podeReabrir: false)
            .Should().Contain("Peça ao gerente").And.Contain("Pix ou cartão").And.NotContain("Reabra o dia");
    }

    // ---------- Detalhes (D) ----------

    [Fact]
    public void D1_plural_dos_dias_sem_parentese()
    {
        PainelPendenciasFaturamento.Dias(1).Should().Be("1 dia");
        PainelPendenciasFaturamento.Dias(21).Should().Be("21 dias");
    }

    [Fact]
    public async Task D11_D30_D37_vigencia_invertida_diz_qual_data_esta_errada()
    {
        var acao = () => new PrecoParticularService(_repo).SalvarAsync(new PrecoParticular
        {
            ModalidadeCodigo = "acupuntura", Valor = 1, VigenteDe = new DateOnly(2027, 12, 31), VigenteAte = new DateOnly(2027, 1, 1)
        });
        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage("A data final (Até) está antes da inicial (Vigente de)*");
    }

    [Fact]
    public void D8_reapresentada_mostra_a_data_da_reapresentacao_e_nao_a_da_glosa()
    {
        var codigo = new CodigoFaturamento { Glosa = StatusGlosa.Glosada, DataGlosa = new DateOnly(2026, 5, 5) };
        new GlosaNaTela(codigo, "", null, null, NivelUrgencia.Verde).QuandoDaSituacao.Should().Be("glosada em 05/05/2026");
        codigo.Reapresentar(new DateOnly(2026, 12, 11));
        new GlosaNaTela(codigo, "", null, null, NivelUrgencia.Verde).QuandoDaSituacao.Should().Be("reapresentada em 11/12/2026");
    }

    [Fact]
    public void D19_receita_da_guia_usa_o_nome_de_exibicao_do_convenio()
    {
        CatalogoConvenios.Nome(null, Convenio.UnimedPadrao).Should().NotBe(nameof(Convenio.UnimedPadrao));
    }

    [Theory]
    [InlineData("nao-e-email", false)]
    [InlineData("a@b", false)]
    [InlineData("contato @clinica.com", false)]
    [InlineData("contato@clinica.exemplo", true)]
    [InlineData("", true)]
    public void D22_email_da_clinica_precisa_parecer_email(string email, bool serve)
        => (ConfiguracoesFaturamentoNaTela.CriticarEmail(email) is null).Should().Be(serve);

    // ---------- D10: Pix sem chave apontava para "Dados da clínica (no Gerente)" ----------

    [Fact]
    public void D10_pix_sem_chave_diz_o_caminho_da_tela_que_existe()
    {
        PixService.SemChaveCadastrada.Should().Contain("Configurações da clínica").And.Contain("Pix").And.NotContain("no Gerente");
    }

    // ---------- D39: lote só gerado mostrava "Glosadas 1" ----------

    [Fact]
    public void D39_lote_ainda_nao_enviado_nao_mostra_glosa()
    {
        LoteTiss Lote(StatusLoteTiss status) => new()
        {
            Status = status,
            Codigos = [new CodigoFaturamento { Glosa = StatusGlosa.Glosada }, new CodigoFaturamento()]
        };

        LoteTissService.GlosadasParaMostrar(Lote(StatusLoteTiss.Gerado)).Should().Be(0);
        LoteTissService.GlosadasParaMostrar(Lote(StatusLoteTiss.Enviado)).Should().Be(1);
        LoteTissService.GlosadasParaMostrar(Lote(StatusLoteTiss.Processado)).Should().Be(1);
    }

    // ---------- D54: item inativo continuava "abaixo do mínimo" ----------

    [Fact]
    public void D54_item_inativo_nao_pede_reposicao()
    {
        new SaldoItemEstoque(1, "Item ficticio", "un", 1, 5, Ativo: true, null).AbaixoDoMinimo.Should().BeTrue();
        new SaldoItemEstoque(1, "Item ficticio", "un", 1, 5, Ativo: false, null).AbaixoDoMinimo.Should().BeFalse();
    }

    // ---------- D55: dois itens com o mesmo código de barras ----------

    [Fact]
    public async Task D55_codigo_de_barras_repetido_e_recusado()
    {
        var estoque = new EstoqueService(_repo);
        var a = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Item A ficticio", Unidade = "un", Ativo = true, CodigoBarras = "7890000000017" }, "gerente");

        var segundo = () => estoque.SalvarItemAsync(new ItemEstoque { Nome = "Item B ficticio", Unidade = "un", Ativo = true, CodigoBarras = " 7890000000017 " }, "gerente");
        await segundo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*código de barras já pertence*");

        a.Nome = "Item A ficticio (editado)";
        await estoque.SalvarItemAsync(a, "gerente"); // o próprio item, com o mesmo código, grava
    }

    [Fact]
    public async Task D55_espacos_no_meio_do_codigo_de_barras_nao_escapam_da_conferencia()
    {
        // Retestes de 11/12/2026: "789 0000 000017" passava como outro código.
        var estoque = new EstoqueService(_repo);
        var a = await estoque.SalvarItemAsync(new ItemEstoque { Nome = "Item C ficticio", Unidade = "un", Ativo = true, CodigoBarras = "789 0000\t000024" }, "gerente");
        a.CodigoBarras.Should().Be("7890000000024");

        var segundo = () => estoque.SalvarItemAsync(new ItemEstoque { Nome = "Item D ficticio", Unidade = "un", Ativo = true, CodigoBarras = "7890 000 000 024" }, "gerente");
        await segundo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*código de barras já pertence*");

        EstoqueService.NormalizarCodigoBarras("   ").Should().BeNull();
        EstoqueService.NormalizarCodigoBarras(" 78 90 ").Should().Be("7890");
    }

    // ---------- D42 (retestes): "50 reais" dizia "Informe um valor maior que zero" ----------

    [Theory]
    [InlineData("50 reais", "Valor não reconhecido. Use só números, como 1.250,00.")]
    [InlineData("abc", "Valor não reconhecido. Use só números, como 1.250,00.")]
    [InlineData("", "Informe o valor.")]
    [InlineData("0", "O valor precisa ser maior que zero.")]
    [InlineData("-5", "O valor precisa ser maior que zero.")]
    [InlineData("1 250,00", null)]
    [InlineData("150,00", null)]
    public void D42_frase_diz_por_que_o_valor_foi_recusado(string texto, string? frase)
        => LeituraDeValores.RecusaDoValor(texto, "1.250,00").Should().Be(frase);

    // ---------- D58 (retestes): período invertido virava "Não foi possível verificar os materiais" ----------

    [Fact]
    public void D58_periodo_dos_materiais_e_conferido_antes_da_leitura()
    {
        var hoje = new DateOnly(2026, 12, 11);
        TelaDoEstoque.RecusaDoPeriodoMateriais(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 1), hoje)
            .Should().Contain("data final (Até)").And.Contain("antes da inicial");
        TelaDoEstoque.RecusaDoPeriodoMateriais(new DateOnly(1999, 12, 1), new DateOnly(2026, 12, 1), hoje)
            .Should().NotBeNull();
        TelaDoEstoque.RecusaDoPeriodoMateriais(null, new DateOnly(2026, 12, 1), hoje).Should().NotBeNull();
        TelaDoEstoque.RecusaDoPeriodoMateriais(new DateOnly(2026, 9, 1), new DateOnly(2026, 12, 11), hoje)
            .Should().Be("Escolha um período de até 93 dias (o escolhido tem 102).");
        TelaDoEstoque.RecusaDoPeriodoMateriais(new DateOnly(2026, 9, 10), new DateOnly(2026, 12, 11), hoje).Should().BeNull(); // 93 dias
        TelaDoEstoque.RecusaDoPeriodoMateriais(hoje, hoje, hoje).Should().BeNull();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
