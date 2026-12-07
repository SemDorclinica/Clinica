using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>O que a situação do protocolo diz do DINHEIRO de uma guia (D6, dez/2026).</summary>
public enum DesfechoFinanceiroDaGuia
{
    /// <summary>Recebida, ainda em análise (status 1, 2, 8; ou 5 sem glosa: os valores ainda são provisórios).</summary>
    EmAnalise,
    /// <summary>Liberada para pagamento, sem glosa (status 3).</summary>
    AReceber,
    /// <summary>Paga, sem glosa (status 6).</summary>
    Pago,
    /// <summary>Glosa em parte: a operadora liberou menos do que foi cobrado, mas não zero.</summary>
    GlosaParcial,
    /// <summary>Glosa total: nada liberado com glosa, ou o lote encerrado sem pagamento (status 4).</summary>
    GlosaTotal,
    /// <summary>O protocolo foi cancelado na operadora (status 9): a guia volta para a pendência, sem baixa.</summary>
    Cancelada,
    /// <summary>Bloqueio judicial do prestador (status 10, TISS 4.03.00): nada é baixado nem glosado; a gerência é avisada.</summary>
    Retida
}

/// <summary>A leitura de uma guia na situação do protocolo: o desfecho e se os valores ainda podem mudar.</summary>
/// <param name="Provisorio">Status 5 ("analisado e aguardando liberação"): a operadora ainda pode mudar os valores.</param>
public sealed record DesfechoDaGuiaTiss(DesfechoFinanceiroDaGuia Desfecho, bool Provisorio, string Frase)
{
    /// <summary>Glosa (parcial ou total): a guia não segue para a baixa sem alguém olhar.</summary>
    public bool ComGlosa => Desfecho is DesfechoFinanceiroDaGuia.GlosaParcial or DesfechoFinanceiroDaGuia.GlosaTotal;
}

/// <summary>
/// PAGO, A RECEBER E GLOSA PARCIAL POR GUIA (D6, dez/2026). O padrão TISS NÃO traz situação por guia na resposta do
/// status do protocolo: traz a situação do LOTE (<c>dm_statusProtocolo</c>) e, por guia, os valores processado, glosado
/// e liberado com os motivos de glosa. O desfecho da guia sai da combinação dos dois — o mapeamento do estudo da
/// SulAmérica (SULAMERICA-GUIA.md §5), que vale para toda operadora porque é do padrão:
///
/// <code>
/// status do lote | sem glosa        | glosa e liberado &gt; 0  | glosa e nada liberado
/// 1, 2, 8        | em análise       | (como hoje: glosada)    | (como hoje: glosada)
/// 5              | em análise       | glosa parcial (provis.) | glosa total (provis.)
/// 3              | a receber        | glosa parcial           | glosa total
/// 6              | pago             | glosa parcial           | glosa total
/// 4              | glosa total (todas as guias: encerrado sem pagamento)
/// 9              | cancelada (volta para a pendência, sem baixa)
/// 10             | retida (bloqueio judicial): nada é baixado nem glosado
/// </code>
///
/// Status 7 ("não localizado") não chega aqui: é o "ainda não processado" (reagenda a consulta) ou a falha.
/// Código que o padrão não lista devolve nulo — quem chama mantém a leitura de antes (recebida ou glosada).
/// </summary>
public static class DesfechoDaGuiaNoProtocolo
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static DesfechoDaGuiaTiss? Ler(string? statusDoLote, GuiaNoProtocoloTiss guia)
    {
        var glosada = guia.Glosada || guia.ValorGlosa is > 0;
        var liberado = guia.ValorLiberado ?? 0m;
        var glosa = !glosada ? (DesfechoFinanceiroDaGuia?)null
            : liberado > 0 ? DesfechoFinanceiroDaGuia.GlosaParcial : DesfechoFinanceiroDaGuia.GlosaTotal;

        return statusDoLote?.Trim() switch
        {
            // Em análise: com glosa, fica como sempre foi (glosada) — não há "em análise com glosa" no mapeamento.
            "1" or "2" or "8" => glosa is null ? Novo(DesfechoFinanceiroDaGuia.EmAnalise, false, guia) : null,
            "5" => Novo(glosa ?? DesfechoFinanceiroDaGuia.EmAnalise, glosa is not null, guia),
            "3" => Novo(glosa ?? DesfechoFinanceiroDaGuia.AReceber, false, guia),
            "6" => Novo(glosa ?? DesfechoFinanceiroDaGuia.Pago, false, guia),
            "4" => Novo(DesfechoFinanceiroDaGuia.GlosaTotal, false, guia),
            "9" => Novo(DesfechoFinanceiroDaGuia.Cancelada, false, guia),
            "10" => Novo(DesfechoFinanceiroDaGuia.Retida, false, guia),
            _ => null
        };
    }

    /// <summary>
    /// A situação que a linha da guia grava (sem coluna nova): glosa → <see cref="SituacaoGuiaTiss.Glosada"/>;
    /// cancelada → <see cref="SituacaoGuiaTiss.Cancelada"/>; retida → <see cref="SituacaoGuiaTiss.Pendente"/> (não segue
    /// para a baixa); o resto → <see cref="SituacaoGuiaTiss.Recebida"/>. O desfecho em si vai na frase da linha.
    /// </summary>
    public static SituacaoGuiaTiss Situacao(DesfechoDaGuiaTiss d) => d.Desfecho switch
    {
        DesfechoFinanceiroDaGuia.GlosaParcial or DesfechoFinanceiroDaGuia.GlosaTotal => SituacaoGuiaTiss.Glosada,
        DesfechoFinanceiroDaGuia.Cancelada => SituacaoGuiaTiss.Cancelada,
        DesfechoFinanceiroDaGuia.Retida => SituacaoGuiaTiss.Pendente,
        _ => SituacaoGuiaTiss.Recebida
    };

    private static DesfechoDaGuiaTiss Novo(DesfechoFinanceiroDaGuia desfecho, bool provisorio, GuiaNoProtocoloTiss guia)
        => new(desfecho, provisorio, Frase(desfecho, provisorio, guia));

    private static string Frase(DesfechoFinanceiroDaGuia desfecho, bool provisorio, GuiaNoProtocoloTiss guia)
    {
        var motivos = Motivos(guia);
        var frase = desfecho switch
        {
            DesfechoFinanceiroDaGuia.EmAnalise => "Em análise",
            DesfechoFinanceiroDaGuia.AReceber => "A receber" + Valor(", liberado ", guia.ValorLiberado),
            DesfechoFinanceiroDaGuia.Pago => "Pago" + Valor(" ", guia.ValorLiberado),
            DesfechoFinanceiroDaGuia.GlosaParcial => "Glosa parcial" + Valor(", liberado ", guia.ValorLiberado) + Valor(", glosado ", guia.ValorGlosa),
            DesfechoFinanceiroDaGuia.GlosaTotal => "Glosa total" + Valor(", glosado ", guia.ValorGlosa),
            DesfechoFinanceiroDaGuia.Cancelada => "Protocolo cancelado na operadora: a guia volta para a pendência, sem baixa",
            _ => "Retida por bloqueio judicial do prestador: nada é baixado nem glosado. Avise a gerência"
        };
        if (provisorio) frase += " (provisório: a operadora ainda vai liberar)";
        return motivos is null ? frase : $"{frase}: {motivos}";
    }

    private static string Valor(string antes, decimal? valor) => valor is { } v ? $"{antes}R$ {v.ToString("N2", PtBr)}" : string.Empty;

    /// <summary>Os motivos de glosa da guia e dos procedimentos: "1801 - DESCRIÇÃO; 1705".</summary>
    public static string? Motivos(GuiaNoProtocoloTiss guia)
    {
        var lista = guia.Glosas.Concat(guia.GlosasDeProcedimento)
            .Select(m => string.IsNullOrWhiteSpace(m.Descricao) ? m.Codigo : $"{m.Codigo} - {m.Descricao}")
            .Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
        return lista.Count == 0 ? null : string.Join("; ", lista);
    }
}
