using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// Recebíveis de cartão (parcela 16).
///
/// O que estes testes protegem:
/// 1. **A conciliação é por DEPÓSITO, não por venda.** A adquirente deposita o lote do
///    dia; conferir venda a venda contra um extrato que traz um valor só nunca fecharia.
/// 2. **O líquido do depósito é bruto menos TAXA, sem imposto.** O imposto é recolhido
///    depois, por guia; descontá-lo aqui faria o número não bater com o extrato — que é
///    o único uso desta tela.
/// 3. **A data real é informada, não assumida como hoje.** A clínica confere o extrato na
///    segunda e o depósito caiu na sexta; gravar "hoje" transformaria todo depósito num
///    atraso de três dias, errando justamente a métrica que a tela mede.
/// </summary>
public class RecebiveisServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly RecebiveisService _recebiveis;
    private readonly FinanceiroService _financeiro;
    private readonly TaxaService _taxas;

    private static readonly DateOnly Hoje = new(2025, 9, 20);

    public RecebiveisServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _recebiveis = new RecebiveisService(_repo);
        _financeiro = new FinanceiroService(_repo);
        _taxas = new TaxaService(_repo);
    }

    private Task<TaxaCartao> CriarTaxaAsync(
        string adquirente, decimal percentual, int dias, ModalidadeCartao modalidade)
        => _taxas.SalvarAsync(new TaxaCartao
        {
            Adquirente = adquirente,
            Modalidade = modalidade,
            Percentual = percentual,
            DiasParaReceber = dias
        });

    /// <summary>Uma venda no crédito, com a taxa já aplicada — como o balcão a lança.</summary>
    private async Task<LancamentoFinanceiro> VenderNoCreditoAsync(
        decimal valor, DateOnly dia, string adquirente = "Stone")
    {
        var deducoes = await _taxas.CalcularAsync(
            valor, dia, FormaPagamento.CartaoCredito, adquirente);
        return await _financeiro.LancarAsync(
            dia, TipoLancamento.Entrada, "Sessão", valor,
            StatusLancamento.Realizado, FormaPagamento.CartaoCredito,
            deducoes: deducoes, adquirente: adquirente);
    }

    // ---------------- O que há para receber ----------------

    [Fact]
    public async Task Deposito_AgrupaAsVendasDoMesmoDiaEAdquirente()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(100m, Hoje);
        await VenderNoCreditoAsync(200m, Hoje);

        var depositos = await _recebiveis.EsperadosAsync(Hoje.AddDays(60));

        // A adquirente não deposita venda por venda: deposita o lote do dia.
        depositos.Should().ContainSingle();
        depositos[0].Adquirente.Should().Be("Stone");
        depositos[0].Previsao.Should().Be(Hoje.AddDays(30));
        depositos[0].Bruto.Should().Be(300m);
        depositos[0].Taxa.Should().Be(9m);
        depositos[0].Liquido.Should().Be(291m);
        depositos[0].Quantidade.Should().Be(2);
    }

    /// <summary>
    /// Homologação 21/12/2026: "HML Maquininha Ficticia" e "hml maquininha ficticia" viravam dois depósitos no mesmo
    /// dia. A grafia não muda a adquirente: o lote é um só, com o nome mais usado nas vendas dele.
    /// </summary>
    [Fact]
    public async Task Deposito_JuntaAMesmaAdquirenteEscritaDeJeitosDiferentes()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(100m, Hoje, "Stone");
        await VenderNoCreditoAsync(200m, Hoje, "stone");
        await VenderNoCreditoAsync(50m, Hoje, "Stone ");

        var depositos = await _recebiveis.EsperadosAsync(Hoje.AddDays(60));

        depositos.Should().ContainSingle();
        depositos[0].Adquirente.Should().Be("Stone");
        depositos[0].Quantidade.Should().Be(3);
        depositos[0].Bruto.Should().Be(350m);
    }

    [Theory]
    [InlineData("HML Maquininha Ficticia", "hml maquininha ficticia")]
    [InlineData("Maquininha Fictícia", "MAQUININHA  FICTICIA")]
    [InlineData(" Stone", "stone ")]
    public void A_chave_da_adquirente_ignora_maiuscula_acento_e_espaco(string um, string outro)
        => RecebiveisService.ChaveDaAdquirente(um).Should().Be(RecebiveisService.ChaveDaAdquirente(outro));

    [Fact]
    public void A_chave_da_adquirente_separa_adquirentes_de_verdade()
        => RecebiveisService.ChaveDaAdquirente("Stone").Should().NotBe(RecebiveisService.ChaveDaAdquirente("Cielo"));

    [Fact]
    public async Task Deposito_SeparaAdquirentesDiferentes()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await CriarTaxaAsync("Cielo", 4m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(100m, Hoje, "Stone");
        await VenderNoCreditoAsync(100m, Hoje, "Cielo");

        var depositos = await _recebiveis.EsperadosAsync(Hoje.AddDays(60));

        depositos.Should().HaveCount(2);
        depositos.Should().Contain(d => d.Adquirente == "Cielo" && d.Liquido == 96m);
        depositos.Should().Contain(d => d.Adquirente == "Stone" && d.Liquido == 97m);
    }

    [Fact]
    public async Task Deposito_OLiquidoNaoDescontaImposto()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);

        // Venda com imposto retido: o extrato da adquirente NÃO conhece esse imposto,
        // que é recolhido depois por guia. Descontá-lo aqui faria o número não bater.
        var deducoes = new DeducoesRecebimento(
            3m, 3m, 6m, 6m, Hoje.AddDays(30), "Stone");
        await _financeiro.LancarAsync(
            Hoje, TipoLancamento.Entrada, "Sessão", 100m,
            StatusLancamento.Realizado, FormaPagamento.CartaoCredito,
            deducoes: deducoes, adquirente: "Stone");

        var deposito = (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Single();

        deposito.Liquido.Should().Be(97m);
    }

    [Fact]
    public async Task Deposito_SemAdquirenteInformado_ContinuaVisivel()
    {
        var deducoes = new DeducoesRecebimento(null, null, null, null, Hoje.AddDays(30), null);
        await _financeiro.LancarAsync(
            Hoje, TipoLancamento.Entrada, "Sessão", 150m,
            StatusLancamento.Realizado, FormaPagamento.CartaoCredito, deducoes: deducoes);

        var depositos = await _recebiveis.EsperadosAsync(Hoje.AddDays(60));

        // O dinheiro continua sendo esperado — só não se sabe de quem. Sumir com ele
        // esconderia valor a receber.
        depositos.Should().ContainSingle().Which.Adquirente.Should().Be("(não informado)");
    }

    [Fact]
    public async Task DinheiroEPix_NaoEntram()
    {
        await _financeiro.LancarAsync(
            Hoje, TipoLancamento.Entrada, "Dinheiro", 100m,
            StatusLancamento.Realizado, FormaPagamento.Dinheiro);
        await _financeiro.LancarAsync(
            Hoje, TipoLancamento.Entrada, "Pix", 100m,
            StatusLancamento.Realizado, FormaPagamento.Pix);

        // Entram inteiros e na hora: não há o que esperar, e listá-los encheria a tela
        // de linhas sem ação.
        (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Should().BeEmpty();
    }

    [Fact]
    public async Task Cancelado_NaoEEsperado()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        await _financeiro.CancelarAsync(venda.Id, "estorno ao paciente");

        (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Should().BeEmpty();
    }

    /// <summary>
    /// Homologação 21/12/2026: a linha "Stone · 19/12 — 3 créditos" dizia quanto, e não de quem. O depósito traz os
    /// créditos que o compõem — a venda à vista inteira e a PARCELA da venda parcelada que cai naquele dia —, com o
    /// paciente, e os três valores deles somam exatamente a linha.
    /// </summary>
    [Fact]
    public async Task Deposito_abre_nas_vendas_com_paciente_parcela_e_valores_que_somam_a_linha()
    {
        var ana = new Paciente { Nome = "Ana Fictícia" };
        _db.Add(ana);
        await _db.SaveChangesAsync();
        var cai = Hoje.AddDays(30);
        var aVista = new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Data = Hoje.AddDays(-1), DataPagamento = Hoje.AddDays(-1),
            Descricao = "Venda no cartão", Valor = 200m, FormaPagamento = FormaPagamento.CartaoCredito, Adquirente = "Stone",
            ModalidadeCartao = ModalidadeCartao.CreditoAVista, Parcelas = 1, ValorTaxa = 6m, PrevisaoRecebimento = cai, PacienteId = ana.Id
        };
        var parcelado = new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Data = Hoje.AddDays(-3), DataPagamento = Hoje.AddDays(-3),
            Descricao = "Pacote de sessões — Bruno Fictício", Valor = 300m, FormaPagamento = FormaPagamento.CartaoCredito, Adquirente = "Stone",
            ModalidadeCartao = ModalidadeCartao.CreditoParcelado, Parcelas = 3, ValorTaxa = 15m, PrevisaoRecebimento = cai
        };
        _db.AddRange(aVista, parcelado);
        await _db.SaveChangesAsync();
        for (var i = 1; i <= 3; i++)
            _db.Add(new ParcelaRecebivelCartao { LancamentoFinanceiroId = parcelado.Id, Numero = i, Previsao = cai.AddMonths(i - 1), Bruto = 100m, Taxa = 5m });
        await _db.SaveChangesAsync();

        var deposito = (await _recebiveis.EsperadosAsync(cai)).Single();

        deposito.Quantidade.Should().Be(2);
        deposito.Creditos.Should().HaveCount(2);
        deposito.Creditos.Sum(c => c.Bruto).Should().Be(deposito.Bruto);
        deposito.Creditos.Sum(c => c.Taxa).Should().Be(deposito.Taxa);
        deposito.Creditos.Sum(c => c.Liquido).Should().Be(deposito.Liquido);

        // Da venda mais antiga para a mais nova: a parcela 1 de 3 do pacote (vendido antes), depois a venda da Ana.
        var parcela = deposito.Creditos[0];
        parcela.Venda.Should().Be(Hoje.AddDays(-3));
        parcela.Parcela.Should().Be(1);
        parcela.DeParcelas.Should().Be(3);
        parcela.Paciente.Should().BeNull();
        (parcela.Bruto, parcela.Taxa, parcela.Liquido).Should().Be((100m, 5m, 95m));
        RecebiveisNaTela.ParcelaDoCredito(parcela).Should().Be("parcela 1 de 3");
        RecebiveisNaTela.QuemDoCredito(parcela).Should().Be("Pacote de sessões — Bruno Fictício");

        var venda = deposito.Creditos[1];
        venda.Venda.Should().Be(Hoje.AddDays(-1));
        venda.Paciente.Should().Be("Ana Fictícia");
        (venda.Bruto, venda.Taxa, venda.Liquido).Should().Be((200m, 6m, 194m));
        RecebiveisNaTela.ParcelaDoCredito(venda).Should().Be("à vista");
        RecebiveisNaTela.QuemDoCredito(venda).Should().Be("Venda no cartão · Ana Fictícia");
    }

    /// <summary>O depósito que já caiu abre do mesmo jeito: é lá que se acha a venda de uma confirmação errada.</summary>
    [Fact]
    public async Task Deposito_confirmado_tambem_traz_os_creditos_com_o_paciente()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var ana = new Paciente { Nome = "Ana Fictícia" };
        _db.Add(ana);
        await _db.SaveChangesAsync();
        var venda = await VenderNoCreditoAsync(100m, Hoje);
        var gravada = await _db.Lancamentos.SingleAsync(l => l.Id == venda.Id);
        gravada.PacienteId = ana.Id;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(30));

        var confirmado = (await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(31))).Single();

        var credito = confirmado.Creditos.Should().ContainSingle().Subject;
        credito.Paciente.Should().Be("Ana Fictícia");
        credito.Liquido.Should().Be(confirmado.Liquido);
    }

    // ---------------- O atraso ----------------

    [Fact]
    public async Task Atrasado_EODepositoQuePassouDaDataENaoCaiu()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(500m, Hoje.AddDays(-40));  // previsto para 10 dias atrás
        await VenderNoCreditoAsync(300m, Hoje.AddDays(-10));  // previsto para daqui a 20

        var atrasados = await _recebiveis.AtrasadosAsync(Hoje);

        atrasados.Should().ContainSingle();
        atrasados[0].Previsao.Should().Be(Hoje.AddDays(-10));
        atrasados[0].Liquido.Should().Be(485m);
    }

    [Fact]
    public async Task Atrasado_ApareceMesmoForaDoPeriodoConsultado()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(500m, Hoje.AddDays(-60));

        // Esconder o problema porque ele é antigo é esconder justamente o que importa.
        var esperados = await _recebiveis.EsperadosAsync(Hoje);

        esperados.Should().ContainSingle();
        esperados[0].Atrasado(Hoje).Should().BeTrue();
    }

    [Fact]
    public async Task VenceHoje_NaoEstaAtrasado()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(100m, Hoje.AddDays(-30));

        (await _recebiveis.AtrasadosAsync(Hoje)).Should().BeEmpty();
    }

    [Fact]
    public async Task Resumo_SeparaOAtrasadoDoQueAindaVaiCair()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(1000m, Hoje.AddDays(-40)); // atrasado
        await VenderNoCreditoAsync(2000m, Hoje.AddDays(-5));  // cai daqui a 25

        var r = await _recebiveis.ResumoAsync(Hoje, Hoje.AddDays(60));

        r.LiquidoAtrasado.Should().Be(970m);
        r.LiquidoAVencer.Should().Be(1940m);
        r.QuantidadeAtrasada.Should().Be(1);
        r.TemAtraso.Should().BeTrue();
        r.ProximoDeposito.Should().Be(Hoje.AddDays(25));
        r.Total.Should().Be(2910m);
    }

    [Fact]
    public async Task Resumo_SemRecebivel_NaoTemProximoDeposito()
    {
        var r = await _recebiveis.ResumoAsync(Hoje, Hoje.AddDays(60));

        r.Total.Should().Be(0m);
        r.ProximoDeposito.Should().BeNull();
        r.TemAtraso.Should().BeFalse();
    }

    // ---------------- A confirmação ----------------

    [Fact]
    public async Task Confirmar_TiraODepositoDaEspera()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        await VenderNoCreditoAsync(100m, Hoje);
        await VenderNoCreditoAsync(200m, Hoje);

        var deposito = (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Single();
        var n = await _recebiveis.ConfirmarAsync(
            deposito.LancamentoIds, Hoje.AddDays(31), "ana");

        n.Should().Be(2);
        (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Should().BeEmpty();
    }

    [Fact]
    public async Task Confirmar_GuardaADataREALEPreservaAPrevista()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        // Caiu três dias depois do previsto — a divergência É o registro do atraso.
        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(33));

        var gravado = await _repo.ObterLancamentoAsync(venda.Id);
        gravado!.RecebimentoConfirmadoEm.Should().Be(Hoje.AddDays(33));
        // Sobrescrever a previsão apagaria a prova de que houve atraso.
        gravado.PrevisaoRecebimento.Should().Be(Hoje.AddDays(30));
        gravado.RecebivelEmAberto.Should().BeFalse();
    }

    [Fact]
    public async Task Confirmar_DuasVezes_NaoReescreveAPrimeiraData()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(31));
        var segunda = await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(40));

        segunda.Should().Be(0);
        (await _repo.ObterLancamentoAsync(venda.Id))!
            .RecebimentoConfirmadoEm.Should().Be(Hoje.AddDays(31));
    }

    [Fact]
    public async Task Confirmar_SemIds_NaoFazNada()
    {
        (await _recebiveis.ConfirmarAsync([], Hoje)).Should().Be(0);
    }

    [Fact]
    public async Task Confirmar_GravaAuditoria()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(30), "joao");

        (await _repo.EventosAuditoriaAsync())
            .Should().Contain(e => e.Acao == "RecebimentoConfirmado" && e.Operador == "joao");
    }

    [Fact]
    public async Task Desfazer_DevolveORecebivelAEspera()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);
        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(31));

        var n = await _recebiveis.DesfazerConfirmacaoAsync([venda.Id], "ana");

        n.Should().Be(1);
        (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Should().ContainSingle();
        // Desfazer não apaga o lançamento: o dinheiro continua lançado no caixa.
        (await _repo.ObterLancamentoAsync(venda.Id))!.Valor.Should().Be(100m);
    }

    [Fact]
    public async Task Desfazer_OQueNuncaFoiConfirmado_NaoFazNada()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        (await _recebiveis.DesfazerConfirmacaoAsync([venda.Id])).Should().Be(0);
    }

    // ---------------- Os que já caíram (parcela 25) ----------------

    /// <summary>
    /// A lista dos confirmados existe para o desfazer ter porta: até a parcela 25,
    /// `DesfazerConfirmacaoAsync` era testado e nenhuma tela podia chamá-lo, porque
    /// nenhuma consulta devolvia o depósito já creditado.
    /// </summary>
    [Fact]
    public async Task Confirmados_AgrupamPorDepositoEGuardamAsDuasDatas()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var primeira = await VenderNoCreditoAsync(100m, Hoje);
        var segunda = await VenderNoCreditoAsync(200m, Hoje);

        // A adquirente atrasou dois dias: a previsão era Hoje+30 e o crédito caiu em +32.
        await _recebiveis.ConfirmarAsync([primeira.Id, segunda.Id], Hoje.AddDays(32));

        var confirmados = await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(60));

        confirmados.Should().ContainSingle();
        confirmados[0].Adquirente.Should().Be("Stone");
        confirmados[0].Creditado.Should().Be(Hoje.AddDays(32));
        confirmados[0].Previsto.Should().Be(Hoje.AddDays(30));
        confirmados[0].Quantidade.Should().Be(2);
        confirmados[0].Liquido.Should().Be(291m);

        // A previsão NÃO é sobrescrita pela confirmação: é ela que prova o atraso.
        confirmados[0].DiasDeAtraso.Should().Be(2);
    }

    /// <summary>Dois depósitos previstos para dias diferentes e confirmados no mesmo dia: desfazer um não pode desfazer o outro.</summary>
    [Fact]
    public async Task Confirmados_NoMesmoDiaMasDeLotesDiferentes_ContinuamDois()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var primeira = await VenderNoCreditoAsync(100m, Hoje);
        var segunda = await VenderNoCreditoAsync(200m, Hoje.AddDays(1));
        await _recebiveis.ConfirmarAsync([primeira.Id], Hoje.AddDays(32));
        await _recebiveis.ConfirmarAsync([segunda.Id], Hoje.AddDays(32));

        var confirmados = await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(60));
        confirmados.Select(d => (d.Bruto, d.DiasDeAtraso)).Should().Equal((200m, 1), (100m, 2));

        await _recebiveis.DesfazerConfirmacaoAsync(confirmados[0].LancamentoIds);
        (await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(60))).Should().ContainSingle().Which.Bruto.Should().Be(100m);
    }

    [Fact]
    public async Task Confirmados_NaoTrazemOQueAindaNaoCaiu()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var caiu = await VenderNoCreditoAsync(100m, Hoje);
        await VenderNoCreditoAsync(500m, Hoje);

        await _recebiveis.ConfirmarAsync([caiu.Id], Hoje.AddDays(30));

        var confirmados = await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(60));

        confirmados.Should().ContainSingle();
        confirmados[0].Bruto.Should().Be(100m);
    }

    [Fact]
    public async Task Confirmados_RecortamPelaDataDoCredito_NaoPelaDaVenda()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(30));

        // Quem procura o depósito está com o extrato na mão, e o extrato traz o dia em
        // que o dinheiro caiu — não o dia da venda.
        (await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(10))).Should().BeEmpty();
        (await _recebiveis.ConfirmadosAsync(Hoje.AddDays(29), Hoje.AddDays(31)))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Desfazer_TiraODepositoDaListaDosConfirmados()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);
        await _recebiveis.ConfirmarAsync([venda.Id], Hoje.AddDays(30));

        var confirmado = (await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(60))).Single();
        await _recebiveis.DesfazerConfirmacaoAsync(confirmado.LancamentoIds, "ana");

        (await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(60))).Should().BeEmpty();
        (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Should().ContainSingle();
    }

    // Homologação 11/12/2026, B7: "Caiu em" antes da venda era aceito e o crédito sumia das duas abas.
    [Theory]
    [InlineData(2020, 1, 1)]
    [InlineData(2025, 9, 19)]
    public async Task Deposito_antes_da_venda_e_recusado(int ano, int mes, int dia)
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);

        var acao = () => _recebiveis.ConfirmarAsync([venda.Id], new DateOnly(ano, mes, dia));

        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage("*antes da venda (20/09/2025)*");
        (await _recebiveis.EsperadosAsync(Hoje.AddDays(60))).Should().ContainSingle();
    }

    [Fact]
    public async Task Confirmacao_antiga_antes_da_venda_aparece_em_ja_cairam_para_ser_desfeita()
    {
        await CriarTaxaAsync("Stone", 3m, dias: 30, ModalidadeCartao.CreditoAVista);
        var venda = await VenderNoCreditoAsync(100m, Hoje);
        // Gravada antes da trava (como a de 01/01/2020 da homologação).
        venda.RecebimentoConfirmadoEm = new DateOnly(2020, 1, 1);
        _db.Update(venda);
        await _db.SaveChangesAsync();

        var confirmados = await _recebiveis.ConfirmadosAsync(Hoje, Hoje.AddDays(30));

        confirmados.Should().ContainSingle().Which.Creditado.Should().Be(new DateOnly(2020, 1, 1));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }
}
