using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A PREVISÃO DE RECEBIMENTO do mês, o destaque da Mesa da direção ao entrar (Lucas, 21/12/2026: "a gente
/// quer ter já um bom de previsão de recebimento"; antes a Mesa abria no "Recebido"). Particular e convênio,
/// cada um com o que já entrou dentro. O convênio vem do atendimento × tabela pelo prazo, nunca da guia.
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

    [Fact]
    public void Particular_soma_o_que_entrou_e_o_que_ainda_vence_no_mes_e_deixa_o_atrasado_fora()
    {
        var lancamentos = new[]
        {
            Entrada(200m, StatusLancamento.Realizado, new DateOnly(2026, 12, 3), pagamento: new DateOnly(2026, 12, 3)),
            Entrada(150m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 20)),
            // Venceu antes de hoje: está em Quem me deve, não na previsão.
            Entrada(90m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 10)),
            // Vence hoje: ainda conta.
            Entrada(30m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: Hoje),
            Entrada(999m, StatusLancamento.Cancelado, new DateOnly(2026, 12, 5)),
            new LancamentoFinanceiro { Tipo = TipoLancamento.Saida, Valor = 500m, Status = StatusLancamento.Realizado, Data = new DateOnly(2026, 12, 4), DataPagamento = new DateOnly(2026, 12, 4) }
        };

        var p = EntradaDoMes.Montar(Hoje, lancamentos, []);

        Assert.Equal(200m, p.ParticularRecebido);
        Assert.Equal(180m, p.ParticularAReceber);
        Assert.Equal(380m, p.Particular);
        Assert.Equal(0m, p.Convenio);
        Assert.Equal(380m, p.Total);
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

        var p = EntradaDoMes.Montar(Hoje, lancamentos, atendimentos);

        Assert.Equal(120m, p.ConvenioRecebido);
        Assert.Equal(80m + 60m, p.ConvenioAReceber); // Unimed 200 previsto − 120 pago; Cassi 60
        Assert.Equal(260m, p.Convenio);
        Assert.Equal(0m, p.Particular);
        Assert.Equal(3, p.AtendimentosDoConvenio);
        Assert.Equal(1, p.AtendimentosSemPreco);
    }

    [Fact]
    public void Convenio_que_pagou_mais_do_que_o_previsto_nao_fica_com_a_receber_negativo()
    {
        var p = EntradaDoMes.Montar(Hoje,
            [Entrada(500m, StatusLancamento.Realizado, new DateOnly(2026, 12, 2), pagamento: new DateOnly(2026, 12, 2), convenio: "Unimed")],
            [Atendimento(1, "Unimed", 100m, new DateOnly(2026, 12, 20))]);

        Assert.Equal(500m, p.ConvenioRecebido);
        Assert.Equal(0m, p.ConvenioAReceber);
        Assert.Equal(500m, p.Total);
        Assert.Equal(1.0, p.FracaoRecebida, 3);
    }

    [Fact]
    public void A_receita_prevista_da_guia_nao_entra_e_particular_ou_a_definir_nao_contam_como_convenio()
    {
        var p = EntradaDoMes.Montar(Hoje,
        [
            // A receita prevista ligada ao código de faturamento é a guia: não é base de nada.
            Entrada(300m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 25), convenio: "Unimed", codigoId: 7),
            Entrada(40m, StatusLancamento.Previsto, new DateOnly(2026, 12, 1), vencimento: new DateOnly(2026, 12, 25), codigoId: 8),
            Entrada(70m, StatusLancamento.Realizado, new DateOnly(2026, 12, 2), pagamento: new DateOnly(2026, 12, 2), convenio: ConvenioCadastro.CodigoParticular),
            Entrada(20m, StatusLancamento.Realizado, new DateOnly(2026, 12, 2), pagamento: new DateOnly(2026, 12, 2), convenio: ConvenioCadastro.CodigoADefinir)
        ], []);

        Assert.Equal(90m, p.ParticularRecebido);
        Assert.Equal(0m, p.ParticularAReceber);
        Assert.Equal(0m, p.Convenio);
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

        var p = EntradaDoMes.Montar(Hoje, lancamentos, atendimentos);

        Assert.Equal(630m, p.ConvenioRecebido);
        Assert.Equal(120m + 40m, p.ConvenioSemPrazoAReceber); // Petrobras 150 − 30 pago por dezembro; Amil 40
        Assert.Equal(160m, p.ConvenioAReceber);               // a Unimed com prazo já foi paga (100 − 100)
        Assert.Equal(790m, p.Convenio);
        Assert.Equal(4, p.AtendimentosDoConvenio);
        Assert.Equal(1, p.AtendimentosSemPreco);
        Assert.Equal(p.Recebido + p.AReceber, p.Total);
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

        var p = EntradaDoMes.Montar(Hoje, lancamentos, atendimentos);

        Assert.Equal(80m, p.ParticularAReceber);
        Assert.Equal(0m, p.ParticularRecebido);
        Assert.Equal(45m, p.ConvenioRecebido);
        Assert.Equal(300m, p.ConvenioAReceber);
        Assert.Equal(300m, p.ConvenioSemPrazoAReceber);
        Assert.Equal(45m + 300m + 80m, p.Total);
    }

    [Fact]
    public void Com_todo_convenio_com_prazo_nao_ha_parte_sem_prazo_e_a_mesa_nao_diz_nada()
    {
        var p = EntradaDoMes.Montar(Hoje, [],
            [Atendimento(1, "Unimed", 100m, new DateOnly(2026, 12, 20), data: new DateOnly(2026, 12, 1))]);

        Assert.Equal(100m, p.ConvenioAReceber);
        Assert.Equal(0m, p.ConvenioSemPrazoAReceber);
        Assert.Null(MesaDaDirecaoNaTela.NotaDoConvenioSemPrazo(p));
        Assert.Null(MesaDaDirecaoNaTela.NotaDoConvenioSemPrazo(null));
    }

    [Fact]
    public void A_mesa_diz_quanto_da_previsao_e_convenio_sem_prazo()
    {
        var p = EntradaDoMes.Montar(Hoje, [],
            [Atendimento(1, "Petrobras", 1_250m, null, data: new DateOnly(2026, 12, 2))]);

        Assert.Equal($"inclui {MesaDaDirecaoNaTela.Dinheiro(1_250m)} de convênio sem prazo cadastrado",
            MesaDaDirecaoNaTela.NotaDoConvenioSemPrazo(p));
    }

    [Fact]
    public void Sem_nada_no_mes_a_previsao_e_zero_e_nao_divide_por_zero()
    {
        var p = EntradaDoMes.Montar(Hoje, [], []);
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
