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
/// O leitor único do dinheiro da Gestão (Contas a pagar/receber, dez/2026): o que está em aberto, o que entra e sai, o
/// "Fechar o mês" e a glosa do convênio. Fluxo, nunca saldo.
/// </summary>
public class ResumoDoDinheiroTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 17);
    private static readonly DateOnly Novembro = new(2026, 11, 1);
    private static readonly Dictionary<string, PrazoDePagamento> SemPrazos = [];
    private static readonly HashSet<int> SemRepasse = [];

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly DemonstrativosService _demonstrativos;
    private readonly ResumoDoDinheiro _resumo;
    private readonly FechamentoDoMesService _fechamento;

    public ResumoDoDinheiroTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.Convenios.Add(new ConvenioCadastro { Codigo = "Unimed", Nome = "Unimed Costa do Sol", Familia = Convenio.UnimedPadrao, Ativo = true });
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 100m });
        _db.SaveChanges();
        _repo = new ClinicaRepositorio(_db);
        var precos = new PrecoConvenioService(_repo);
        var parametros = new ParametrosService(_repo);
        _demonstrativos = new DemonstrativosService(_repo, precos, new PrevisaoDeRecebimentoService(_repo, precos, parametros), new FinanceiroService(_repo));
        _resumo = new ResumoDoDinheiro(_repo, _demonstrativos, parametros);
        _fechamento = new FechamentoDoMesService(_repo, _resumo);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    // ---------------- Regras puras ----------------

    private static LancamentoFinanceiro Conta(int id, decimal valor, DateOnly? vence, TipoLancamento tipo = TipoLancamento.Saida, string? quem = "Light")
        => new() { Id = id, Tipo = tipo, Valor = valor, Data = vence ?? Hoje, DataVencimento = vence, Descricao = $"Conta {id}", Contraparte = quem };

    private static LinhaDoDemonstrativo Linha(string codigo, decimal previsto, decimal pago, int atendimentos = 2, bool semPreco = false)
        => DemonstrativosDoMes.Montar(
            Enumerable.Range(1, atendimentos).Select(i => new AtendimentoNoDemonstrativo(i, codigo, $"P{i}", Novembro.AddDays(i),
                [new ItemDoAtendimento("Acupuntura", 1)], semPreco ? 0m : previsto / atendimentos, semPreco, 0m)).ToList(),
            pago > 0 ? [new PagamentoDoConvenio(1, codigo, Novembro, Hoje, pago, null, null)] : []).Single();

    private static IReadOnlyList<ContaDaClinica> Montar(IReadOnlyList<LancamentoFinanceiro>? previstas = null,
        IReadOnlyList<(DateOnly, LinhaDoDemonstrativo)>? convenios = null, IReadOnlyList<GlosaDoConvenioNoMes>? glosas = null,
        IReadOnlyList<DepositoEsperado>? depositos = null, IReadOnlyDictionary<string, PrazoDePagamento>? prazos = null, IReadOnlySet<int>? repasse = null)
        => DinheiroDaClinica.Montar(Hoje, previstas ?? [], convenios ?? [], glosas ?? [], depositos ?? [], prazos ?? SemPrazos, repasse ?? SemRepasse);

    [Fact]
    public void Cada_conta_cai_no_seu_grupo()
    {
        var fixa = Conta(1, 10m, Hoje); fixa.OrigemRecorrencia = "REC:1:2026-12-17";
        var paciente = Conta(2, 10m, Hoje, TipoLancamento.Entrada, null);
        paciente.PacienteId = 7; paciente.Paciente = new Paciente { Id = 7, Nome = "Ana" };
        var contas = Montar([fixa, paciente, Conta(3, 10m, Hoje), Conta(4, 10m, Hoje), Conta(5, 10m, Hoje, quem: null), Conta(6, 10m, Hoje, TipoLancamento.Entrada)],
            depositos: [new DepositoEsperado("Stone", Hoje, 100m, 3m, 97m, 2, [9])], repasse: new HashSet<int> { 4 });

        GrupoDaConta Do(int id) => contas.Single(c => c.Lancamento?.Id == id).Grupo;
        Do(1).Should().Be(GrupoDaConta.Fixas);
        Do(2).Should().Be(GrupoDaConta.Pacientes);
        contas.Single(c => c.Lancamento?.Id == 2).Quem.Should().Be("Ana");
        Do(3).Should().Be(GrupoDaConta.Fornecedores);
        Do(4).Should().Be(GrupoDaConta.Profissionais, "a conta que nasceu do repasse é do profissional, não do fornecedor");
        Do(5).Should().Be(GrupoDaConta.OutrosAPagar);
        Do(6).Should().Be(GrupoDaConta.OutrosAReceber);
        var cartao = contas.Single(c => c.Grupo == GrupoDaConta.Cartao);
        cartao.Falta.Should().Be(97m, "é o líquido que cai");
        DinheiroDaClinica.Verbo(cartao).Should().Be("Caiu");
    }

    [Fact]
    public void A_conta_paga_em_partes_mostra_valor_pago_e_falta()
    {
        var saldo = Conta(2, 120m, Hoje);
        saldo.GrupoObrigacao = Guid.NewGuid();
        saldo.ValorOriginalObrigacao = 220m;
        var c = Montar([saldo]).Single();
        (c.Valor, c.JaPago, c.Falta).Should().Be((220m, 100m, 120m));

        // Uma baixa estornada deixa duas linhas abertas do mesmo grupo: cada uma vale o que ela é.
        var outra = Conta(3, 100m, Hoje);
        outra.GrupoObrigacao = saldo.GrupoObrigacao;
        outra.ValorOriginalObrigacao = 220m;
        Montar([saldo, outra]).Sum(x => x.Falta).Should().Be(220m);
        Montar([saldo, outra]).Should().OnlyContain(x => x.JaPago == 0m);
    }

    [Fact]
    public void O_convenio_e_uma_linha_por_mes_e_a_conta_lancada_dele_nao_soma_de_novo()
    {
        var lancada = Conta(5, 200m, Hoje, TipoLancamento.Entrada, null);
        lancada.Data = Novembro.AddDays(3);
        lancada.FormaPagamento = FormaPagamento.Convenio;
        lancada.ConvenioCodigo = "Unimed";
        var c = Montar([lancada], [(Novembro, Linha("Unimed", 200m, 0m))]).Single();
        c.Falta.Should().Be(200m, "o atendimento já vale os 200; a conta lançada é o mesmo dinheiro");
        c.Convenio!.Lancadas.Should().ContainSingle();
        DinheiroDaClinica.NotaDasLancadas(c.Convenio).Should().Contain("Não somam");

        // Sem atendimento naquele mês, a conta lançada tem linha própria: nada some.
        var sozinha = Montar([lancada]).Single();
        (sozinha.Grupo, sozinha.Falta).Should().Be((GrupoDaConta.Convenios, 200m));
        sozinha.Convenio.Should().BeNull();
    }

    [Theory]
    [InlineData(4, true, "Em 4 dias")]
    [InlineData(0, false, "Vence hoje")]
    [InlineData(-1, false, "Venceu ontem")]
    public void O_deposito_diz_a_data_uma_vez_e_so_o_que_ja_venceu_pede_o_botao_cheio(int dias, bool futuro, string situacao)
    {
        var c = Montar(depositos: [new DepositoEsperado("Stone", Hoje.AddDays(dias), 100m, 3m, 97m, 2, [9])]).Single();
        (c.OQue, c.DepositoFuturo(Hoje)).Should().Be(("2 vendas", futuro));
        DinheiroDaClinica.Situacao(c, Hoje).Texto.Should().Be(situacao);
    }

    [Fact]
    public void Sem_prazo_e_com_o_mes_aberto_o_pagamento_parcial_nao_e_a_menos()
    {
        var convenio = new ConvenioNoMes("Unimed", Novembro, Linha("Unimed", 200m, 150m).Atendimentos, Linha("Unimed", 200m, 150m).Pagamentos, [], []);
        var aberta = DinheiroDaClinica.DoConvenio(convenio, null, new(2026, 11, 30));
        (aberta.PagouAMenos, aberta.Falta, DinheiroDaClinica.Verbo(aberta)).Should().Be((false, 50m, "Receber"));
        DinheiroDaClinica.Situacao(aberta, new(2026, 11, 30)).Should().Be(("Sem prazo cadastrado", "neutro"));

        DinheiroDaClinica.DoConvenio(convenio, null, new(2026, 12, 1)).PagouAMenos.Should().BeTrue();
        DinheiroDaClinica.DoConvenio(convenio, new PrazoDePagamento(30, "Atendimento"), new(2026, 11, 30)).PagouAMenos.Should().BeTrue();
    }

    [Fact]
    public void O_convenio_que_pagou_a_menos_fica_em_aberto_ate_virar_glosa()
    {
        var linha = (Novembro, Linha("Unimed", 200m, 150m));
        var c = Montar(convenios: [linha]).Single();
        c.PagouAMenos.Should().BeTrue();
        c.Falta.Should().Be(50m);
        DinheiroDaClinica.Situacao(c, Hoje).Should().Be(("Pagou a menos", "aviso"));
        var vencido = Montar(convenios: [linha], prazos: new Dictionary<string, PrazoDePagamento> { ["Unimed"] = new(10, "Atendimento") });
        vencido.Single().Atrasada(Hoje).Should().BeFalse("pagou a menos é outra pergunta: não soma no atrasado nem some da lista");
        DinheiroDaClinica.Fluxo(new DinheiroEmAberto(Hoje, vencido, []), 30).AtrasadoAReceber.Should().Be(0m);

        var parte = new GlosaDoConvenioNoMes { ConvenioCodigo = "unimed", Mes = Novembro, Valor = 20m, Motivo = "x" };
        Montar(convenios: [linha], glosas: [parte]).Single().Falta.Should().Be(30m);
        parte.Valor = 50m;
        Montar(convenios: [linha], glosas: [parte]).Should().BeEmpty("a diferença inteira foi aceita");
        Montar(convenios: [(Novembro, Linha("Unimed", 200m, 199.97m))]).Should().BeEmpty("centavos de arredondamento não são diferença");
    }

    [Fact]
    public void O_convenio_sem_preco_na_tabela_nao_some_da_lista()
    {
        var c = Montar(convenios: [(Novembro, Linha("Unimed", 0m, 0m, semPreco: true))]).Single();
        c.Falta.Should().Be(0m);
        DinheiroDaClinica.Situacao(c, Hoje).Texto.Should().Be("Sem preço na tabela");
    }

    [Fact]
    public void O_prazo_do_convenio_conta_do_fim_do_mes_e_sem_prazo_nao_ha_data()
    {
        var linha = (Novembro, Linha("Unimed", 200m, 0m));
        Montar(convenios: [linha]).Single().Vence.Should().BeNull();
        var com = Montar(convenios: [linha], prazos: new Dictionary<string, PrazoDePagamento> { ["Unimed"] = new(10, "Atendimento") }).Single();
        com.Vence.Should().Be(new DateOnly(2026, 12, 10));
        com.Atrasada(Hoje).Should().BeTrue();
    }

    [Fact]
    public void O_fluxo_separa_o_atraso_dos_outros_e_conta_a_divida_da_clinica_como_saida()
    {
        var aberto = new DinheiroEmAberto(Hoje, Montar(
            [
                Conta(1, 100m, Hoje.AddDays(-5)), Conta(2, 40m, Hoje), Conta(3, 70m, Hoje.AddDays(9)), Conta(4, 999m, Hoje.AddDays(60)), Conta(8, 5m, null),
                Conta(5, 300m, Hoje.AddDays(-2), TipoLancamento.Entrada), Conta(6, 50m, Hoje.AddDays(1), TipoLancamento.Entrada)
            ],
            depositos: [new DepositoEsperado("Stone", Hoje.AddDays(2), 100m, 3m, 97m, 1, [9])]),
            [new FixaPorVir(TipoLancamento.Saida, "Aluguel", Hoje.AddDays(3), 1000m)]);

        var f = DinheiroDaClinica.Fluxo(aberto, 30);
        f.SaiVencido.Should().Be(100m);
        f.SaiAVencer.Should().Be(40m + 70m + 1000m, "a fixa que o molde promete também sai");
        f.Entra.Should().Be(147m, "o atrasado a receber não é promessa de entrada");
        f.AtrasadoAReceber.Should().Be(300m);
        f.Faixas.Should().HaveCount(5);
        f.Faixas[0].Should().Be(new FaixaDoFluxo(Hoje, Hoje.AddDays(6), 147m, 1140m));
        f.Faixas.Sum(x => x.Sai).Should().Be(f.Sai);
        f.Faixas.Sum(x => x.Entra).Should().Be(f.Entra);
        f.Faixas[^1].Ate.Should().Be(f.Ate);
        DinheiroDaClinica.Fluxo(aberto, 7).Faixas.Should().HaveCount(7, "até uma semana, uma barra por dia");
    }

    [Fact]
    public void O_que_entrou_hoje_conta_o_deposito_e_nao_a_venda_no_cartao()
    {
        LancamentoFinanceiro Pago(TipoLancamento tipo, decimal valor, DateOnly? previsao = null) => new()
            { Tipo = tipo, Valor = valor, Data = Hoje, DataPagamento = Hoje, Status = StatusLancamento.Realizado, PrevisaoRecebimento = previsao };
        var m = DinheiroDaClinica.Movimento(new DinheiroEmAberto(Hoje, Montar([Conta(1, 30m, Hoje)]), []),
            [Pago(TipoLancamento.Entrada, 80m), Pago(TipoLancamento.Entrada, 500m, Hoje.AddDays(30)), Pago(TipoLancamento.Saida, 25m)],
            [new DepositoConfirmado("Stone", Hoje, Hoje, 100m, 3m, 97m, 1, [1])]);
        m.Should().Be(new MovimentoDeHoje(177m, 25m, 0m, 30m));
    }

    [Fact]
    public void Pede_voce_traz_o_verbo_de_cada_linha_e_junta_o_excesso()
    {
        var contas = Montar(Enumerable.Range(1, 7).Select(i => Conta(i, 10m, Hoje.AddDays(-i))).ToList(),
            [(Novembro, Linha("Unimed", 200m, 150m))],
            depositos: [new DepositoEsperado("Stone", Hoje.AddDays(-1), 100m, 3m, 97m, 1, [9])]);
        var acoes = DinheiroDaClinica.PedeVoce(new DinheiroEmAberto(Hoje, contas, []), Novembro);

        acoes.Count(a => a.Verbo == "Pagar").Should().Be(DinheiroDaClinica.MaximoPorTipoDeAcao);
        acoes.Single(a => a.Tipo == TipoDeAcao.VerContas).Should().Match<AcaoDoDinheiro>(a => a.Titulo == "Mais 2 a pagar" && a.Valor == 20m);
        acoes.Select(a => a.Verbo).Distinct().Should().Equal("Pagar", "Ver", "Resolver", "Fechar", "Informar prazo");
        DinheiroDaClinica.PedeVoce(new DinheiroEmAberto(Hoje, [], []), null).Should().BeEmpty();
    }

    [Fact]
    public void Dois_pacientes_com_o_mesmo_nome_sao_duas_pessoas()
    {
        LancamentoFinanceiro De(int id, int paciente, decimal valor)
        {
            var l = Conta(id, valor, Hoje.AddDays(-id), TipoLancamento.Entrada, null);
            l.PacienteId = paciente; l.Paciente = new Paciente { Id = paciente, Nome = "Maria Silva" };
            return l;
        }
        var quem = DinheiroDaClinica.PacientesQueDevem(new DinheiroEmAberto(Hoje, Montar([De(1, 1, 10m), De(2, 1, 20m), De(3, 2, 50m)]), []));
        quem.Select(q => (q.Total, q.Contas)).Should().Equal((50m, 1), (30m, 2));
        quem[1].DesdeQuando.Should().Be(Hoje.AddDays(-2));
    }

    [Fact]
    public void A_busca_ignora_acento_e_o_periodo_nunca_esconde_o_atrasado()
    {
        var contas = Montar([Conta(1, 10m, Hoje.AddDays(-90), quem: "Imobiliária São João"), Conta(2, 10m, Hoje.AddDays(90)), Conta(3, 10m, null)]);
        DinheiroDaClinica.Filtrar(contas, TipoLancamento.Saida, busca: "sao joao").Should().ContainSingle().Which.Lancamento!.Id.Should().Be(1);
        DinheiroDaClinica.Filtrar(contas, TipoLancamento.Saida, ate: Hoje.AddDays(30)).Select(c => c.Lancamento!.Id).Should().Equal(1, 3);
        DinheiroDaClinica.Filtrar(contas, TipoLancamento.Entrada).Should().BeEmpty();
        DinheiroDaClinica.Filtrar(contas, TipoLancamento.Saida, GrupoDaConta.Fixas).Should().BeEmpty();
    }

    [Fact]
    public void O_recibo_da_parte_diz_valor_pago_e_falta()
    {
        DinheiroDaClinica.LinhaDoRecibo(100m, 100m, 0m, 0m).Should().BeNull();
        var parte = DinheiroDaClinica.LinhaDoRecibo(220m, 100m, 0m, 120m)!;
        parte.Should().StartWith("Valor da conta").And.Contain("220,00").And.Contain("pago neste recibo").And.Contain("100,00").And.Contain("falta").And.Contain("120,00")
            .And.NotContain("outros pagamentos");
        DinheiroDaClinica.LinhaDoRecibo(220m, 120m, 100m, 0m).Should().Contain("outros pagamentos").And.EndWith("conta quitada");
        DinheiroDaClinica.LinhaDoRecibo(220m, 100m, 0m, 0m).Should().NotContain("quitada", "o resto foi cancelado, não pago");
    }

    [Fact]
    public async Task Receber_uma_parte_deixa_o_resto_na_lista_e_o_recibo_diz_quanto_falta()
    {
        var paciente = new Paciente { Nome = "Ana Teste", Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular };
        await _repo.AdicionarPacienteAsync(paciente);
        await _repo.SalvarAsync();
        var conta = new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, Valor = 220m, Data = Hoje, DataVencimento = Hoje,
            Status = StatusLancamento.Previsto, Descricao = "Sessões", PacienteId = paciente.Id };
        _db.Lancamentos.Add(conta);
        await _db.SaveChangesAsync();

        await new FinanceiroService(_repo).RealizarAsync(conta.Id, Hoje, FormaPagamento.Pix, "ana", valorPago: 100m, vencimentoSaldo: Hoje.AddDays(10));
        var c = (await _resumo.EmAbertoAsync(Hoje)).Contas.Single();
        (c.Grupo, c.Quem, c.Valor, c.JaPago, c.Falta).Should().Be((GrupoDaConta.Pacientes, "Ana Teste", 220m, 100m, 120m));

        var recibo = await new DocumentoFinanceiroService(_repo).EmitirReciboDoLancamentoAsync(conta.Id, operador: "ana");
        recibo.Observacoes.Should().Be(DinheiroDaClinica.LinhaDoRecibo(220m, 100m, 0m, 120m));
    }

    [Fact]
    public void O_menu_mostra_so_o_que_cabe_em_cada_conta_e_diz_por_que_nao_pode()
    {
        var conta = Montar([Conta(1, 10m, Hoje)]).Single();
        MenuDaConta.Itens(conta, true).Select(i => i.Acao).Should().Equal(AcaoNaConta.VerDetalhe, AcaoNaConta.Adiar, AcaoNaConta.Historico, AcaoNaConta.Cancelar);
        MenuDaConta.Itens(conta, false).Where(i => !i.Habilitado).Should().HaveCount(2).And.OnlyContain(i => i.Motivo == MenuDaConta.SemAcesso);
        var convenio = Montar(convenios: [(Novembro, Linha("Unimed", 200m, 150m))]).Single();
        DinheiroDaClinica.Verbo(convenio).Should().Be("Resolver");
        MenuDaConta.Itens(convenio, true).Select(i => i.Acao).Should().Equal(AcaoNaConta.VerDetalhe, AcaoNaConta.OutroPagamento, AcaoNaConta.MarcarGlosa);
    }

    [Fact]
    public void Depois_da_baixa_parcial_o_detalhe_segue_no_saldo_e_a_ordem_da_lista_nao_pula()
    {
        var saldo = Conta(9, 50m, Hoje);
        saldo.GrupoObrigacao = Guid.NewGuid();
        saldo.OrigemDesdobramentoId = 3;
        var contas = Montar([Conta(1, 10m, Hoje.AddDays(1)), saldo]);
        DinheiroDaClinica.Reencontrar(contas, Montar([Conta(3, 100m, Hoje)]).Single())!.Lancamento!.Id.Should().Be(9);
        DinheiroDaClinica.Reencontrar(contas, Montar([Conta(4, 100m, Hoje)]).Single()).Should().BeNull();
        DinheiroDaClinica.ManterOrdem(contas, ["lancamento:1", "lancamento:9"]).Select(c => c.Lancamento!.Id).Should().Equal(1, 9);
    }

    // ---------------- Com o banco ----------------

    private async Task AtenderAsync(DateOnly dia, int quantos)
    {
        for (var i = 0; i < quantos; i++)
        {
            var paciente = new Paciente { Nome = $"P {Guid.NewGuid():N}", Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "Unimed" };
            await _repo.AdicionarPacienteAsync(paciente);
            await _repo.SalvarAsync();
            var r = await new AtendimentoService(_repo).LancarAsync(paciente.Id, dia, ModalidadeAtendimento.AcupunturaSimples);
            foreach (var c in r.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
            await _repo.SalvarAsync();
        }
    }

    private Task<LancamentoFinanceiro> LancarAsync(TipoLancamento tipo, decimal valor, DateOnly dia, FormaPagamento forma = FormaPagamento.Pix)
        => new FinanceiroService(_repo).LancarAsync(data: dia, tipo: tipo, descricao: "Teste", valor: valor,
            status: StatusLancamento.Realizado, formaPagamento: forma, dataPagamento: dia, operador: "ana");

    [Fact]
    public async Task O_convenio_pago_a_menos_vira_glosa_com_motivo_e_desfazer_devolve_a_diferenca()
    {
        await AtenderAsync(new DateOnly(2026, 11, 10), 2);
        await _demonstrativos.RegistrarPagamentoAsync("Unimed", Novembro, new DateOnly(2026, 12, 10), 150m, null, "ana", Hoje);
        var c = (await _resumo.EmAbertoAsync(Hoje)).Contas.Single(x => x.Convenio is not null);
        (c.Valor, c.JaPago, c.Falta).Should().Be((200m, 150m, 50m));

        await FluentActions.Awaiting(() => _fechamento.MarcarGlosaAsync("Unimed", Novembro, 50m, " ", "ana", Hoje))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => _fechamento.MarcarGlosaAsync("Unimed", Novembro, 60m, "Tabela antiga", "ana", Hoje))
            .Should().ThrowAsync<InvalidOperationException>();
        var glosa = await _fechamento.MarcarGlosaAsync("Unimed", Novembro, 50m, "Tabela antiga", "ana", Hoje);
        (await _resumo.EmAbertoAsync(Hoje)).Contas.Should().NotContain(x => x.Convenio != null);
        (await _fechamento.PrepararAsync(Novembro, Hoje)).Should().Match<PreparoDoFechamento>(p => p.Numeros.Glosas == 50m && p.Glosas.Count == 1);

        await _fechamento.DesfazerGlosaAsync(glosa.Id, "ana");
        (await _resumo.EmAbertoAsync(Hoje)).Contas.Single(x => x.Convenio is not null).Falta.Should().Be(50m);
        (await _db.GlosasDoConvenioNoMes.CountAsync()).Should().Be(1, "desfazer não apaga");
        (await _db.Auditoria.CountAsync(a => a.Acao == "GlosaDoConvenioMarcada" || a.Acao == "GlosaDoConvenioDesfeita")).Should().Be(2);
    }

    [Fact]
    public async Task O_mes_fechado_recusa_pagamento_com_data_nele_e_reabrir_exige_motivo()
    {
        var entrada = await LancarAsync(TipoLancamento.Entrada, 300m, new DateOnly(2026, 11, 5));
        await LancarAsync(TipoLancamento.Saida, 120m, new DateOnly(2026, 11, 30));

        await FluentActions.Awaiting(() => _fechamento.FecharAsync(Hoje, Hoje, "ana")).Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*ainda não terminou*");
        var f = await _fechamento.FecharAsync(new DateOnly(2026, 11, 20), Hoje, "ana");
        (f.Mes, f.Entrou, f.Saiu, f.FechadoPor).Should().Be((Novembro, 300m, 120m, "ana"));
        f.Pendencias.Should().Contain("sem categoria", "fechar com pendência é permitido e fica escrito");
        await FluentActions.Awaiting(() => _fechamento.FecharAsync(Novembro, Hoje, "ana")).Should().ThrowAsync<InvalidOperationException>();

        // Qualquer forma de pagamento, nas duas pontas do mês; o mês seguinte segue aberto.
        foreach (var dia in new[] { Novembro, new DateOnly(2026, 11, 30) })
            await FluentActions.Awaiting(() => LancarAsync(TipoLancamento.Entrada, 10m, dia)).Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Novembro/2026 já foi fechado*");
        await FluentActions.Awaiting(() => new FinanceiroService(_repo).CancelarAsync(entrada.Id, "erro", operador: "ana"))
            .Should().ThrowAsync<InvalidOperationException>();
        await LancarAsync(TipoLancamento.Entrada, 10m, new DateOnly(2026, 12, 1));

        // O convênio paga em dezembro os atendimentos de novembro: o dinheiro tem a data de quando entra.
        await _demonstrativos.RegistrarPagamentoAsync("Unimed", Novembro, new DateOnly(2026, 12, 10), 50m, null, "ana", Hoje);

        await FluentActions.Awaiting(() => _fechamento.ReabrirAsync(Novembro, "", "ana")).Should().ThrowAsync<InvalidOperationException>();
        await _fechamento.ReabrirAsync(Novembro, "Faltou uma conta", "bia");
        await LancarAsync(TipoLancamento.Saida, 30m, new DateOnly(2026, 11, 30));
        (await _fechamento.FecharAsync(Novembro, Hoje, "ana")).Saiu.Should().Be(150m);

        var historico = await _fechamento.HistoricoAsync();
        historico.Should().HaveCount(2, "reabrir não apaga o fechamento anterior");
        historico.Should().ContainSingle(x => x.ReabertoEm != null).Which.MotivoReabertura.Should().Be("Faltou uma conta");
    }

    [Fact]
    public async Task Informar_a_forma_com_outra_data_nao_tira_dinheiro_do_mes_fechado()
    {
        var sessao = new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, Valor = 80m, Data = new DateOnly(2026, 11, 6),
            DataPagamento = new DateOnly(2026, 11, 6), Status = StatusLancamento.Realizado, Descricao = "Sessão" };
        _db.Lancamentos.Add(sessao);
        await _db.SaveChangesAsync();
        await _fechamento.FecharAsync(Novembro, Hoje, "ana");

        await FluentActions.Awaiting(() => new FinanceiroService(_repo).InformarFormaAsync(sessao.Id, FormaPagamento.Pix, Hoje, operador: "ana"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Novembro/2026 já foi fechado*");
        (await _fechamento.PrepararAsync(Novembro, Hoje)).Numeros.Entrou.Should().Be(80m);

        await _fechamento.ReabrirAsync(Novembro, "Faltou a forma", "ana");
        (await new FinanceiroService(_repo).InformarFormaAsync(sessao.Id, FormaPagamento.Pix, Hoje, operador: "ana")).DataPagamento.Should().Be(Hoje);
    }

    [Fact]
    public async Task O_que_falta_receber_do_mes_conta_a_conta_lancada_do_convenio_uma_vez_so()
    {
        _db.Lancamentos.Add(new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, Valor = 70m, Data = new DateOnly(2026, 11, 3),
            DataVencimento = new DateOnly(2026, 12, 20), Status = StatusLancamento.Previsto, Descricao = "Unimed", FormaPagamento = FormaPagamento.Convenio,
            ConvenioCodigo = "Unimed" });
        await _db.SaveChangesAsync();
        (await _resumo.DoMesAsync(Novembro, Hoje)).Should().Match<NumerosDoMes>(n => n.AReceber == 70m && n.ValorDosConvenios == 70m);
        (await _resumo.DoMesAsync(new DateOnly(2026, 12, 1), Hoje)).AReceber.Should().Be(0m, "ela é do mês de atendimento, não do vencimento");

        await AtenderAsync(new DateOnly(2026, 11, 10), 1);
        (await _resumo.DoMesAsync(Novembro, Hoje)).AReceber.Should().Be(100m, "o atendimento já vale a conta lançada");
    }

    [Fact]
    public async Task O_atendimento_que_entra_depois_no_mes_fechado_aparece_como_mudanca()
    {
        await LancarAsync(TipoLancamento.Entrada, 300m, new DateOnly(2026, 11, 5));
        await _fechamento.FecharAsync(Novembro, Hoje, "ana");
        (await _fechamento.PrepararAsync(Novembro, Hoje)).MudouDepois.Should().BeNull();
        _db.Lancamentos.Add(new LancamentoFinanceiro { Tipo = TipoLancamento.Entrada, Valor = 80m, Data = new DateOnly(2026, 11, 6),
            DataPagamento = new DateOnly(2026, 11, 6), Status = StatusLancamento.Realizado, Descricao = "Sessão" });
        await _db.SaveChangesAsync();
        (await _fechamento.PrepararAsync(Novembro, Hoje)).MudouDepois.Should().Contain("Mudou depois de fechado");
    }

    [Fact]
    public async Task O_banco_so_aceita_um_fechamento_valendo_por_mes()
    {
        _db.FechamentosDoMes.AddRange(new FechamentoDoMes { Mes = Novembro, ReabertoEm = DateTime.Now }, new FechamentoDoMes { Mes = Novembro });
        await _db.SaveChangesAsync();
        _db.FechamentosDoMes.Add(new FechamentoDoMes { Mes = Novembro });
        await FluentActions.Awaiting(() => _db.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task A_aba_hoje_le_tudo_e_pede_para_fechar_so_enquanto_o_mes_anterior_esta_aberto()
    {
        var contas = new ContasService(_repo);
        await contas.LancarContaAsync(TipoLancamento.Saida, "Energia", 90m, Hoje.AddDays(-1));
        await contas.LancarContaAsync(TipoLancamento.Saida, "Internet", 60m, Hoje.AddDays(2));
        await AtenderAsync(new DateOnly(2026, 11, 10), 1);
        await new ParametrosService(_repo).DefinirPrazoDePagamentoAsync("Unimed", 25, "Atendimento");

        var h = await _resumo.HojeAsync(Hoje, 7);
        (h.Fluxo.SaiVencido, h.Fluxo.SaiAVencer).Should().Be((90m, 60m));
        h.Fluxo.EntraDeConvenios.Should().Be(0m, "o convênio vence no Natal, fora dos 7 dias");
        (await _resumo.HojeAsync(Hoje, 30)).Fluxo.EntraDeConvenios.Should().Be(100m);
        h.PedeVoce.Select(a => a.Tipo).Should().Equal(TipoDeAcao.Pagar, TipoDeAcao.FecharMes);

        await _fechamento.FecharAsync(Novembro, Hoje, "ana");
        (await _resumo.HojeAsync(Hoje, 7)).PedeVoce.Should().NotContain(a => a.Tipo == TipoDeAcao.FecharMes);
    }

    [Fact]
    public void A_conferencia_diz_o_que_falta_e_a_recusa_fala_com_quem_pode_ou_nao_reabrir()
    {
        var limpo = new NumerosDoMes(Novembro, 0m, 0m, 0m, 0m, 0m, 0m, 0, 0m, 0, 0m, 0, 0, 0m);
        FechamentoDoMesService.Conferencia(limpo).Should().HaveCount(4).And.OnlyContain(i => i.Ok);
        FechamentoDoMesService.Conferencia(limpo with { SemCategoria = 2 }).Where(i => !i.Ok).Select(i => i.Detalhe)
            .Should().Equal("2 lançamentos sem categoria");
        FechamentoDoMesService.RecusaMesFechado(Novembro, true).Should().Contain("reabra o mês");
        FechamentoDoMesService.RecusaMesFechado(Novembro, false).Should().Contain("peça à gestão");
    }
}
