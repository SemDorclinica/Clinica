using Clinica.Domain.Entities;

namespace Clinica.Application.Formatacao;

/// <summary>
/// Como se escreve o número de um atendimento no meio de uma frase (D296, 24/12/2026). Uma regra só: com número,
/// "nº 2026-000042"; sem número gravado, "#419", sem o "nº". Antes cada frase escrevia o seu, e o atendimento sem
/// número saía "nº #419" (o número dito duas vezes) ou "nº " seguido de nada.
/// </summary>
public static class NumeroDoAtendimento
{
    /// <summary>Para o número que já veio do serviço, com o "#id" no lugar do que falta.</summary>
    public static string Escrever(string numero) => numero.StartsWith('#') ? numero : $"nº {numero}";

    /// <summary>O mesmo, no começo de uma linha de lista: "Nº 2026-000042" ou "#419".</summary>
    public static string EscreverNoInicio(string numero) => numero.StartsWith('#') ? numero : $"Nº {numero}";

    /// <summary>Para o atendimento como está gravado: o número pode faltar.</summary>
    public static string Escrever(Atendimento atendimento)
        => string.IsNullOrWhiteSpace(atendimento.Numero) ? $"#{atendimento.Id}" : Escrever(atendimento.Numero);
}
