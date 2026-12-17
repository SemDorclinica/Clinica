using Clinica.Domain.Entities;

namespace Clinica.Domain.Regras;

/// <summary>Um item de uma sessão: o tipo da guia, o preço e se o código já foi obtido.</summary>
public sealed record ItemDaSessao(TipoCodigo Tipo, decimal Valor, bool CodigoObtido);

/// <summary>
/// A conta do repasse de uma sessão que pode ter acupuntura e eletro (#15, 17/12/2026). A sessão
/// com eletro gera dois itens, cada um com preço próprio. A eletro só conta quando o 2º código foi
/// obtido; sem ele, não há item. A ordem dos códigos não importa (decide o tipo, não a posição).
/// No percentual, a base é a soma dos itens que contam; no fixo, paga-se UMA vez por sessão.
/// </summary>
public static class RepasseDaSessaoComEletro
{
    public static IReadOnlyList<ItemDaSessao> ItensQueContam(IEnumerable<ItemDaSessao> itens) =>
        itens.Where(i => i.Tipo != TipoCodigo.Eletroacupuntura || i.CodigoObtido).ToList();

    public static decimal Calcular(
        BaseRepasse baseDoRepasse, decimal? percentual, decimal? valorFixo, IEnumerable<ItemDaSessao> itens)
    {
        var contam = ItensQueContam(itens);
        if (contam.Count == 0) return 0m;
        return baseDoRepasse switch
        {
            BaseRepasse.PercentualDaReceita =>
                Math.Round(contam.Sum(i => i.Valor) * (percentual ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero),
            _ => valorFixo ?? 0m
        };
    }
}
