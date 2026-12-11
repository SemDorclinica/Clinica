namespace Clinica.Application.Modelos;

/// <summary>
/// R1-A12 e R1-A13 (homologação 11/12/2026): o catálogo de pacotes e a tabela de preço do
/// particular gravavam 99.999 sessões, R$ 99.999.999.999,00, validade de 999.999 dias e preço
/// "a partir de 2099". Um dedo escorregado no balcão mudava a tabela da clínica. Os tetos ficam
/// longe de qualquer caso real (o maior pacote de hoje é de R$ 1.500) e perto o bastante para
/// pegar o zero a mais.
/// </summary>
public static class TetosDoParticular
{
    public const decimal ValorMaximo = 50_000m;
    public const int SessoesMaximas = 200;
    /// <summary>Cinco anos.</summary>
    public const int ValidadeMaximaDias = 1825;
    public const int VigenciaAnosAFrente = 2;

    public const string RecusaValor =
        "Valor acima de R$ 50.000,00 — confira se não sobrou um zero. Valor maior que isso só a direção, pelo suporte.";
    public const string RecusaSessoes = "Um pacote pode ter no máximo 200 sessões. Confira o número.";
    public const string RecusaValidade = "A validade pode ser de no máximo 1825 dias (5 anos). Confira o número.";

    public static string? RecusaDaVigencia(DateOnly? vigenteDe, DateOnly hoje)
        => vigenteDe is { } de && de > hoje.AddYears(VigenciaAnosAFrente)
            ? $"A vigência pode começar no máximo {VigenciaAnosAFrente} anos à frente (até {hoje.AddYears(VigenciaAnosAFrente):dd/MM/yyyy}). Confira o ano."
            : null;
}
