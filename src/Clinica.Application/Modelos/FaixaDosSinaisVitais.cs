using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que o REGISTRO DE ENFERMAGEM impresso destaca (dez/2026, homologação 11/12, R6-D6: FC 300 e SpO₂ 50 saíam
/// no papel iguais a um valor normal). Não recusa nada — a recusa é a da implausibilidade, em
/// <see cref="EvolucaoEnfermagem.CriticarSinaisVitais"/>; aqui é só o que pede o olho de quem lê o papel.
///
/// Faixa de referência do ADULTO em repouso, a mesma que a enfermagem usa de cabeça; fora dela, o valor sai
/// destacado. As chaves são os nomes dos campos como a API os entrega (camelCase), para a tela marcar o campo.
/// </summary>
public static class FaixaDosSinaisVitais
{
    public sealed record Faixa(string Campo, string Unidade, decimal Minimo, decimal Maximo);

    public static readonly IReadOnlyList<Faixa> Faixas =
    [
        new("pressaoSistolica", "mmHg", 90, 139),
        new("pressaoDiastolica", "mmHg", 60, 89),
        new("frequenciaCardiaca", "bpm", 50, 100),
        new("frequenciaRespiratoria", "irpm", 12, 20),
        new("temperatura", "°C", 35.5m, 37.7m),
        new("saturacaoOxigenio", "%", 94, 100),
        new("dor", "/10", 0, 6),
    ];

    /// <summary>Os campos do registro com valor fora da faixa — vazio quando está tudo dentro (ou sem valor).</summary>
    public static string[] ForaDaFaixa(EvolucaoEnfermagem e)
        => Faixas.Where(f => Valor(e, f.Campo) is { } v && (v < f.Minimo || v > f.Maximo)).Select(f => f.Campo).ToArray();

    private static decimal? Valor(EvolucaoEnfermagem e, string campo) => campo switch
    {
        "pressaoSistolica" => e.PressaoSistolica,
        "pressaoDiastolica" => e.PressaoDiastolica,
        "frequenciaCardiaca" => e.FrequenciaCardiaca,
        "frequenciaRespiratoria" => e.FrequenciaRespiratoria,
        "temperatura" => e.Temperatura,
        "saturacaoOxigenio" => e.SaturacaoOxigenio,
        "dor" => e.Dor,
        _ => null
    };
}
