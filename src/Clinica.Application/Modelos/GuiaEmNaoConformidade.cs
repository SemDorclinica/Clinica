using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A NÃO CONFORMIDADE é problema da GUIA, não do atendimento (decisão da direção, 18/12/2026: "nada se baseia
/// por guia"). O atendimento aconteceu: ele CONTA no valor da gestão (produção, meta, resultado, repasse, saúde
/// dos pacientes) e a guia é avisada à parte, numa frase, só quando houver. Um lugar só para a pergunta e a frase.
/// </summary>
public static class GuiaEmNaoConformidade
{
    /// <summary>O atendimento tem alguma guia em não conformidade?</summary>
    public static bool Tem(Atendimento a) => a.Codigos.Any(c => c.Status == StatusCodigo.NaoConformidade);

    /// <summary>"N atendimentos com guia em não conformidade" (o valor já conta); nulo quando não há nenhum.</summary>
    public static string? Aviso(int atendimentos)
        => atendimentos <= 0 ? null
            : atendimentos == 1
                ? "1 atendimento com guia em não conformidade: o valor já conta, a guia se resolve no faturamento."
                : $"{atendimentos} atendimentos com guia em não conformidade: o valor já conta, a guia se resolve no faturamento.";
}
