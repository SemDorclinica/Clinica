namespace Clinica.Application.Tablet;

/// <summary>
/// Como o portal rotula um documento clínico cancelado no histórico da ficha (Clínico A4,
/// homologação dez/2026). A substituição é um cancelamento cujo motivo nasce com "Substituído"
/// (<c>DocumentoClinicoService</c> e a correção de rascunho do portal); o resto é cancelamento.
/// </summary>
public static class SituacaoDocumentoTablet
{
    public const string Substituido = "Substituido";
    public const string Cancelado = "Cancelado";

    public static string DoCancelamento(string? motivo)
        => motivo?.TrimStart().StartsWith("Substituído", StringComparison.OrdinalIgnoreCase) == true ? Substituido : Cancelado;
}
