namespace Clinica.Application.CentroDeComando;

/// <summary>Quão firme é o encontro entre um item do demonstrativo e uma guia do sistema.</summary>
public enum ForcaDoVinculo
{
    /// <summary>Mesmo número de guia, uma só candidata.</summary>
    Forte,
    /// <summary>Sem número que bata; carteira e data apontam UMA guia. Só indício: a gerente confere.</summary>
    Indicio,
    /// <summary>Duas ou mais candidatas: fica pendente, ninguém escolhe por ela.</summary>
    Ambiguo,
    /// <summary>Nenhuma guia desta operadora e competência corresponde.</summary>
    SemCorrespondente
}

/// <summary>Uma sugestão de vínculo. Sugestão: nada disto é aplicado sem a gerente aceitar, e aceitar só vale na sessão.</summary>
public sealed record SugestaoDeVinculo(
    int Indice,
    ItemDoDemonstrativo Item,
    ForcaDoVinculo Forca,
    GuiaDaCompetencia? Guia,
    int Candidatas,
    IReadOnlyList<string> Divergencias,
    string Explicacao)
{
    /// <summary>Só vínculo forte ou indício único pode ser aceito.</summary>
    public bool PodeAceitar => Guia is not null && Forca is ForcaDoVinculo.Forte or ForcaDoVinculo.Indicio;
}

/// <summary>
/// Cruza o demonstrativo com as guias da competência — pura, com teste. A ordem das provas:
/// 1) o número da guia do prestador (o que a clínica mandou no lote) ou o da operadora;
/// 2) só sem número: carteira + data do atendimento, e apenas como INDÍCIO.
/// Duas candidatas = pendente. Nenhuma sugestão muda a produção nem dá baixa.
/// </summary>
public static class SugestaoDeVinculos
{
    public static IReadOnlyList<SugestaoDeVinculo> Sugerir(
        IReadOnlyList<ItemDoDemonstrativo> itens,
        IReadOnlyList<GuiaDaCompetencia> guias)
    {
        var porNumero = guias.Where(g => Chave(g.NumeroGuia) is not null)
            .GroupBy(g => Chave(g.NumeroGuia)!).ToDictionary(g => g.Key, g => g.ToList());
        var usadas = new Dictionary<int, int>();
        var resultado = new List<SugestaoDeVinculo>(itens.Count);

        for (var i = 0; i < itens.Count; i++)
        {
            var item = itens[i];
            var candidatas = new List<GuiaDaCompetencia>();
            foreach (var numero in new[] { item.NumeroGuiaPrestador, item.NumeroGuiaOperadora })
                if (Chave(numero) is { } k && porNumero.TryGetValue(k, out var achadas))
                    candidatas.AddRange(achadas.Where(a => !candidatas.Contains(a)));

            ForcaDoVinculo forca;
            string explicacao;
            if (candidatas.Count == 1)
            {
                forca = ForcaDoVinculo.Forte;
                explicacao = "Mesmo número de guia.";
            }
            else if (candidatas.Count > 1)
            {
                forca = ForcaDoVinculo.Ambiguo;
                explicacao = $"O número aparece em {candidatas.Count} guias do sistema: confira qual é.";
            }
            else
            {
                candidatas = PorCarteiraEData(item, guias);
                (forca, explicacao) = candidatas.Count switch
                {
                    1 => (ForcaDoVinculo.Indicio, "Sem número que bata; carteira e data apontam esta guia (só indício)."),
                    > 1 => (ForcaDoVinculo.Ambiguo, $"Carteira e data batem com {candidatas.Count} guias: fica pendente."),
                    _ => (ForcaDoVinculo.SemCorrespondente, "Nenhuma guia desta operadora e competência corresponde.")
                };
            }

            var guia = candidatas.Count == 1 ? candidatas[0] : null;
            var divergencias = guia is null ? new List<string>() : Divergencias(item, guia);
            if (guia is not null)
            {
                if (usadas.TryGetValue(guia.CodigoId, out var outro))
                    divergencias.Add($"A mesma guia já aparece no item {outro + 1} deste arquivo.");
                else usadas[guia.CodigoId] = i;
            }

            resultado.Add(new SugestaoDeVinculo(i, item, forca, guia, candidatas.Count, divergencias, explicacao));
        }
        return resultado;
    }

    /// <summary>O que o demonstrativo diz e o sistema não sabe (ou diz diferente).</summary>
    public static List<string> Divergencias(ItemDoDemonstrativo item, GuiaDaCompetencia g)
    {
        var d = new List<string>();
        if (item.TemGlosa && !g.EmDiscussao && g.Glosa == Clinica.Domain.StatusGlosa.SemGlosa)
            d.Add($"O demonstrativo traz glosa{(item.CodigosGlosa.Count > 0 ? $" ({string.Join(", ", item.CodigosGlosa)})" : string.Empty)} que o sistema não registra.");
        if (!item.TemGlosa && g.EmDiscussao)
            d.Add("O sistema tem glosa aberta; este demonstrativo não glosa a guia.");
        if (item.ValorLiberado is { } lib && g.ValorDeTabela is { } tab && lib < tab && !item.TemGlosa)
            d.Add($"Liberado {TextoDaRecuperacao.Dinheiro(lib)}, abaixo da tabela ({TextoDaRecuperacao.Dinheiro(tab)}), sem glosa explicada.");
        if (item.ValorLiberado is { } lib2 && g.Recebido is { } rec && lib2 != rec)
            d.Add($"Liberado {TextoDaRecuperacao.Dinheiro(lib2)}; o Financeiro registra {TextoDaRecuperacao.Dinheiro(rec)} recebido.");
        if (item.DataPagamento is { } pg && g.Recebido is null)
            d.Add($"O demonstrativo diz pagamento em {TextoDaRecuperacao.Data(pg)}; o Financeiro não tem recebimento. Confirme no extrato antes de dar baixa.");
        if (item.DataAtendimento is { } da && da != g.DataAtendimento)
            d.Add($"Data no arquivo {TextoDaRecuperacao.Data(da)}; no sistema {TextoDaRecuperacao.Data(g.DataAtendimento)}.");
        return d;
    }

    /// <summary>O que uma sugestão ACEITA documenta para a previsão (nada é gravado).</summary>
    public static PrevisaoDoDemonstrativo? ParaPrevisao(SugestaoDeVinculo s, string fonte)
        => s.PodeAceitar && s.Guia is { } g
            ? new PrevisaoDoDemonstrativo(g.CodigoId, s.Item.ValorLiberado, s.Item.DataPagamento, fonte)
            : null;

    private static List<GuiaDaCompetencia> PorCarteiraEData(ItemDoDemonstrativo item, IReadOnlyList<GuiaDaCompetencia> guias)
    {
        var carteira = Digitos(item.Carteira);
        if (carteira.Length == 0 || item.DataAtendimento is not { } dia) return [];
        return guias.Where(g => g.DataAtendimento == dia && Digitos(g.Carteira) == carteira).ToList();
    }

    /// <summary>Número de guia comparável: só letras e dígitos, sem zeros à esquerda.</summary>
    internal static string? Chave(string? numero)
    {
        if (string.IsNullOrWhiteSpace(numero)) return null;
        var k = new string(numero.Where(char.IsLetterOrDigit).ToArray()).TrimStart('0').ToUpperInvariant();
        return k.Length == 0 ? null : k;
    }

    private static string Digitos(string? texto) => texto is null ? string.Empty : new string(texto.Where(char.IsDigit).ToArray());
}

/// <summary>
/// O lançamento manual do demonstrativo (Unimed Costa do Sol, enquanto não há arquivo): a
/// gerente digita o que o papel ou o PDF mostra e o item entra na mesma conferência.
/// </summary>
public static class DemonstrativoManual
{
    public static ItemDoDemonstrativo Item(string? numeroGuia, string? valorLiberado, string? dataPagamento, string? codigoGlosa, string? valorGlosa)
    {
        if (string.IsNullOrWhiteSpace(numeroGuia))
            throw new InvalidOperationException("Digite o número da guia como está no demonstrativo.");
        var liberado = LeitorDeDemonstrativo.Valor(valorLiberado);
        if (!string.IsNullOrWhiteSpace(valorLiberado) && liberado is null)
            throw new InvalidOperationException("O valor liberado não é um número (ex.: 91,41).");
        var glosa = LeitorDeDemonstrativo.Valor(valorGlosa);
        if (!string.IsNullOrWhiteSpace(valorGlosa) && glosa is null)
            throw new InvalidOperationException("O valor glosado não é um número (ex.: 30,00).");
        var data = LeitorDeDemonstrativo.Data(dataPagamento);
        if (!string.IsNullOrWhiteSpace(dataPagamento) && data is null)
            throw new InvalidOperationException("A data de pagamento precisa estar como dd/mm/aaaa.");
        if (liberado is null && glosa is null && string.IsNullOrWhiteSpace(codigoGlosa) && data is null)
            throw new InvalidOperationException("Diga ao menos o valor liberado, a glosa ou a data de pagamento.");
        if (liberado is < 0m || glosa is < 0m)
            throw new InvalidOperationException("Valores do demonstrativo não são negativos.");

        return new ItemDoDemonstrativo(numeroGuia.Trim(), null, null, null, null, null, null, liberado, glosa,
            string.IsNullOrWhiteSpace(codigoGlosa) ? [] : [codigoGlosa.Trim()], data, "digitado");
    }
}
