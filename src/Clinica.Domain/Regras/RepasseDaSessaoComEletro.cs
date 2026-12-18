using Clinica.Domain.Entities;

namespace Clinica.Domain.Regras;

/// <summary>Um item de uma sessão: o tipo do atendimento e o preço da tabela.</summary>
public sealed record ItemDaSessao(TipoCodigo Tipo, decimal Valor);

/// <summary>
/// A conta do repasse de uma sessão que pode ter acupuntura e eletro (#15, 17/12/2026). A sessão
/// com eletro gera dois itens, cada um com preço próprio. A eletro conta pelo ATENDIMENTO, sem esperar
/// o 2º código da guia (decisão da direção, 18/12/2026: "sempre atendimento, nada de guia"). A ordem dos códigos não importa (decide o tipo, não a posição).
/// No percentual, a base é a soma dos itens; no fixo, paga-se UMA vez por sessão.
/// </summary>
public static class RepasseDaSessaoComEletro
{
    public static decimal Calcular(
        BaseRepasse baseDoRepasse, decimal? percentual, decimal? valorFixo, IEnumerable<ItemDaSessao> itens)
    {
        var contam = itens.ToList();
        if (contam.Count == 0) return 0m;
        return baseDoRepasse switch
        {
            BaseRepasse.PercentualDaReceita =>
                Math.Round(contam.Sum(i => i.Valor) * (percentual ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero),
            _ => valorFixo ?? 0m
        };
    }
}
