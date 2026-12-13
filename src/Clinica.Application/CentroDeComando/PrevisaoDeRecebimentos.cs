namespace Clinica.Application.CentroDeComando;

/// <summary>
/// O estado de um recebimento esperado, do mais firme ao mais incerto. Cada guia tem UM
/// estado (a mesma regra do fechamento: nenhuma parcela em duas fases).
/// </summary>
public enum EstadoDoRecebimento
{
    /// <summary>O dinheiro já entrou (lançamento realizado).</summary>
    Recebido,
    /// <summary>O Financeiro já reconheceu o a receber (lançamento previsto, com vencimento).</summary>
    AReceberReconhecido,
    /// <summary>Um demonstrativo aceito pela gerente diz quanto e quando — ainda não é crédito em conta.</summary>
    PrevisaoDocumentada,
    /// <summary>Enviada; data pelo prazo histórico da operadora e valor pela tabela.</summary>
    EstimativaPorHistorico,
    /// <summary>Sem base para dizer quando (sem histórico, sem preço, não enviada ou além do prazo).</summary>
    Aguardando,
    /// <summary>Glosa em aberto.</summary>
    EmDiscussao
}

/// <summary>As faixas da previsão, contadas a partir de hoje.</summary>
public enum FaixaDaPrevisao
{
    Atrasado,
    Ate7,
    Ate15,
    Ate30,
    Ate60,
    DepoisDe60,
    SemData,
    JaRecebido
}

/// <summary>O que um demonstrativo aceito documenta para uma guia (só na sessão; nada é gravado).</summary>
public sealed record PrevisaoDoDemonstrativo(int CodigoId, decimal? ValorLiberado, DateOnly? DataPagamento, string Fonte);

/// <summary>Uma guia na previsão.</summary>
/// <param name="Valor">Null = não apurado (sem preço e sem valor documentado).</param>
public sealed record ItemDaPrevisao(
    LinhaDoFechamento Linha,
    EstadoDoRecebimento Estado,
    decimal? Valor,
    DateOnly? Data,
    FaixaDaPrevisao Faixa,
    string Base);

public sealed record PrevisaoDeRecebimentos(DateOnly Hoje, IReadOnlyList<ItemDaPrevisao> Itens)
{
    public static IReadOnlyList<FaixaDaPrevisao> FaixasFuturas { get; } =
        [FaixaDaPrevisao.Ate7, FaixaDaPrevisao.Ate15, FaixaDaPrevisao.Ate30, FaixaDaPrevisao.Ate60];

    public Parcela Soma(EstadoDoRecebimento estado, FaixaDaPrevisao faixa)
        => Itens.Where(i => i.Estado == estado && i.Faixa == faixa).Aggregate(Parcela.Vazia, (p, i) => p.Mais(i.Valor));

    public Parcela Soma(EstadoDoRecebimento estado)
        => Itens.Where(i => i.Estado == estado).Aggregate(Parcela.Vazia, (p, i) => p.Mais(i.Valor));

    /// <summary>Quanto se espera receber em até <paramref name="dias"/> dias (acumulado; sem o já recebido e sem o atrasado).</summary>
    public Parcela EmAte(int dias)
        => Itens.Where(i => i.Data is { } d && i.Faixa is not (FaixaDaPrevisao.JaRecebido or FaixaDaPrevisao.Atrasado)
                            && d.DayNumber - Hoje.DayNumber <= dias)
                .Aggregate(Parcela.Vazia, (p, i) => p.Mais(i.Valor));
}

/// <summary>
/// A previsão de recebimentos em 7/15/30/60 dias — pura, com teste. Só usa o que tem lastro:
/// o Financeiro, um demonstrativo que a gerente aceitou, ou o prazo HISTÓRICO da operadora. Sem
/// histórico, a guia fica "aguardando" em vez de ganhar uma data inventada.
/// </summary>
public static class CalculoDaPrevisao
{
    public static PrevisaoDeRecebimentos Calcular(
        FechamentoDaCompetencia fechamento,
        DateOnly hoje,
        IReadOnlyCollection<PrevisaoDoDemonstrativo>? documentadas = null)
    {
        var porCodigo = (documentadas ?? []).GroupBy(d => d.CodigoId).ToDictionary(g => g.Key, g => g.Last());
        var itens = fechamento.Linhas.Select(l => Item(l, hoje, fechamento.Prazo, porCodigo.GetValueOrDefault(l.Guia.CodigoId))).ToList();
        return new PrevisaoDeRecebimentos(hoje, itens);
    }

    public static ItemDaPrevisao Item(LinhaDoFechamento l, DateOnly hoje, PrazoDeReferencia prazo, PrevisaoDoDemonstrativo? doc)
    {
        var g = l.Guia;
        switch (l.Situacao)
        {
            case SituacaoDaGuia.Recebida:
                return new(l, EstadoDoRecebimento.Recebido, g.Recebido, g.DataRecebimento, FaixaDaPrevisao.JaRecebido, "Lançamento realizado no Financeiro.");
            case SituacaoDaGuia.PrevistaNoFinanceiro:
                return new(l, EstadoDoRecebimento.AReceberReconhecido, g.Previsto, g.VencimentoPrevisto, Faixa(g.VencimentoPrevisto, hoje),
                    "A receber lançado no Financeiro.");
            case SituacaoDaGuia.EmDiscussao:
                return new(l, EstadoDoRecebimento.EmDiscussao, l.EmAberto, null, FaixaDaPrevisao.SemData, "Glosa em aberto: sem data até o recurso ter desfecho.");
        }

        if (doc is not null && (doc.ValorLiberado is not null || doc.DataPagamento is not null))
            return new(l, EstadoDoRecebimento.PrevisaoDocumentada, doc.ValorLiberado ?? l.EmAberto, doc.DataPagamento, Faixa(doc.DataPagamento, hoje),
                $"Demonstrativo aceito ({doc.Fonte}); não é crédito em conta até o extrato confirmar.");

        if (l.Situacao == SituacaoDaGuia.AguardandoOperadora && prazo.PorHistorico && l.EmAberto is not null)
        {
            var data = CalculoDoFechamento.DataEsperada(g, prazo);
            return new(l, EstadoDoRecebimento.EstimativaPorHistorico, l.EmAberto, data, Faixa(data, hoje),
                $"Baixa + {prazo.Dias} dias (mediana de {prazo.Amostra} guias pagas); valor pela tabela.");
        }

        var motivo = l.Situacao switch
        {
            SituacaoDaGuia.NaoEnviada => "Ainda não enviada à operadora.",
            SituacaoDaGuia.SemExplicacao => "Passou do prazo sem pagamento nem glosa: cobrar a operadora.",
            _ when !prazo.PorHistorico => "Sem histórico de pagamento desta operadora para estimar a data.",
            _ => "Sem preço na tabela para estimar o valor."
        };
        var faixa = l.Situacao == SituacaoDaGuia.SemExplicacao ? FaixaDaPrevisao.Atrasado : FaixaDaPrevisao.SemData;
        return new(l, EstadoDoRecebimento.Aguardando, l.EmAberto, null, faixa, motivo);
    }

    public static FaixaDaPrevisao Faixa(DateOnly? data, DateOnly hoje)
    {
        if (data is not { } d) return FaixaDaPrevisao.SemData;
        var dias = d.DayNumber - hoje.DayNumber;
        return dias switch
        {
            < 0 => FaixaDaPrevisao.Atrasado,
            <= 7 => FaixaDaPrevisao.Ate7,
            <= 15 => FaixaDaPrevisao.Ate15,
            <= 30 => FaixaDaPrevisao.Ate30,
            <= 60 => FaixaDaPrevisao.Ate60,
            _ => FaixaDaPrevisao.DepoisDe60
        };
    }

    public static string Rotulo(EstadoDoRecebimento e) => e switch
    {
        EstadoDoRecebimento.Recebido => "Recebido",
        EstadoDoRecebimento.AReceberReconhecido => "A receber (reconhecido)",
        EstadoDoRecebimento.PrevisaoDocumentada => "Previsão documentada",
        EstadoDoRecebimento.EstimativaPorHistorico => "Estimativa por histórico",
        EstadoDoRecebimento.Aguardando => "Aguardando",
        EstadoDoRecebimento.EmDiscussao => "Em discussão",
        _ => e.ToString()
    };

    public static string Rotulo(FaixaDaPrevisao f) => f switch
    {
        FaixaDaPrevisao.Atrasado => "Atrasado",
        FaixaDaPrevisao.Ate7 => "Até 7 dias",
        FaixaDaPrevisao.Ate15 => "8 a 15 dias",
        FaixaDaPrevisao.Ate30 => "16 a 30 dias",
        FaixaDaPrevisao.Ate60 => "31 a 60 dias",
        FaixaDaPrevisao.DepoisDe60 => "Mais de 60 dias",
        FaixaDaPrevisao.SemData => "Sem data",
        FaixaDaPrevisao.JaRecebido => "Já recebido",
        _ => f.ToString()
    };
}
