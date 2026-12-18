using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>Uma guia do mês como o demonstrativo a confere: o previsto pela tabela e o que entrou de fato.</summary>
public sealed record GuiaNoDemonstrativo(
    int CodigoId, string ConvenioCodigo, string Paciente, string? NumeroGuia, DateOnly Data, string Tipo,
    int? LoteId, int? LoteNumero, DateOnly? LoteEnviadoEm, bool LoteEnviado,
    decimal? Previsto, decimal Recebido, IReadOnlyList<string> Referencias, bool Glosada)
{
    public string Convenio => CatalogoConvenios.NomeOuCodigo(ConvenioCodigo);

    /// <summary>Recebido menos previsto, só quando há os dois (sem pagamento não há diferença: há espera).</summary>
    public decimal? Diferenca => Recebido > 0m && Previsto is { } p ? Recebido - p : null;
}

/// <summary>Os números do topo da aba: o que a tabela previa, o que entrou, o que entrou a menos e o que falta.</summary>
public sealed record ResumoDoDemonstrativo(decimal Previsto, decimal Recebido, decimal PagoAMenor, decimal FaltaReceber, int SemPreco, int Guias);

public enum SituacaoDoDemonstrativo { ForaDeLote, LoteNaoEnviado, Aguardando, PagoEmParte, Pago, PagoAMenor, PagoAMais }

/// <summary>Uma linha do demonstrativo: um lote (ou as guias de um convênio que não entraram em lote).</summary>
public sealed record LinhaDoDemonstrativo(
    string Chave, string Convenio, int? LoteNumero, DateOnly? EnviadoEm, IReadOnlyList<GuiaNoDemonstrativo> Guias,
    SituacaoDoDemonstrativo Situacao)
{
    public decimal Previsto => Guias.Sum(g => g.Previsto ?? 0m);
    public decimal Recebido => Guias.Sum(g => g.Recebido);
    public int SemPreco => Guias.Count(g => g.Previsto is null);
    public int Glosadas => Guias.Count(g => g.Glosada);
    public int Pagas => Guias.Count(g => g.Recebido > 0m);

    /// <summary>Recebido menos o previsto DAS GUIAS PAGAS: a guia que ainda não entrou não é diferença, é espera.</summary>
    public decimal? Diferenca => Pagas == 0 ? null : Guias.Where(g => g.Recebido > 0m).Sum(g => g.Recebido - (g.Previsto ?? g.Recebido));

    public IReadOnlyList<string> Referencias => Guias.SelectMany(g => g.Referencias).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>
/// Demonstrativos (Gerente v2, Convênios, #108 etapa B item 4): o valor pago por lote ou guia contra o
/// previsto. O PREVISTO é o preço da tabela do convênio (ou, guia baixada sem preço, o valor lançado a
/// receber); o RECEBIDO é o MESMO da Previsão — o lançamento de entrada realizado ligado à guia —, e a
/// referência do pagamento (GRD, conta, lote) é a que o lançamento guarda. Nada se inventa: guia sem
/// preço é contada e fica fora do previsto; guia sem pagamento não tem diferença. Pura, com teste.
/// </summary>
public static class DemonstrativosDoMes
{
    /// <summary>Tolerância de centavos: arredondamento da operadora não vira "pago a menor".</summary>
    public const decimal Tolerancia = 0.05m;

    public static IReadOnlyList<LinhaDoDemonstrativo> Montar(IEnumerable<GuiaNoDemonstrativo> guias)
        => guias
            .GroupBy(g => g.LoteId is { } id ? $"L{id}" : $"C{g.ConvenioCodigo.ToUpperInvariant()}")
            .Select(g =>
            {
                var lista = g.OrderBy(x => x.Data).ThenBy(x => x.Paciente, StringComparer.CurrentCultureIgnoreCase).ToList();
                var p = lista[0];
                var linha = new LinhaDoDemonstrativo(g.Key, p.Convenio, p.LoteNumero, p.LoteEnviadoEm, lista, SituacaoDoDemonstrativo.Aguardando);
                return linha with { Situacao = Situacao(linha, p) };
            })
            .OrderBy(l => Ordem(l.Situacao))
            .ThenBy(l => l.Convenio, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(l => l.LoteNumero ?? int.MaxValue)
            .ToList();

    /// <summary>
    /// O resumo: o "pago a menor" soma só as linhas que ficaram abaixo da tabela (a que entrou a mais não
    /// compensa a outra); o "falta receber" é o previsto das guias sem pagamento, fora as glosadas, que já
    /// estão no recurso.
    /// </summary>
    public static ResumoDoDemonstrativo Resumir(IReadOnlyList<LinhaDoDemonstrativo> linhas)
    {
        var guias = linhas.SelectMany(l => l.Guias).ToList();
        return new ResumoDoDemonstrativo(
            linhas.Sum(l => l.Previsto),
            linhas.Sum(l => l.Recebido),
            -linhas.Where(l => l.Diferenca is < 0m).Sum(l => l.Diferenca!.Value),
            guias.Where(g => g.Recebido <= 0m && !g.Glosada).Sum(g => g.Previsto ?? 0m),
            linhas.Sum(l => l.SemPreco),
            guias.Count);
    }

    private static SituacaoDoDemonstrativo Situacao(LinhaDoDemonstrativo l, GuiaNoDemonstrativo primeira)
    {
        if (l.Pagas == 0)
            return primeira.LoteId is null ? SituacaoDoDemonstrativo.ForaDeLote
                : primeira.LoteEnviado ? SituacaoDoDemonstrativo.Aguardando : SituacaoDoDemonstrativo.LoteNaoEnviado;
        if (l.Pagas < l.Guias.Count(g => !g.Glosada)) return SituacaoDoDemonstrativo.PagoEmParte;
        return l.Diferenca switch
        {
            < -Tolerancia => SituacaoDoDemonstrativo.PagoAMenor,
            > Tolerancia => SituacaoDoDemonstrativo.PagoAMais,
            _ => SituacaoDoDemonstrativo.Pago
        };
    }

    /// <summary>O que pede ação vem primeiro: o pago a menor, o em parte, o que espera; o pago, por último.</summary>
    private static int Ordem(SituacaoDoDemonstrativo s) => s switch
    {
        SituacaoDoDemonstrativo.PagoAMenor => 0,
        SituacaoDoDemonstrativo.PagoEmParte => 1,
        SituacaoDoDemonstrativo.Aguardando => 2,
        SituacaoDoDemonstrativo.LoteNaoEnviado => 3,
        SituacaoDoDemonstrativo.ForaDeLote => 4,
        SituacaoDoDemonstrativo.PagoAMais => 5,
        _ => 6
    };

    public static string Rotulo(SituacaoDoDemonstrativo s) => s switch
    {
        SituacaoDoDemonstrativo.ForaDeLote => "Fora de lote",
        SituacaoDoDemonstrativo.LoteNaoEnviado => "Lote não enviado",
        SituacaoDoDemonstrativo.Aguardando => "Aguardando pagamento",
        SituacaoDoDemonstrativo.PagoEmParte => "Pago em parte",
        SituacaoDoDemonstrativo.PagoAMenor => "Pago a menor",
        SituacaoDoDemonstrativo.PagoAMais => "Pago a mais",
        _ => "Pago"
    };

    /// <summary>O tom do selo: vermelho para o que entrou a menos, amarelo para o que falta, verde para o pago.</summary>
    public static string Tom(SituacaoDoDemonstrativo s) => s switch
    {
        SituacaoDoDemonstrativo.PagoAMenor => "perigo",
        SituacaoDoDemonstrativo.PagoEmParte or SituacaoDoDemonstrativo.LoteNaoEnviado or SituacaoDoDemonstrativo.ForaDeLote => "aviso",
        SituacaoDoDemonstrativo.Pago => "sucesso",
        _ => "neutro"
    };
}
