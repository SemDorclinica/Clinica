using Clinica.Application.CentroDeComando;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// Recuperação por competência (Centro de comando do Gerente, dez/2026) — as contas puras.
///
/// O que estes testes protegem:
/// 1. **Uma situação por guia**, na ordem da evidência mais forte; nada contado duas vezes.
/// 2. **Não apurado não é zero**: guia sem preço conta como guia, não como R$ 0,00.
/// 3. **Demonstrativo não é crédito em conta**: "conciliado" só com o extrato.
/// 4. **A previsão só usa o que tem lastro** (Financeiro, demonstrativo aceito, histórico).
/// </summary>
public class RecuperacaoPorCompetenciaTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 13);
    private static readonly DateOnly Competencia = new(2026, 10, 1);
    private static readonly PrazoDeReferencia Prazo30 = new(30, 5, true);

    internal static GuiaDaCompetencia Guia(
        int id, DateOnly? dia = null, string? numero = null, bool baixada = true, DateOnly? baixa = null,
        StatusLoteTiss? lote = StatusLoteTiss.Enviado, StatusGlosa glosa = StatusGlosa.SemGlosa,
        decimal? tabela = 100m, decimal? recebido = null, bool conciliado = false,
        decimal? previsto = null, DateOnly? vencimento = null, string? carteira = null)
    {
        var d = dia ?? new DateOnly(2026, 10, 10);
        return new GuiaDaCompetencia(
            id, 1000 + id, d, $"Paciente fictício {id}", carteira ?? $"0000{id}", TipoCodigo.Acupuntura,
            numero ?? $"G-{id}", baixada, baixada ? baixa ?? d : null,
            lote is null ? null : 500 + id, lote, lote is StatusLoteTiss.Enviado or StatusLoteTiss.Processado ? d.AddDays(5) : null,
            null, glosa, glosa == StatusGlosa.SemGlosa ? null : "1705 fictícia",
            tabela, recebido, recebido is null ? null : d.AddDays(30), conciliado, previsto, vencimento);
    }

    // ------------------------------------------------------------------ operadoras

    [Theory]
    [InlineData(Convenio.UnimedPadrao, OperadoraRecuperacao.UnimedCostaDoSol)]
    [InlineData(Convenio.UnimedIntercambio, OperadoraRecuperacao.UnimedCostaDoSol)]
    [InlineData(Convenio.Amil, OperadoraRecuperacao.Amil)]
    [InlineData(Convenio.Petrobras, OperadoraRecuperacao.SaudePetrobras)]
    public void Familia_embutida_tem_operadora(Convenio familia, OperadoraRecuperacao esperada)
        => OperadorasDaRecuperacao.Classificar(familia, null).Should().Be(esperada);

    [Fact]
    public void Personalizado_pelo_nome_do_codigo()
    {
        OperadorasDaRecuperacao.Classificar(Convenio.Personalizado, "SulAmericaFicticia").Should().Be(OperadoraRecuperacao.SulAmerica);
        OperadorasDaRecuperacao.Classificar(Convenio.Personalizado, "BradescoFicticio").Should().BeNull();
    }

    [Theory]
    [InlineData("302953", OperadoraRecuperacao.UnimedCostaDoSol)]
    [InlineData("006246", OperadoraRecuperacao.SulAmerica)]
    [InlineData("000043", OperadoraRecuperacao.SulAmerica)]
    [InlineData("422631", OperadoraRecuperacao.SaudePetrobras)]
    [InlineData("326305", OperadoraRecuperacao.Amil)]
    public void Registro_ans_reconhecido(string registro, OperadoraRecuperacao esperada)
        => OperadorasDaRecuperacao.DoRegistroAns(registro).Should().Be(esperada);

    [Fact]
    public void Registro_desconhecido_nao_vira_operadora()
    {
        OperadorasDaRecuperacao.DoRegistroAns("999999").Should().BeNull();
        OperadorasDaRecuperacao.DoRegistroAns(null).Should().BeNull();
        OperadorasDaRecuperacao.AceitaArquivo(OperadoraRecuperacao.UnimedCostaDoSol).Should().BeFalse();
    }

    // ------------------------------------------------------------------ fechamento

    [Fact]
    public void Cada_guia_tem_uma_situacao_na_ordem_da_evidencia()
    {
        var hoje = Hoje;
        CalculoDoFechamento.Classificar(Guia(1, recebido: 100m), hoje, Prazo30).Situacao.Should().Be(SituacaoDaGuia.Recebida);
        // Recebido vence o previsto e a glosa.
        CalculoDoFechamento.Classificar(Guia(2, recebido: 100m, previsto: 100m, glosa: StatusGlosa.Glosada), hoje, Prazo30)
            .Situacao.Should().Be(SituacaoDaGuia.Recebida);
        CalculoDoFechamento.Classificar(Guia(3, previsto: 100m, glosa: StatusGlosa.Glosada), hoje, Prazo30)
            .Situacao.Should().Be(SituacaoDaGuia.PrevistaNoFinanceiro);
        CalculoDoFechamento.Classificar(Guia(4, glosa: StatusGlosa.Reapresentada), hoje, Prazo30).Situacao.Should().Be(SituacaoDaGuia.EmDiscussao);
        CalculoDoFechamento.Classificar(Guia(5, baixada: false, lote: null), hoje, Prazo30).Situacao.Should().Be(SituacaoDaGuia.NaoEnviada);
        CalculoDoFechamento.Classificar(Guia(6, lote: null), hoje, Prazo30).Explicacao.Should().Contain("fora de lote");
        CalculoDoFechamento.Classificar(Guia(7, lote: StatusLoteTiss.Gerado), hoje, Prazo30).Explicacao.Should().Contain("ainda não foi enviado");
        CalculoDoFechamento.Classificar(Guia(8, baixa: new DateOnly(2026, 11, 20)), hoje, Prazo30).Situacao.Should().Be(SituacaoDaGuia.AguardandoOperadora);
        CalculoDoFechamento.Classificar(Guia(9, baixa: new DateOnly(2026, 10, 10)), hoje, Prazo30).Situacao.Should().Be(SituacaoDaGuia.SemExplicacao);
    }

    [Fact]
    public void Glosa_recuperada_nao_e_discussao()
    {
        CalculoDoFechamento.Classificar(Guia(1, glosa: StatusGlosa.Recuperada, baixa: new DateOnly(2026, 11, 20)), Hoje, Prazo30)
            .Situacao.Should().Be(SituacaoDaGuia.AguardandoOperadora);
    }

    [Fact]
    public void Prazo_conta_da_baixa_e_o_dia_limite_ainda_e_aguardando()
    {
        var g = Guia(1, baixa: Hoje.AddDays(-30));
        CalculoDoFechamento.DataEsperada(g, Prazo30).Should().Be(Hoje);
        CalculoDoFechamento.Classificar(g, Hoje, Prazo30).Situacao.Should().Be(SituacaoDaGuia.AguardandoOperadora);
        CalculoDoFechamento.Classificar(g, Hoje.AddDays(1), Prazo30).Situacao.Should().Be(SituacaoDaGuia.SemExplicacao);
    }

    [Fact]
    public void Fechamento_soma_sem_contar_duas_vezes()
    {
        var guias = new[]
        {
            Guia(1, recebido: 100m, conciliado: true),
            Guia(2, recebido: 70m),                                   // a menor, sem glosa → 30 sem explicação
            Guia(3, recebido: 60m, glosa: StatusGlosa.Glosada),       // a menor com glosa → 40 em discussão
            Guia(4, previsto: 95m, vencimento: Hoje.AddDays(10)),
            Guia(5, glosa: StatusGlosa.Glosada),
            Guia(6, baixa: new DateOnly(2026, 11, 20)),
            Guia(7, baixada: false, lote: null),
            Guia(8, baixa: new DateOnly(2026, 10, 1)),
            Guia(9, baixa: new DateOnly(2026, 10, 2), tabela: null),  // sem preço: não apurado
        };

        var f = CalculoDoFechamento.Calcular(OperadoraRecuperacao.Amil, new DateOnly(2026, 10, 17), Hoje, guias, Prazo30);

        f.Competencia.Should().Be(Competencia);
        f.Atendimentos.Should().Be(9);
        f.Producao.Should().Be(new Parcela(9, 800m, 1));
        f.GuiasEmitidas.Should().Be(8);
        f.GuiasEnviadas.Should().Be(8);
        f.Recebido.Should().Be(new Parcela(3, 230m, 0));
        f.RecebidoConciliado.Should().Be(100m);
        f.PrevistoNoFinanceiro.Should().Be(new Parcela(1, 95m, 0));
        f.EmDiscussao.Should().Be(new Parcela(2, 140m, 0));
        f.AguardandoOperadora.Should().Be(new Parcela(1, 100m, 0));
        f.NaoEnviado.Should().Be(new Parcela(1, 100m, 0));
        f.SemExplicacao.Should().Be(new Parcela(2, 100m, 1));
        f.DiferencasAMenor.Should().Be(30m);
        f.ValorSemExplicacao.Should().Be(130m);
        f.Linhas.Select(l => l.Guia.CodigoId).Should().HaveCount(9).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void Recebida_sem_extrato_nao_e_conciliada()
    {
        var f = CalculoDoFechamento.Calcular(OperadoraRecuperacao.Amil, Competencia, Hoje, [Guia(1, recebido: 100m)], Prazo30);
        f.RecebidoConciliado.Should().Be(0m);
        f.Linhas[0].Explicacao.Should().Contain("extrato ainda não confirmou");
    }

    [Fact]
    public void Prazo_pela_mediana_e_sem_amostra_fica_fixo()
    {
        PrazoDeReferencia.DoHistorico([30, 35, 32]).Should().Be(new PrazoDeReferencia(32, 3, true));
        PrazoDeReferencia.DoHistorico([30, 33, 40, 20]).Should().Be(new PrazoDeReferencia(32, 4, true)); // (30+33)/2 = 31,5 → 32
        var poucos = PrazoDeReferencia.DoHistorico([10, 12]);
        poucos.PorHistorico.Should().BeFalse();
        poucos.Dias.Should().Be(PrazoDeReferencia.DiasSemHistorico);
        poucos.Amostra.Should().Be(2);
        poucos.Descricao.Should().Contain("referência fixa");
        PrazoDeReferencia.DoHistorico([-3, 10, 12]).PorHistorico.Should().BeFalse("atraso negativo é dado ruim, não amostra");
    }

    // ------------------------------------------------------------------ previsão

    [Fact]
    public void Previsao_separa_os_estados_e_as_faixas()
    {
        var guias = new[]
        {
            Guia(1, recebido: 100m),
            Guia(2, previsto: 90m, vencimento: Hoje.AddDays(5)),
            Guia(3, previsto: 80m, vencimento: Hoje.AddDays(-2)),
            Guia(4, glosa: StatusGlosa.Glosada),
            Guia(5, baixa: Hoje.AddDays(-20)),          // histórico: +30 → em 10 dias
            Guia(6, baixa: Hoje.AddDays(-25)),          // aceito no demonstrativo: data do arquivo
            Guia(7, baixa: new DateOnly(2026, 10, 1)),  // atrasada
            Guia(8, baixada: false, lote: null),
            Guia(9, baixa: Hoje.AddDays(-1), tabela: null),
        };
        var f = CalculoDoFechamento.Calcular(OperadoraRecuperacao.Amil, Competencia, Hoje, guias, Prazo30);
        var doc = new PrevisaoDoDemonstrativo(6, 70m, Hoje.AddDays(40), "Demonstrativo de pagamento TISS");

        var p = CalculoDaPrevisao.Calcular(f, Hoje, [doc]);

        Estado(p, 1).Should().Be((EstadoDoRecebimento.Recebido, FaixaDaPrevisao.JaRecebido));
        Estado(p, 2).Should().Be((EstadoDoRecebimento.AReceberReconhecido, FaixaDaPrevisao.Ate7));
        Estado(p, 3).Should().Be((EstadoDoRecebimento.AReceberReconhecido, FaixaDaPrevisao.Atrasado));
        Estado(p, 4).Should().Be((EstadoDoRecebimento.EmDiscussao, FaixaDaPrevisao.SemData));
        Estado(p, 5).Should().Be((EstadoDoRecebimento.EstimativaPorHistorico, FaixaDaPrevisao.Ate15));
        Estado(p, 6).Should().Be((EstadoDoRecebimento.PrevisaoDocumentada, FaixaDaPrevisao.Ate60));
        Estado(p, 7).Should().Be((EstadoDoRecebimento.Aguardando, FaixaDaPrevisao.Atrasado));
        Estado(p, 8).Should().Be((EstadoDoRecebimento.Aguardando, FaixaDaPrevisao.SemData));
        Estado(p, 9).Should().Be((EstadoDoRecebimento.Aguardando, FaixaDaPrevisao.SemData));

        p.EmAte(7).Should().Be(new Parcela(1, 90m, 0));
        p.EmAte(15).Should().Be(new Parcela(2, 190m, 0));
        p.EmAte(30).Should().Be(new Parcela(2, 190m, 0));
        p.EmAte(60).Should().Be(new Parcela(3, 260m, 0));
        p.Soma(EstadoDoRecebimento.PrevisaoDocumentada).Valor.Should().Be(70m);
        p.Itens.Single(i => i.Linha.Guia.CodigoId == 6).Base.Should().Contain("não é crédito em conta");
    }

    [Fact]
    public void Sem_historico_nao_inventa_data()
    {
        var f = CalculoDoFechamento.Calcular(OperadoraRecuperacao.Amil, Competencia, Hoje,
            [Guia(1, baixa: Hoje.AddDays(-5))], PrazoDeReferencia.SemHistorico);
        var item = CalculoDaPrevisao.Calcular(f, Hoje).Itens.Single();
        item.Estado.Should().Be(EstadoDoRecebimento.Aguardando);
        item.Data.Should().BeNull();
        item.Base.Should().Contain("Sem histórico");
    }

    [Theory]
    [InlineData(-1, FaixaDaPrevisao.Atrasado)]
    [InlineData(0, FaixaDaPrevisao.Ate7)]
    [InlineData(7, FaixaDaPrevisao.Ate7)]
    [InlineData(8, FaixaDaPrevisao.Ate15)]
    [InlineData(30, FaixaDaPrevisao.Ate30)]
    [InlineData(60, FaixaDaPrevisao.Ate60)]
    [InlineData(61, FaixaDaPrevisao.DepoisDe60)]
    public void Faixas_de_7_15_30_60(int dias, FaixaDaPrevisao esperada)
        => CalculoDaPrevisao.Faixa(Hoje.AddDays(dias), Hoje).Should().Be(esperada);

    private static (EstadoDoRecebimento, FaixaDaPrevisao) Estado(PrevisaoDeRecebimentos p, int id)
        => p.Itens.Single(i => i.Linha.Guia.CodigoId == id) is var i ? (i.Estado, i.Faixa) : default;

    // ------------------------------------------------------------------ relatório

    [Fact]
    public void Relatorio_lista_o_sem_explicacao_e_o_csv_nao_leva_nome()
    {
        var f = CalculoDoFechamento.Calcular(OperadoraRecuperacao.Amil, Competencia, Hoje,
            [Guia(1, recebido: 100m, conciliado: true), Guia(2, numero: "G-PARADA", baixa: new DateOnly(2026, 10, 1))], Prazo30);
        var p = CalculoDaPrevisao.Calcular(f, Hoje);

        var texto = RelatorioDaCompetencia.Texto(f, p);
        texto.Should().Contain("Amil").And.Contain("G-PARADA").And.Contain("Outubro de 2026");

        var (cabecalho, linhas) = RelatorioDaCompetencia.Csv(f, p);
        linhas.Should().HaveCount(2);
        string.Join(";", cabecalho.Concat(linhas.SelectMany(l => l))).Should().NotContain("Paciente fictício");
        RelatorioDaCompetencia.NomeDoArquivo(f, "csv").Should().Be("fechamento-amil-2026-10.csv");
    }
}
