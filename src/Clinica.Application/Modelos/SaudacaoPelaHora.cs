namespace Clinica.Application.Modelos;

/// <summary>
/// A saudação pela hora, num lugar só (Mesa da direção, Início do balcão e o chat da equipe).
/// De madrugada (antes das 5h) ainda é "Boa noite": quem entra às 02:42 não está começando o dia
/// (G7-D1, homologação de 11/12/2026).
/// </summary>
public static class SaudacaoPelaHora
{
    /// <summary>Hora em que a madrugada vira manhã.</summary>
    public const int InicioDaManha = 5;

    public static string Parte(int hora) => hora switch
    {
        < InicioDaManha => "Boa noite",
        < 12 => "Bom dia",
        < 18 => "Boa tarde",
        _ => "Boa noite"
    };
}
