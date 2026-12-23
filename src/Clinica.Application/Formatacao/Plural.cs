using System.Globalization;

namespace Clinica.Application.Formatacao;

/// <summary>
/// Singular e plural de verdade (homologação 21/12/2026: as telas do Estoque e da Recepção diziam "item(ns)",
/// "40 movimento(s)", "2 pessoa(s) lançaram", "10 horário(s) marcado(s)" — o jeito de quem não quis escrever a
/// regra). Zero vai no plural, como se fala: "0 itens".
/// </summary>
public static class Plural
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"1 item" / "3 itens" / "1.250 itens".</summary>
    public static string Contar(int n, string um, string varios)
        => n == 1 ? $"1 {um}" : $"{n.ToString("N0", PtBr)} {varios}";

    /// <summary>Só a palavra, para quando o número vem noutro lugar da frase ("de 14 itens", "lançaram").</summary>
    public static string Palavra(int n, string um, string varios) => n == 1 ? um : varios;

    /// <summary>
    /// A palavra de uma medida escrita com uma casa decimal: "1,5 ponto", "2 pontos". Em português o plural
    /// começa no dois, e o zero segue a regra da casa ("0 pontos").
    /// </summary>
    public static string Palavra(double medida, string um, string varios)
        => Math.Abs(Math.Round(medida, 1)) is > 0 and < 2 ? um : varios;
}
