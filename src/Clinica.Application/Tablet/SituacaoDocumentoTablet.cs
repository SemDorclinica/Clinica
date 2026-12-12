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
        => EhSubstituicao(motivo) ? Substituido : Cancelado;

    /// <summary>"Substituído pelo documento…" e "Substituída pela prescrição…" (a infusão corrigida no posto)
    /// são substituições; a gestão usa a mesma regra no histórico de infusões (Clínico R2-D3).</summary>
    public static bool EhSubstituicao(string? motivo)
        => motivo?.TrimStart() is { } m && (m.StartsWith("Substituído", StringComparison.OrdinalIgnoreCase)
            || m.StartsWith("Substituída", StringComparison.OrdinalIgnoreCase));
}
