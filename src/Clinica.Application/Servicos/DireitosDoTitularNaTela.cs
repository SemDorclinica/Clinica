namespace Clinica.Application.Servicos;

/// <summary>
/// O que o cartão "Direitos do titular" da ficha AFIRMA (dez/2026, achado G12-A1 da homologação de 11/12).
/// O texto dizia "o balcão exporta, a direção elimina", mas exportar pede acesso ao prontuário — que a
/// recepção não tem (o pacote leva dado de saúde, art. 5º, II). A tela não pode prometer o que o botão
/// recusa: a frase diz quem faz cada coisa e, para quem não pode exportar, o que fazer com o pedido.
/// </summary>
public static class DireitosDoTitularNaTela
{
    public const string QuemFaz =
        "Anonimizar não tem volta e por isso pede permissão própria. Exportar leva o prontuário, então pede "
        + "acesso a ele: a direção (ou o profissional) exporta e a direção elimina.";

    public const string SemExportar =
        "Você não tem acesso ao prontuário, então não exporta daqui: anote o pedido do titular e encaminhe à direção, "
        + "que tem 15 dias para responder (LGPD, art. 19).";

    /// <summary>A frase ao lado dos botões: a regra geral e, para quem não exporta, o caminho.</summary>
    public static string Frase(bool podeExportar) => podeExportar ? QuemFaz : $"{QuemFaz} {SemExportar}";
}
