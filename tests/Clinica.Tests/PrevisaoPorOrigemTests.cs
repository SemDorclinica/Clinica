using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A regra única de "quanto entra, e de quem" (dez/2026): por mês e por origem, com o atrasado fora da conta e o cartão
/// pelo depósito. É a mesma da Visão geral e da aba Previsão de recebimento.
/// </summary>
public class PrevisaoPorOrigemTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 15);

    private static LancamentoFinanceiro Conta(decimal valor, DateOnly vence, TipoLancamento tipo = TipoLancamento.Entrada) => new()
    {
        Tipo = tipo, Valor = valor, Status = StatusLancamento.Previsto, Data = new DateOnly(2026, 12, 1), DataVencimento = vence, Descricao = $"Conta de {valor:0}"
    };

    private static LancamentoFinanceiro Pago(decimal valor, DateOnly dia, FormaPagamento forma = FormaPagamento.Pix, TipoLancamento tipo = TipoLancamento.Entrada) => new()
    {
        Tipo = tipo, Valor = valor, Status = StatusLancamento.Realizado, Data = dia, DataPagamento = dia, FormaPagamento = forma, Descricao = "Pago"
    };

    private static DepositoEsperado Deposito(decimal liquido, DateOnly quando) => new("Stone", quando, liquido + 3m, 3m, liquido, 2, []);

    private static AtendimentoNaPrevisao Sessao(int id, string convenio, decimal valor, DateOnly? previsto, DateOnly? data = null) =>
        new(id, data ?? new DateOnly(2026, 11, 10), "Paciente Fictício", null, null, convenio, valor, false, previsto);

    private static PrevisaoPorOrigem Montar(
        IReadOnlyList<LancamentoFinanceiro>? lancamentos = null, IReadOnlyList<DepositoConfirmado>? depositados = null,
        IReadOnlyList<DepositoEsperado>? aDepositar = null, IReadOnlyList<AtendimentoNaPrevisao>? atendimentos = null,
        IReadOnlyList<(LancamentoRecorrente, DateOnly)>? fixas = null)
        => RegraDaPrevisao.Montar(Hoje, new DinheiroDaPrevisao(lancamentos ?? [], depositados ?? [], aDepositar ?? [], fixas ?? []), atendimentos ?? []);

    [Fact]
    public void O_cartao_conta_pelo_deposito_e_nunca_duas_vezes()
    {
        var venda = Pago(100m, new DateOnly(2026, 12, 2), FormaPagamento.CartaoCredito);
        venda.PrevisaoRecebimento = new DateOnly(2027, 1, 2);
        var semPrevisao = Pago(50m, new DateOnly(2026, 12, 3), FormaPagamento.CartaoDebito);
        semPrevisao.ValorTaxa = 1m;

        var p = Montar(
            [venda, semPrevisao, Pago(200m, new DateOnly(2026, 12, 4))],
            depositados: [new DepositoConfirmado("Stone", new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 5), 83m, 3m, 80m, 1, [])],
            aDepositar: [Deposito(97m, new DateOnly(2027, 1, 2)), Deposito(40m, new DateOnly(2026, 12, 20)), Deposito(30m, new DateOnly(2026, 12, 10))]);

        p.MesAtual.Particular.Entrou.Should().Be(200m, "o que passou no cartão não é dinheiro na mão");
        p.MesAtual.Cartao.Should().Be(new ParteDaPrevisao(80m + 49m, 40m));
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Cartao.AEntrar.Should().Be(97m);
        p.AtrasadoAReceber.Should().Be(30m, "o depósito do dia 10 não caiu: fora da conta");
        p.MesAtual.Total.Should().Be(p.MesAtual.Entrou + p.MesAtual.AEntrar);
    }

    [Fact]
    public void O_atrasado_fica_fora_de_todos_os_meses_dos_dois_lados()
    {
        var p = Montar([
            Conta(90m, new DateOnly(2026, 12, 10)), Conta(30m, Hoje), Conta(70m, new DateOnly(2027, 2, 3)),
            Conta(500m, new DateOnly(2026, 12, 1), TipoLancamento.Saida), Conta(400m, new DateOnly(2026, 12, 28), TipoLancamento.Saida)
        ]);

        p.Atrasados.Should().ContainSingle().Which.Valor.Should().Be(90m);
        p.AtrasadoAPagar.Should().Be(500m);
        p.MesAtual.Particular.AEntrar.Should().Be(30m, "o que vence hoje ainda conta");
        p.MesAtual.ASair.Should().Be(400m);
        p.Meses.Sum(m => m.AEntrar).Should().Be(100m);
    }

    [Fact]
    public void O_pagamento_do_convenio_quita_o_mais_antigo_e_o_que_sobra_vencido_e_atrasado()
    {
        var pagou = Pago(120m, new DateOnly(2026, 12, 11), FormaPagamento.Convenio);
        pagou.ConvenioCodigo = "Unimed";

        var p = Montar([pagou], atendimentos: [
            Sessao(1, "Unimed", 100m, new DateOnly(2026, 11, 30)), Sessao(2, "Unimed", 100m, new DateOnly(2026, 12, 10)),
            Sessao(3, "Unimed", 60m, new DateOnly(2026, 12, 28)), Sessao(4, "Unimed", 40m, new DateOnly(2027, 1, 10))
        ]);

        p.MesAtual.Convenio.Should().Be(new ParteDaPrevisao(120m, 60m));
        p.AtrasadoAReceber.Should().Be(80m, "dos 200 vencidos, 120 foram pagos");
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Convenio.AEntrar.Should().Be(40m);
    }

    /// <summary>
    /// O que o paciente paga no balcão leva o convênio da ficha no lançamento. Contava como pagamento do convênio: apagava
    /// a dívida dele e, no cartão, ainda somava de novo pelo depósito.
    /// </summary>
    [Fact]
    public void O_que_o_paciente_do_convenio_paga_no_balcao_nao_e_pagamento_do_convenio_nem_conta_duas_vezes()
    {
        LancamentoFinanceiro DoPaciente(LancamentoFinanceiro l) { l.PacienteId = 9; l.ConvenioCodigo = "Unimed"; return l; }
        var noCartao = DoPaciente(Pago(50m, new DateOnly(2026, 12, 3), FormaPagamento.CartaoCredito));
        noCartao.PrevisaoRecebimento = new DateOnly(2027, 1, 2);
        var semPrevisao = DoPaciente(Pago(20m, new DateOnly(2026, 12, 3), FormaPagamento.CartaoDebito));

        var p = Montar(
            [noCartao, semPrevisao, DoPaciente(Pago(30m, new DateOnly(2026, 12, 4))), DoPaciente(Conta(40m, new DateOnly(2026, 12, 20)))],
            aDepositar: [Deposito(48m, new DateOnly(2027, 1, 2))],
            atendimentos: [Sessao(1, "Unimed", 100m, new DateOnly(2026, 12, 28))]);

        p.MesAtual.Convenio.Should().Be(new ParteDaPrevisao(0m, 100m), "o convênio não pagou nada");
        p.MesAtual.Particular.Should().Be(new ParteDaPrevisao(30m, 40m));
        p.MesAtual.Cartao.Should().Be(new ParteDaPrevisao(20m, 0m));
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Cartao.AEntrar.Should().Be(48m);
    }

    /// <summary>A frase "acima/abaixo do mês passado" fica ao lado do que já entrou: as duas têm de contar do mesmo jeito.</summary>
    [Fact]
    public void O_que_entrou_se_compara_com_o_mesmo_trecho_do_mes_anterior_pela_mesma_conta()
    {
        var venda = Pago(900m, new DateOnly(2026, 11, 5), FormaPagamento.CartaoCredito);
        venda.PrevisaoRecebimento = new DateOnly(2026, 12, 5);
        var deposito = new DepositoConfirmado("Stone", new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 10), 52m, 2m, 50m, 1, []);

        var p = Montar(
            [venda, Pago(50m, new DateOnly(2026, 11, 15)), Pago(700m, new DateOnly(2026, 11, 16)), Pago(150m, new DateOnly(2026, 12, 2))],
            depositados: [deposito]);

        p.EntrouNoTrechoAnterior.Should().Be(100m, "até o dia 15, com o cartão pelo depósito");
        p.VariacaoDoQueEntrou.Should().BeApproximately(0.5, 0.0001);
        Montar([Pago(150m, new DateOnly(2026, 12, 2))]).VariacaoDoQueEntrou.Should().BeNull("sem base não há comparação");
    }

    [Fact]
    public void Pagamento_a_mais_nao_apaga_o_que_o_convenio_deve_no_mes_que_vem()
    {
        var pagou = Pago(500m, new DateOnly(2026, 12, 11), FormaPagamento.Convenio);
        pagou.ConvenioCodigo = "Unimed";

        var p = Montar([pagou], atendimentos: [Sessao(1, "Unimed", 100m, new DateOnly(2026, 12, 20)), Sessao(2, "Unimed", 40m, new DateOnly(2027, 1, 10))]);

        p.MesAtual.Convenio.AEntrar.Should().Be(0m);
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Convenio.AEntrar.Should().Be(40m);
    }

    /// <summary>
    /// Homologação de 22/12: a Petrobras pagou R$ 10 de dezembro antes do prazo. Convênios e Contas diziam R$ 100 a receber,
    /// e a Previsão contava os R$ 10 no que entrou e os R$ 110 inteiros em janeiro.
    /// </summary>
    [Fact]
    public void O_pagamento_adiantado_abate_o_proprio_mes_mesmo_vencendo_no_mes_que_vem()
    {
        var pagou = Pago(10m, new DateOnly(2026, 12, 14), FormaPagamento.Convenio);
        pagou.ConvenioCodigo = "Petrobras";

        var p = Montar([pagou], atendimentos: [Sessao(1, "Petrobras", 110m, new DateOnly(2027, 1, 14), new DateOnly(2026, 12, 15))]);

        p.MesAtual.Convenio.Should().Be(new ParteDaPrevisao(10m, 0m));
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Convenio.AEntrar.Should().Be(100m);
    }

    /// <summary>A glosa é "não vai pagar": some do a receber em Convênios e em Contas, e aqui também, com ou sem prazo.</summary>
    [Fact]
    public void A_glosa_sai_do_que_ainda_entra_so_no_mes_dela()
    {
        GlosaDoConvenioNoMes Glosa(string convenio, decimal valor) => new() { ConvenioCodigo = convenio, Mes = new DateOnly(2026, 12, 1), Valor = valor, Motivo = "Teste" };
        var dezembro = new DateOnly(2026, 12, 3);
        var p = RegraDaPrevisao.Montar(Hoje,
            new DinheiroDaPrevisao([], [], [], []) { Glosas = [Glosa("Amil", 30m), Glosa("Unimed", 500m)] },
            [
                Sessao(1, "Amil", 90m, null, dezembro),
                Sessao(2, "Unimed", 200m, new DateOnly(2027, 1, 10), dezembro), Sessao(3, "Unimed", 70m, new DateOnly(2027, 1, 9))
            ]);

        p.MesAtual.Convenio.AEntrar.Should().Be(60m);
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Convenio.AEntrar.Should().Be(70m, "a glosa de dezembro não apaga a sessão de novembro");
    }

    [Fact]
    public void As_semanas_somam_so_o_que_tem_data_e_nao_mostram_saldo()
    {
        var molde = new LancamentoRecorrente { Descricao = "Aluguel", Tipo = TipoLancamento.Saida, Valor = 300m, PrimeiroVencimento = Hoje };
        var p = Montar(
            [Conta(30m, Hoje), Conta(50m, Hoje.AddDays(7)), Conta(20m, Hoje.AddDays(-1))],
            atendimentos: [Sessao(1, "Petrobras", 90m, null, new DateOnly(2026, 12, 3))],
            fixas: [(molde, Hoje.AddDays(8))]);

        var semanas = p.Semanas(4);

        semanas.Should().HaveCount(4);
        semanas[0].Should().Be(new SemanaDaPrevisao(Hoje, Hoje.AddDays(6), 30m, 0m));
        semanas[1].Should().Be(new SemanaDaPrevisao(Hoje.AddDays(7), Hoje.AddDays(13), 50m, 300m));
        p.MesAtual.ConvenioSemPrazo.Should().Be(90m, "sem prazo não tem data, mas conta no mês");
        typeof(SemanaDaPrevisao).GetProperties().Should().NotContain(x => x.Name.Contains("Saldo") || x.Name.Contains("Acumulado"));
    }

    [Fact]
    public void Quem_paga_em_varias_datas_vira_uma_linha_e_o_csv_tem_uma_linha_por_mes()
    {
        var p = Montar(aDepositar: [Deposito(40m, new DateOnly(2026, 12, 20)), Deposito(60m, new DateOnly(2026, 12, 27))]);

        var linha = PrevisaoPorOrigemNaTela.PorQuemPaga(p.MesAtual.Itens).Should().ContainSingle().Subject;
        linha.Valor.Should().Be(100m);
        linha.Data.Should().Be(new DateOnly(2026, 12, 20));
        linha.Detalhe.Should().Be("4 vendas em 2 datas");
        PrevisaoPorOrigemNaTela.PorQuemPaga(p.MesAtual.Itens, OrigemDoRecebimento.Convenio).Should().BeEmpty();

        var csv = PrevisaoPorOrigemNaTela.Csv(p);
        csv.Should().HaveCount(RegraDaPrevisao.MesesAtras + 1 + RegraDaPrevisao.MesesAFrente);
        csv.Should().OnlyContain(l => l.Count == PrevisaoPorOrigemNaTela.CabecalhoDoCsv.Count);
    }
}

/// <summary>A leitura no banco: a conta antiga ainda aberta aparece, e a conta não é lida duas vezes.</summary>
public sealed class LeituraDaPrevisaoNoBancoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private static readonly DateOnly Hoje = new(2026, 12, 15);

    public LeituraDaPrevisaoNoBancoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task Le_o_mes_o_futuro_e_o_atrasado_antigo()
    {
        LancamentoFinanceiro L(decimal valor, StatusLancamento status, DateOnly data, DateOnly? pago = null, DateOnly? vence = null) => new()
        {
            Tipo = TipoLancamento.Entrada, Valor = valor, Status = status, Data = data, DataPagamento = pago, DataVencimento = vence,
            Descricao = "Consulta", FormaPagamento = FormaPagamento.Pix
        };
        var venda = L(100m, StatusLancamento.Realizado, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1));
        venda.FormaPagamento = FormaPagamento.CartaoCredito;
        venda.Adquirente = "Stone";
        venda.ValorTaxa = 4m;
        venda.PrevisaoRecebimento = new DateOnly(2026, 12, 31);
        _db.Lancamentos.AddRange(
            venda,
            L(200m, StatusLancamento.Realizado, new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 3)),
            L(70m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vence: new DateOnly(2027, 1, 20)),
            L(55m, StatusLancamento.Previsto, new DateOnly(2026, 5, 1), vence: new DateOnly(2026, 5, 10)),
            L(45m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vence: new DateOnly(2026, 12, 9)));
        await _db.SaveChangesAsync();
        var repo = new ClinicaRepositorio(_db);
        var servico = new LeituraDaPrevisaoService(repo, new PrevisaoDeRecebimentoService(repo, new PrecoConvenioService(repo), new ParametrosService(repo)));

        var p = await servico.LerAsync(Hoje);

        p.MesAtual.Particular.Should().Be(new ParteDaPrevisao(200m, 0m));
        p.MesAtual.Cartao.Should().Be(new ParteDaPrevisao(0m, 96m));
        p.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Particular.AEntrar.Should().Be(70m);
        p.AtrasadoAReceber.Should().Be(100m, "a de maio está fora da janela, mas continua atrasada");
    }
}
