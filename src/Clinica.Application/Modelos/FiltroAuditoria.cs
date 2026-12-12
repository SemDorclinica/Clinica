namespace Clinica.Application.Modelos;

/// <summary>
/// Filtro da trilha de auditoria (parcela 21).
///
/// Existe como objeto — e não como uma pilha de parâmetros — porque os campos entram no
/// SQL juntos, e uma assinatura de seis argumentos opcionais acabaria chamada com os
/// valores na ordem errada em algum ponto.
/// </summary>
public sealed class FiltroAuditoria
{
    /// <summary>Ação executada, casada por PREFIXO ("Conta" acha ContaCriada e ContaReagendada").</summary>
    public string? Acao { get; set; }

    /// <summary>Quem executou. Casa por trecho — o operador é digitado, não escolhido.</summary>
    public string? Operador { get; set; }

    /// <summary>
    /// Logins dos usuários cujo NOME casa com <see cref="Operador"/> (G9-D1, dez/2026): o evento
    /// grava o login, e quem procura digita o nome. Preenchido pelo <c>AuditoriaService</c>;
    /// <c>null</c> = só o trecho digitado.
    /// </summary>
    public IReadOnlyList<string>? LoginsDoOperador { get; set; }

    /// <summary>Trecho do detalhe (nº de guia, motivo, valor escrito).</summary>
    public string? Termo { get; set; }

    public DateOnly? Inicio { get; set; }

    public DateOnly? Fim { get; set; }

    /// <summary>Trilha de um paciente específico.</summary>
    public int? PacienteId { get; set; }

    /// <summary>
    /// Só as LEITURAS do prontuário (dez/2026, G10-A1): os <c>ProntuarioAcessado:*</c> dos apps
    /// E as leituras do Posto Clínico/portal (<c>Tablet*Consultad*</c>, <c>TabletClinicoPdf</c>).
    /// Vence <see cref="Acao"/>. A lista mora em <c>AcessoProntuarioService.EhLeituraDoProntuario</c>.
    /// </summary>
    public bool SomenteLeiturasDoProntuario { get; set; }

    /// <summary>Trilha de uma guia específica.</summary>
    public int? CodigoId { get; set; }

    /// <summary>
    /// Corte no BANCO. A trilha cresce para sempre — é a tabela que mais cresce no sistema,
    /// porque toda ação que mexe em dinheiro escreve nela —, e trazer tudo para descartar
    /// em memória é exatamente o que a convenção do projeto proíbe.
    /// </summary>
    public int Limite { get; set; } = 300;
}
