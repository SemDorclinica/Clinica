using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a tela de Contas (Blazor, out/2026) afirma — as frases que moravam no
/// ContasViewModel do WPF e subiram para <see cref="ContasDaTela"/>.
/// </summary>
public class ContasDaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 15);

    private static LancamentoFinanceiro Conta(TipoLancamento tipo, int diasAteVencer, decimal valor = 100m) => new()
    {
        Tipo = tipo,
        Descricao = "Conta",
        Valor = valor,
        Status = StatusLancamento.Previsto,
        Data = Hoje,
        DataVencimento = Hoje.AddDays(diasAteVencer)
    };

    [Theory]
    [InlineData(null, "sem vencimento")]
    [InlineData(0, "vence HOJE")]
    [InlineData(1, "vence amanhã")]
    [InlineData(-5, "venceu faz 5 dias")]
    [InlineData(-1, "venceu ontem")]
    [InlineData(-739969, "data de vencimento inválida")]
    [InlineData(12, "em 12 dias")]
    public void O_prazo_sai_em_palavras(int? dias, string esperado)
        => Assert.Equal(esperado, ContasDaTela.Prazo(dias));

    [Fact]
    public void A_parcela_entra_na_descricao()
    {
        var l = Conta(TipoLancamento.Saida, 3);
        l.Descricao = "Reforma da recepção";
        Assert.Equal("Reforma da recepção", ContasDaTela.Descricao(l));
        l.NumeroParcelaConta = 2;
        l.TotalParcelasConta = 6;
        Assert.Equal("Reforma da recepção — 2/6", ContasDaTela.Descricao(l));
    }

    [Fact]
    public void O_contexto_pula_o_que_nao_esta_preenchido_e_o_fornecedor_vence_o_paciente()
    {
        var l = Conta(TipoLancamento.Entrada, 3);
        l.Paciente = new Paciente { Nome = "Ana" };
        l.Categoria = new CategoriaFinanceira { Nome = "Particular" };
        Assert.Equal("Ana · Particular", ContasDaTela.Contexto(l));

        l.Contraparte = "Convênio X";
        l.DocumentoReferencia = "NF 123";
        Assert.Equal("Convênio X · NF 123 · Particular", ContasDaTela.Contexto(l));

        var vazio = Conta(TipoLancamento.Saida, 1);
        Assert.Equal(string.Empty, ContasDaTela.Contexto(vazio));
    }

    [Fact]
    public void O_resumo_conta_as_vencidas_DA_LISTA_filtrada()
    {
        var abertas = new[]
        {
            Conta(TipoLancamento.Saida, -2), Conta(TipoLancamento.Saida, 4),
            Conta(TipoLancamento.Entrada, -10), Conta(TipoLancamento.Entrada, -1)
        };
        var aPagar = ContasDaTela.Filtrar(abertas, TipoLancamento.Saida);
        Assert.Equal(2, aPagar.Count);
        // A receber vencida não pode aparecer na frase de "só a pagar".
        Assert.Equal("2 contas a pagar · 1 JÁ VENCIDA.", ContasDaTela.Resumo(aPagar, TipoLancamento.Saida, 30, Hoje));
        Assert.Equal("4 contas em aberto · 3 JÁ VENCIDAS.", ContasDaTela.Resumo(abertas, null, 30, Hoje));
    }

    [Fact]
    public void O_resumo_diz_nenhuma_vencida_e_diz_o_recorte_quando_esta_vazio()
    {
        var abertas = new[] { Conta(TipoLancamento.Saida, 4) };
        Assert.Equal("1 conta em aberto, nenhuma vencida.", ContasDaTela.Resumo(abertas, null, 30, Hoje));
        Assert.Equal("Nada a receber vencendo nos próximos 15 dias.",
            ContasDaTela.Resumo(ContasDaTela.Filtrar(abertas, TipoLancamento.Entrada), TipoLancamento.Entrada, 15, Hoje));
        Assert.Equal("Nada em aberto vencendo nos próximos 7 dias.", ContasDaTela.Resumo([], null, 7, Hoje));
    }

    [Fact]
    public void A_vigencia_da_conta_fixa_diz_o_prazo_ou_a_falta_dele()
    {
        var r = new LancamentoRecorrente { PrimeiroVencimento = new DateOnly(2026, 1, 5) };
        Assert.Equal("desde 05/01/2026, sem prazo", ContasDaTela.Vigencia(r));
        r.UltimoVencimento = new DateOnly(2026, 12, 5);
        Assert.Equal("de 05/01/2026 até 05/12/2026", ContasDaTela.Vigencia(r));
    }

    [Fact]
    public void O_desfecho_da_geracao_separa_falha_nada_a_fazer_e_nada_para_rodar()
    {
        var ate = new DateOnly(2026, 11, 14);
        var (erro, texto) = ContasDaTela.DesfechoDaGeracao(new ResultadoGeracaoContas(2, 0, ["Luz"]), ate);
        Assert.True(erro);
        Assert.Equal("2 conta(s) gerada(s), mas houve falha em: Luz", texto);

        Assert.Equal((false, "3 conta(s) prevista(s) criada(s) até 14/11/2026."),
            ContasDaTela.DesfechoDaGeracao(new ResultadoGeracaoContas(3, 1, []), ate));
        Assert.Equal((false, "Nada a criar — as 4 ocorrência(s) do período já existem."),
            ContasDaTela.DesfechoDaGeracao(new ResultadoGeracaoContas(0, 4, []), ate));
        Assert.Equal((false, "Nenhuma conta fixa ativa com vencimento no período."),
            ContasDaTela.DesfechoDaGeracao(new ResultadoGeracaoContas(0, 0, []), ate));
    }

    [Fact]
    public void O_lado_separa_vencido_semana_e_a_vencer_sem_misturar_o_outro_lado()
    {
        var semVencimento = Conta(TipoLancamento.Saida, 0, 999m);
        semVencimento.DataVencimento = null;
        var abertas = new[]
        {
            Conta(TipoLancamento.Saida, -3, 50m),   // vencida
            Conta(TipoLancamento.Saida, 0, 10m),    // vence hoje: semana, não vencida
            Conta(TipoLancamento.Saida, 7, 20m),    // último dia da semana
            Conta(TipoLancamento.Saida, 8, 40m),    // fora da semana, ainda a vencer
            Conta(TipoLancamento.Entrada, -1, 500m), // o outro lado não entra
            semVencimento
        };

        var r = ContasDaTela.Lado(abertas, TipoLancamento.Saida, Hoje);

        Assert.Equal(50m, r.Vencido);
        Assert.Equal(1, r.QuantasVencidas);
        Assert.Equal(30m, r.NaSemana);
        Assert.Equal(2, r.QuantasNaSemana);
        Assert.Equal(70m, r.AVencer);   // a semana está dentro do a vencer
        Assert.Equal(3, r.QuantasAVencer);
    }

    [Fact]
    public void A_nota_conta_em_palavras()
    {
        Assert.Equal("nenhuma conta", ContasDaTela.Quantas(0));
        Assert.Equal("1 conta", ContasDaTela.Quantas(1));
        Assert.Equal("4 contas", ContasDaTela.Quantas(4));
    }

    [Fact]
    public void D11_D12_a_baixa_diz_se_quitou_e_a_conta_a_receber_fala_de_recebimento()
    {
        Assert.Equal("Conta paga por inteiro: quitada.", ContasDaTela.MensagemDaBaixa(TipoLancamento.Saida, 0m));
        Assert.Equal("Conta recebida por inteiro: quitada.", ContasDaTela.MensagemDaBaixa(TipoLancamento.Entrada, 0m));
        Assert.Equal("Baixa parcial registrada. Ficam em aberto R$ 6,55.", ContasDaTela.MensagemDaBaixa(TipoLancamento.Saida, 6.55m));
        Assert.Equal("Data do recebimento", ContasDaTela.RotuloDaDataDaBaixa(TipoLancamento.Entrada));
        Assert.Equal("Valor recebido", ContasDaTela.RotuloDoValorDaBaixa(TipoLancamento.Entrada));
        Assert.Equal("Data do pagamento", ContasDaTela.RotuloDaDataDaBaixa(TipoLancamento.Saida));
        Assert.Equal("Valor efetivamente pago", ContasDaTela.RotuloDoValorDaBaixa(TipoLancamento.Saida));
    }

    // ---------------- O grupo das contas de convênio (homologação 21/12/2026) ----------------

    private static readonly CategoriaFinanceira Convenios = new() { Id = 7, Nome = "Convênios", Tipo = TipoLancamento.Entrada };

    private static int _proximoId = 100;

    /// <summary>Uma receita de convênio a receber, como a guia baixada a lança: forma Convênio, código do catálogo, atendimento.</summary>
    private static LancamentoFinanceiro DoConvenio(string codigo, string? contraparte, int diasAteVencer, decimal valor, int? atendimento,
        CategoriaFinanceira? categoria = null) => new()
    {
        Id = ++_proximoId,
        Tipo = TipoLancamento.Entrada,
        Descricao = $"{codigo} — acupuntura",
        Valor = valor,
        Status = StatusLancamento.Previsto,
        Data = Hoje,
        DataVencimento = Hoje.AddDays(diasAteVencer),
        FormaPagamento = FormaPagamento.Convenio,
        ConvenioCodigo = codigo,
        Contraparte = contraparte,
        AtendimentoId = atendimento,
        Categoria = categoria ?? Convenios,
        CategoriaFinanceiraId = (categoria ?? Convenios).Id
    };

    [Fact]
    public void As_contas_do_mesmo_convenio_no_mesmo_vencimento_viram_uma_linha_e_o_resto_fica_como_estava()
    {
        var aluguel = Conta(TipoLancamento.Saida, 3, 2_000m);
        var particular = Conta(TipoLancamento.Entrada, 25, 180m);
        // A sessão com eletro tem duas contas (acupuntura e eletro) e é UM atendimento.
        var u1 = DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 25, 85m, atendimento: 1);
        var u2 = DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 25, 40m, atendimento: 1);
        var u3 = DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 25, 85m, atendimento: 2);
        var amil = DoConvenio("Amil", "Amil", 25, 140m, atendimento: 3);
        var unimedOutroDia = DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 40, 85m, atendimento: 4);
        // Na ordem em que o banco devolve: por vencimento.
        var lista = new[] { aluguel, u1, particular, u2, amil, u3, unimedOutroDia };

        var linhas = ContasDaTela.Agrupar(lista);

        Assert.Equal(5, linhas.Count);
        Assert.Same(aluguel, linhas[0].Conta);
        var grupo = linhas[1].Grupo;
        Assert.NotNull(grupo);
        Assert.Equal(new[] { u1, u2, u3 }, grupo!.Contas);
        Assert.Equal("Unimed Costa do Sol", grupo.Convenio);
        Assert.Equal(Hoje.AddDays(25), grupo.Vencimento);
        Assert.Equal(210m, grupo.Total);
        Assert.Equal(2, grupo.Atendimentos);
        Assert.Same(particular, linhas[2].Conta);
        Assert.Same(amil, linhas[3].Conta);          // um convênio com uma conta só no dia não vira grupo
        Assert.Same(unimedOutroDia, linhas[4].Conta); // outro vencimento, outra linha

        // Nada some nem dobra: o que a tabela desenha soma o mesmo que a lista.
        var desenhado = linhas.SelectMany(l => l.Grupo?.Contas ?? new[] { l.Conta! }).ToList();
        Assert.Equal(lista.OrderBy(l => l.Id), desenhado.OrderBy(l => l.Id));
        Assert.Equal(lista.Sum(l => l.Valor), linhas.Sum(l => l.Grupo?.Total ?? l.Conta!.Valor));
    }

    [Fact]
    public void O_titulo_do_grupo_conta_atendimentos_e_o_detalhe_conta_as_contas()
    {
        var g = Assert.Single(ContasDaTela.Agrupar(
        [
            DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 25, 85m, 1), DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 25, 40m, 1),
            DoConvenio("UnimedPadrao", "Unimed Costa do Sol", 25, 85m, 2)
        ])).Grupo!;
        Assert.Equal("Unimed Costa do Sol · 2 atendimentos", ContasDaTela.TituloDoGrupo(g));
        Assert.Equal("3 contas a receber, vencem juntas em 09/11/2026", ContasDaTela.DetalheDoGrupo(g));

        var um = Assert.Single(ContasDaTela.Agrupar([DoConvenio("Amil", "Amil", 2, 1m, 9), DoConvenio("Amil", "Amil", 2, 1m, 9)])).Grupo!;
        Assert.Equal("Amil · 1 atendimento", ContasDaTela.TituloDoGrupo(um));
    }

    [Fact]
    public void Nao_agrupa_o_que_nao_e_receita_de_convenio_nem_mistura_categoria_ou_convenio()
    {
        var outraCategoria = new CategoriaFinanceira { Id = 8, Nome = "Outras receitas", Tipo = TipoLancamento.Entrada };
        var saidaComFormaConvenio = DoConvenio("UnimedPadrao", null, 5, 10m, null);
        saidaComFormaConvenio.Tipo = TipoLancamento.Saida;
        var particularA = Conta(TipoLancamento.Entrada, 5, 50m);
        var particularB = Conta(TipoLancamento.Entrada, 5, 50m);
        var lista = new[]
        {
            saidaComFormaConvenio, DoConvenio("UnimedPadrao", null, 5, 10m, null),
            DoConvenio("UnimedPadrao", null, 5, 10m, null, outraCategoria), DoConvenio("Amil", null, 5, 10m, null),
            particularA, particularB
        };

        var linhas = ContasDaTela.Agrupar(lista);

        Assert.All(linhas, l => Assert.Null(l.Grupo));
        Assert.Equal(lista, linhas.Select(l => l.Conta!));
    }

    [Fact]
    public void A_conta_ligada_a_guia_sem_a_forma_convenio_tambem_e_do_convenio_e_o_codigo_nao_vira_nome()
    {
        var a = DoConvenio("UnimedPadrao", null, 10, 85m, 1);
        var b = DoConvenio("unimedpadrao ", null, 10, 40m, 2);
        b.FormaPagamento = null;
        b.CodigoFaturamentoId = 55;
        Assert.True(ContasDaTela.EhDeConvenio(b));

        var g = Assert.Single(ContasDaTela.Agrupar([a, b])).Grupo!;

        Assert.Equal(2, g.Contas.Count);
        // Sem contraparte, o nome sai do catálogo — nunca o código interno (D19).
        Assert.NotEqual("UnimedPadrao", g.Convenio);
        Assert.Contains("Unimed", g.Convenio);
    }

    [Fact]
    public void Conta_de_convenio_sem_como_dizer_de_qual_convenio_fica_sozinha()
    {
        var a = DoConvenio("X", null, 10, 85m, 1);
        var b = DoConvenio("X", null, 10, 40m, 2);
        a.ConvenioCodigo = b.ConvenioCodigo = null;
        Assert.Null(ContasDaTela.ConvenioDaConta(a));
        Assert.All(ContasDaTela.Agrupar([a, b]), l => Assert.Null(l.Grupo));
    }
}
