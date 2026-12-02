namespace Clinica.Domain.Entities;

/// <summary>
/// Uma GRD (Guia de Remessa / Protocolo de Remessa de Contas) que a operadora devolveu e que o
/// faturamento importou para CONFERIR contra o sistema (dez/2026, "Conferir GRD"). Guardada para
/// duas coisas: não conciliar o mesmo arquivo duas vezes (o hash é único) e servir de base ao
/// recebível (lote, total e as guias com o valor que a operadora reconheceu).
///
/// Não é registro clínico: é documento de cobrança. Não se apaga pela tela (a conferência é
/// refeita a partir dela sempre que aberta).
/// </summary>
public class GrdImportada
{
    public const int ArquivoMaximo = 200;
    public const int LoteMaximo = 40;

    public int Id { get; set; }

    /// <summary>O convênio da GRD (código do catálogo: "Amil", "CVdb38f1f7"…), escolhido ao importar.</summary>
    public string ConvenioCodigo { get; set; } = string.Empty;

    /// <summary>De qual leitor saiu ("AmilCsv", "SulAmericaPdf") — o ponto de extensão.</summary>
    public string Formato { get; set; } = string.Empty;

    public string NomeArquivo { get; set; } = string.Empty;

    /// <summary>SHA-256 do arquivo (hex minúsculo). Único: o mesmo arquivo não entra duas vezes.</summary>
    public string HashArquivo { get; set; } = string.Empty;

    /// <summary>Número do lote/GRD na operadora, quando o arquivo traz (a Amil em CSV não traz).</summary>
    public string? Lote { get; set; }

    public DateOnly? DataFechamento { get; set; }

    /// <summary>Total que a GRD declara (ou a soma das guias, quando ela não declara).</summary>
    public decimal ValorTotal { get; set; }

    public DateTime ImportadaEm { get; set; }
    public string ImportadaPor { get; set; } = string.Empty;

    public List<GuiaDaGrd> Guias { get; set; } = new();
}

/// <summary>Tipo da guia na GRD: consulta, ou tratamento (SP/SADT — acupuntura, eletro, BSV).</summary>
public enum TipoGuiaGrd
{
    Consulta,
    Tratamento
}

/// <summary>Uma guia listada numa <see cref="GrdImportada"/>, como a operadora a mostrou.</summary>
public class GuiaDaGrd
{
    public const int NumeroMaximo = 40;
    public const int NomeMaximo = 160;
    public const int ObservacaoMaximo = 1000;

    public int Id { get; set; }
    public int GrdImportadaId { get; set; }
    public GrdImportada? Grd { get; set; }

    /// <summary>Nº da guia na GRD (Amil: número da guia; SulAmérica: nº da guia no prestador, 7700000…).</summary>
    public string NumeroGuia { get; set; } = string.Empty;

    /// <summary>A senha de autorização (Amil CO…/TR…; SulAmérica SP/SADT 505…). Consulta SulAmérica não tem.</summary>
    public string? Senha { get; set; }

    public string? GuiaPrincipal { get; set; }
    public string? Carteirinha { get; set; }
    public string NomeBeneficiario { get; set; } = string.Empty;
    public DateOnly DataAtendimento { get; set; }
    public TipoGuiaGrd Tipo { get; set; }
    public decimal Valor { get; set; }

    /// <summary>Observações/justificativas que a operadora escreveu na guia (uma por linha).</summary>
    public string? Observacoes { get; set; }

    /// <summary>O código do sistema que recebeu baixa (ou correção) por esta guia — o vínculo do recebível.</summary>
    public int? CodigoId { get; set; }

    /// <summary>
    /// O número com que a guia é BAIXADA no sistema: a senha quando há; sem senha (consulta
    /// SulAmérica), o número da guia na GRD. No sistema, NumeroGuiaReal guarda isto.
    /// </summary>
    public string NumeroParaBaixa => string.IsNullOrWhiteSpace(Senha) ? NumeroGuia : Senha.Trim();
}
