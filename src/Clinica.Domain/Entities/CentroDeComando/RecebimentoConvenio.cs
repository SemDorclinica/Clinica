namespace Clinica.Domain.Entities.CentroDeComando;

/// <summary>
/// Um depósito do convênio registrado pelo GERENTE no centro de comando (dez/2026).
///
/// A clínica não tem faturista: ninguém dá baixa guia a guia, então o que o gerente sabe é
/// "a operadora X depositou R$ Y no dia Z (talvez referente à competência W)". Este registro
/// guarda exatamente isso e NADA além: ele não é rateado entre atendimentos, não cria
/// lançamento no Financeiro e não mexe na conciliação guia a guia. Serve para comparar
/// Produzido x Recebido x Descontos por convênio e competência.
///
/// Sem <see cref="Competencia"/> o depósito é "recebido sem identificação": aparece à parte,
/// nunca somado a um mês por palpite.
/// </summary>
public class RecebimentoConvenio
{
    public int Id { get; set; }

    /// <summary>Código do convênio no catálogo (o mesmo de <c>Paciente.ConvenioCodigo</c>).</summary>
    public string ConvenioCodigo { get; set; } = string.Empty;

    /// <summary>Nome do convênio no momento do registro (o catálogo pode mudar o nome depois).</summary>
    public string ConvenioNome { get; set; } = string.Empty;

    /// <summary>Dia em que o dinheiro caiu na conta.</summary>
    public DateOnly DataRecebimento { get; set; }

    /// <summary>Primeiro dia do mês das sessões que o depósito paga; nulo = sem identificação.</summary>
    public DateOnly? Competencia { get; set; }

    /// <summary>O que caiu na conta (líquido).</summary>
    public decimal Valor { get; set; }

    /// <summary>Descontos e retenções informados pela operadora (impostos retidos, taxas, glosas do demonstrativo).</summary>
    public decimal Descontos { get; set; }

    /// <summary>Referência do comprovante (número do documento, do demonstrativo, do extrato). Opcional.</summary>
    public string? ComprovanteReferencia { get; set; }

    /// <summary>Nome do arquivo do comprovante anexado. Opcional.</summary>
    public string? ComprovanteArquivoNome { get; set; }

    /// <summary>Conteúdo do comprovante anexado (PDF ou imagem). Opcional.</summary>
    public byte[]? ComprovanteArquivo { get; set; }

    public string? Observacao { get; set; }

    /// <summary>
    /// 0 no registro comum. Quando o gerente CONFIRMA que um segundo depósito de mesmo
    /// convênio, dia e valor existe de fato, ele recebe o próximo número — é o que o índice
    /// único usa para recusar o clique duplo e permitir o depósito repetido verdadeiro.
    /// </summary>
    public int Sequencia { get; set; }

    /// <summary>Por que o gerente registrou mesmo com aviso de duplicidade.</summary>
    public string? JustificativaDuplicidade { get; set; }

    public DateTime RegistradoEm { get; set; }
    public string RegistradoPor { get; set; } = string.Empty;

    public DateTime? CanceladoEm { get; set; }
    public string? CanceladoPor { get; set; }
    public string? MotivoCancelamento { get; set; }
}
