using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// QUANTO ENTRA NO MÊS, o destaque da Visão geral ao entrar (Lucas, 21/12/2026: "a gente quer ter já um bom de previsão
/// de recebimento"). Cada origem com o que já entrou dentro. O convênio vem do atendimento × tabela pelo prazo, nunca da
/// guia. A conta é da <see cref="RegraDaPrevisao"/>, a mesma da aba Previsão de recebimento.
/// </summary>
public sealed class PrevisaoDeEntradaDoMesTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 15);

    private static LancamentoFinanceiro Entrada(decimal valor, StatusLancamento status, DateOnly data,
        DateOnly? pagamento = null, DateOnly? vencimento = null, string? convenio = null, int? codigoId = null) => new()
    {
        Tipo = TipoLancamento.Entrada, Valor = valor, Status = status, Data = data,
        DataPagamento = pagamento, DataVencimento = vencimento, ConvenioCodigo = convenio, CodigoFaturamentoId = codigoId
    };

    private static AtendimentoNaPrevisao Atendimento(int id, string convenio, decimal valor, DateOnly? previsto, bool semPreco = false,
        DateOnly? data = null) =>
        new(id, data ?? new DateOnly(2026, 11, 10), "Paciente Fictício", null, "recepcao", convenio, valor, semPreco, previsto);

    private static PrevisaoPorOrigem Montar(IReadOnlyList<LancamentoFinanceiro> lancamentos, IReadOnlyList<AtendimentoNaPrevisao> atendimentos) =>
        RegraDaPrevisao.Montar(Hoje, new DinheiroDaPrevisao(lancamentos, [], [], []), atendimentos);

    [Fact]
    public void Particular_soma_o_que_entrou_e_o_que_ainda_vence_no_mes_e_deixa_o_atrasado_fora()
    {
        var lancamentos = new[]
        {
            Entrada(200m, StatusLancamento.Realizado, new DateOnly(2026, 12, 3), pagamento: new DateOnly(2026, 12, 3)),
            Entrada(150m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 20)),
            // Venceu antes de hoje: fica fora da conta e aparece à parte, como atrasado.
            Entrada(90m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 10)),
            // Vence hoje: ainda conta.
            Entrada(30m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: Hoje),
            Entrada(999m, StatusLancamento.Cancelado, new DateOnly(2026, 12, 5)),
            new LancamentoFinanceiro { Tipo = TipoLancamento.Saida, Valor = 500m, Status = StatusLancamento.Realizado, Data = new DateOnly(2026, 12, 4), DataPagamento = new DateOnly(2026, 12, 4) }
        };

        var previsao = Montar(lancamentos, []);
        var p = previsao.MesAtual;

        Assert.Equal(200m, p.Particular.Entrou);
        Assert.Equal(180m, p.Particular.AEntrar);
        Assert.Equal(380m, p.Particular.Total);
        Assert.Equal(0m, p.Convenio.Total);
        Assert.Equal(380m, p.Total);
        Assert.Equal(90m, previsao.AtrasadoAReceber);
        Assert.Equal(500m, p.Saiu);
    }

    [Fact]
    public void Convenio_conta_o_atendimento_cujo_prazo_cai_no_mes_e_desconta_o_que_o_convenio_ja_pagou()
    {
        var atendimentos = new[]
        {
            Atendimento(1, "Unimed", 100m, new DateOnly(2026, 12, 10)),
            Atendimento(2, "Unimed", 100m, new DateOnly(2026, 12, 28)),
            Atendimento(3, "Unimed", 100m, new DateOnly(2027, 1, 10)),   // cai em janeiro: fora
            // Sem prazo e de NOVEMBRO: fora. Desde 21/12/2026 o convênio sem prazo entra pelos atendimentos
            // do PRÓPRIO mês (ver o teste do sem prazo abaixo); o do mês passado continua sem data a afirmar.
            Atendimento(4, "Petrobras", 80m, null),
            Atendimento(5, "Cassi", 60m, new DateOnly(2026, 12, 5), semPreco: true)
        };
        var lancamentos = new[]
        {
            Entrada(120m, StatusLancamento.Realizado, new DateOnly(2026, 11, 30), pagamento: new DateOnly(2026, 12, 11), convenio: "Unimed")
        };

        var previsao = Montar(lancamentos, atendimentos);
        var p = previsao.MesAtual;

        Assert.Equal(120m, p.Convenio.Entrou);
        Assert.Equal(80m, p.Convenio.AEntrar);        // Unimed 200 previsto − 120 pago
        Assert.Equal(200m, p.Convenio.Total);
        Assert.Equal(60m, previsao.AtrasadoAReceber); // a Cassi venceu dia 5 e não pagou: fora do número, à parte
        Assert.Equal(100m, previsao.Meses.Single(m => m.Mes == new DateOnly(2027, 1, 1)).Convenio.AEntrar);
        Assert.Equal(0m, p.Particular.Total);
        Assert.Equal(1, p.AtendimentosSemPreco);
    }

    [Fact]
    public void Convenio_que_pagou_mais_do_que_o_previsto_nao_fica_com_a_receber_negativo()
    {
        var previsao = Montar(
            [Entrada(500m, StatusLancamento.Realizado, new DateOnly(2026, 12, 2), pagamento: new DateOnly(2026, 12, 2), convenio: "Unimed")],
            [Atendimento(1, "Unimed", 100m, new DateOnly(2026, 12, 20))]);
        var p = previsao.MesAtual;

        Assert.Equal(500m, p.Convenio.Entrou);
        Assert.Equal(0m, p.Convenio.AEntrar);
        Assert.Equal(500m, p.Total);
        Assert.Equal(1.0, p.FracaoRecebida, 3);
    }

    [Fact]
    public void A_receita_prevista_da_guia_nao_entra_e_particular_ou_a_definir_nao_contam_como_convenio()
    {
        var previsao = Montar(
        [
            // A receita prevista ligada ao código de faturamento é a guia: não é base de nada.
            Entrada(300m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 25), convenio: "Unimed", codigoId: 7),
            Entrada(40m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 25), codigoId: 8),
            Entrada(70m, StatusLancamento.Realizado, new DateOnly(2026, 12, 2), pagamento: new DateOnly(2026, 12, 2), convenio: ConvenioCadastro.CodigoParticular),
            Entrada(20m, StatusLancamento.Realizado, new DateOnly(2026, 12, 2), pagamento: new DateOnly(2026, 12, 2), convenio: ConvenioCadastro.CodigoADefinir)
        ], []);
        var p = previsao.MesAtual;

        Assert.Equal(90m, p.Particular.Entrou);
        Assert.Equal(0m, p.Particular.AEntrar);
        Assert.Equal(0m, p.Convenio.Total);
    }

    /// <summary>
    /// Homologação 21/12/2026: com nenhuma operadora com prazo cadastrado, a previsão de dezembro mostrava
    /// "Convênio R$ 17.174 (entrou R$ 17.174)" enquanto o cartão "Convênios no mês" mostrava R$ 31.032 pela tabela.
    /// O convênio sem prazo agora entra pelos atendimentos DO MÊS × tabela, menos o que ele já pagou pela competência
    /// do mês; o pagamento de outro mês que caiu agora entrou, mas não paga a sessão deste mês.
    /// </summary>
    [Fact]
    public void Convenio_sem_prazo_entra_no_a_receber_pelos_atendimentos_do_mes_menos_o_pago_pela_competencia()
    {
        var atendimentos = new[]
        {
            Atendimento(1, "Petrobras", 100m, null, data: new DateOnly(2026, 12, 3)),
            Atendimento(2, "Petrobras", 50m, null, data: new DateOnly(2026, 12, 10)),
            Atendimento(3, "Petrobras", 70m, null, data: new DateOnly(2026, 11, 20)),               // mês passado: fora
            Atendimento(4, "Amil", 40m, null, semPreco: true, data: new DateOnly(2026, 12, 12)),     // conta o que tem preço
            Atendimento(5, "Unimed", 100m, new DateOnly(2026, 12, 10), data: new DateOnly(2026, 11, 10)) // com prazo
        };
        var lancamentos = new[]
        {
            // Pagamento de dezembro (Demonstrativos grava a competência no dia 1º): desconta da Petrobras de dezembro.
            Entrada(30m, StatusLancamento.Realizado, new DateOnly(2026, 12, 1), pagamento: new DateOnly(2026, 12, 14), convenio: "Petrobras"),
            // Pagamento de NOVEMBRO que caiu em dezembro: entrou, e não desconta das sessões de dezembro.
            Entrada(500m, StatusLancamento.Realizado, new DateOnly(2026, 11, 1), pagamento: new DateOnly(2026, 12, 5), convenio: "Petrobras"),
            Entrada(100m, StatusLancamento.Realizado, new DateOnly(2026, 11, 1), pagamento: new DateOnly(2026, 12, 11), convenio: "Unimed")
        };

        var previsao = Montar(lancamentos, atendimentos);
        var p = previsao.MesAtual;

        Assert.Equal(630m, p.Convenio.Entrou);
        Assert.Equal(120m + 40m, p.ConvenioSemPrazo); // Petrobras 150 − 30 pago por dezembro; Amil 40
        Assert.Equal(160m, p.Convenio.AEntrar);               // a Unimed com prazo já foi paga (100 − 100)
        Assert.Equal(790m, p.Convenio.Total);
        Assert.Equal(3, p.Itens.Sum(i => i.Quantidade)); // dois da Petrobras e um da Amil
        Assert.Equal(1, p.AtendimentosSemPreco);
        Assert.Equal(p.Entrou + p.AEntrar, p.Total);
    }

    [Fact]
    public void A_conta_a_receber_de_convenio_lancada_em_Contas_nao_soma_com_os_atendimentos()
    {
        var atendimentos = new[] { Atendimento(1, "Petrobras", 300m, null, data: new DateOnly(2026, 12, 4)) };
        var lancamentos = new[]
        {
            // O mesmo dinheiro que os atendimentos já contam, lançado à mão em Contas: com o código, e só com a forma.
            Entrada(300m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 20), convenio: "Petrobras"),
            new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Valor = 300m, Status = StatusLancamento.Previsto, Data = new DateOnly(2026, 12, 1),
                DataVencimento = new DateOnly(2026, 12, 22), FormaPagamento = FormaPagamento.Convenio
            },
            // Convênio que pagou com a forma Convênio e sem código: é dinheiro de convênio, não particular.
            new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Valor = 45m, Status = StatusLancamento.Realizado, Data = new DateOnly(2026, 12, 2),
                DataPagamento = new DateOnly(2026, 12, 2), FormaPagamento = FormaPagamento.Convenio
            },
            Entrada(80m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 20))
        };

        var previsao = Montar(lancamentos, atendimentos);
        var p = previsao.MesAtual;

        Assert.Equal(80m, p.Particular.AEntrar);
        Assert.Equal(0m, p.Particular.Entrou);
        Assert.Equal(45m, p.Convenio.Entrou);
        Assert.Equal(300m, p.Convenio.AEntrar);
        Assert.Equal(300m, p.ConvenioSemPrazo);
        Assert.Equal(45m + 300m + 80m, p.Total);
    }

    [Fact]
    public void Com_todo_convenio_com_prazo_nao_ha_parte_sem_prazo()
    {
        var previsao = Montar([],
            [Atendimento(1, "Unimed", 100m, new DateOnly(2026, 12, 20), data: new DateOnly(2026, 12, 1))]);
        var p = previsao.MesAtual;

        Assert.Equal(100m, p.Convenio.AEntrar);
        Assert.Equal(0m, p.ConvenioSemPrazo);
    }

    [Fact]
    public void O_mes_diz_quanto_da_previsao_e_convenio_sem_prazo_e_as_semanas_nao_o_contam()
    {
        var previsao = Montar([], [Atendimento(1, "Petrobras", 1_250m, null, data: new DateOnly(2026, 12, 2))]);

        Assert.Equal(1_250m, previsao.MesAtual.ConvenioSemPrazo);
        Assert.Equal(1_250m, previsao.MesAtual.Total);
        Assert.All(previsao.Semanas(4), s => Assert.Equal(0m, s.Entra)); // sem prazo não há data a afirmar
    }

    /// <summary>
    /// Homologação 21/12/2026: um pagamento velho de teste, gravado com o nome da variável no lugar do código (D67, já
    /// corrigido), virava uma linha "_convenioDoPagamento R$ 0 sem prazo". O dinheiro entrou e conta; linha a receber,
    /// só de quem teve atendimento.
    /// </summary>
    [Fact]
    public void Pagamento_com_codigo_desconhecido_conta_como_entrada_e_nao_cria_linha_a_receber()
    {
        var dia = new DateOnly(2026, 12, 10);
        var previsao = Montar(
        [
            Entrada(50m, StatusLancamento.Realizado, dia, pagamento: dia, convenio: "_convenioDoPagamento"),
            Entrada(20m, StatusLancamento.Realizado, dia, pagamento: dia, convenio: "Unimed")
        ], [Atendimento(1, "Unimed", 120m, null, data: dia)]);

        var p = previsao.MesAtual;
        Assert.Equal(70m, p.Convenio.Entrou);
        Assert.Equal(100m, p.Convenio.AEntrar);
        Assert.Single(p.Itens);
        Assert.DoesNotContain(p.Itens, i => i.De.Contains("convenioDoPagamento"));
    }

    [Fact]
    public void Sem_nada_no_mes_a_previsao_e_zero_e_nao_divide_por_zero()
    {
        var previsao = Montar([], []);
        var p = previsao.MesAtual;

        Assert.Equal(0m, p.Total);
        Assert.Equal(0, p.FracaoRecebida);
    }

    [Fact]
    public void A_janela_dos_atendimentos_cobre_o_maior_prazo_mais_um_mes()
    {
        Assert.Equal(31, EntradaDoMes.JanelaDosAtendimentos([]));
        Assert.Equal(121, EntradaDoMes.JanelaDosAtendimentos([new PrazoDePagamento(30, "Atendimento"), new PrazoDePagamento(90, "Competencia")]));
        Assert.Equal(400, EntradaDoMes.JanelaDosAtendimentos([new PrazoDePagamento(900, "Atendimento")]));
    }
}
