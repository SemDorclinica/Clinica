using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A escolha da regra de repasse de um item (sessão de convênio por tipo, ou particular) — pura, usada pelo
/// Repasse do mês (<see cref="RepasseService.DoMesAsync"/>), pelo atendimento. Morava no fechamento por guia
/// recebida, que saiu inteiro em 18/12/2026 (direção: "nada se baseia por guia").
/// </summary>
public static class RegraDoRepasse
{
    /// <summary>Código e nome do pagador no item particular.</summary>
    public const string CodigoParticular = "PARTICULAR";
    public const string NomeParticular = "Particular";

    /// <summary>
    /// A regra do profissional vigente no dia do ATENDIMENTO que alcança o item. Ganha a mais
    /// específica (mais filtros preenchidos), depois a vigência mais recente, depois o maior Id.
    /// </summary>
    public static RegraRepasse? EscolherRegra(
        IEnumerable<RegraRepasse> regras, int profissionalId, DateOnly diaDoAtendimento,
        IReadOnlyList<string> convenios, TipoCodigo? tipo, string? modalidade)
        => regras
            .Where(r => r.ProfissionalId == profissionalId && r.VigenteEm(diaDoAtendimento)
                        && (string.IsNullOrWhiteSpace(r.ConvenioCodigo)
                            || convenios.Any(c => string.Equals(c, r.ConvenioCodigo.Trim(), StringComparison.OrdinalIgnoreCase)))
                        && (r.TipoGuia is null || r.TipoGuia == tipo)
                        && (string.IsNullOrWhiteSpace(r.ModalidadeCodigo)
                            || string.Equals(r.ModalidadeCodigo.Trim(), modalidade, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => (string.IsNullOrWhiteSpace(r.ConvenioCodigo) ? 0 : 1)
                                    + (r.TipoGuia is null ? 0 : 1)
                                    + (string.IsNullOrWhiteSpace(r.ModalidadeCodigo) ? 0 : 1))
            .ThenByDescending(r => r.VigenteDe ?? DateOnly.MinValue)
            .ThenByDescending(r => r.Id)
            .FirstOrDefault();

    /// <summary>
    /// O tipo de atendimento da sessão PARTICULAR, pela modalidade (dez/2026, "Dr. Lucas 150,00 80,00 40,00 30,00"):
    /// o valor por tipo da tela de Repasse vale também para o particular, que não tem código de faturamento. A
    /// acupuntura com eletro conta como acupuntura (a sessão particular é UM item); o BSV com acupuntura, como BSV.
    /// </summary>
    public static TipoCodigo TipoDaModalidade(ModalidadeAtendimento modalidade) => modalidade switch
    {
        ModalidadeAtendimento.Consulta => TipoCodigo.Consulta,
        ModalidadeAtendimento.BsvApenas or ModalidadeAtendimento.BsvComAcupuntura => TipoCodigo.Bsv,
        _ => TipoCodigo.Acupuntura
    };

    /// <summary>
    /// A regra da sessão particular (dez/2026). A regra com convênio escrito (o "Particular", ou o convênio da ficha
    /// que não gera guia) vence sempre, como antes; sem ela, vale a regra do profissional para o TIPO da sessão
    /// (<see cref="TipoDaModalidade"/>) — o valor padrão da grade, que diz "todos os convênios e particular" — e, sem
    /// ela, a regra geral do profissional.
    /// </summary>
    public static RegraRepasse? EscolherRegraParticular(
        IReadOnlyList<RegraRepasse> regras, int profissionalId, DateOnly dia,
        IReadOnlyList<string> convenios, TipoCodigo tipo, string? modalidade)
        => EscolherRegra(regras.Where(r => !string.IsNullOrWhiteSpace(r.ConvenioCodigo)), profissionalId, dia, convenios, tipo, modalidade)
           ?? EscolherRegra(regras, profissionalId, dia, convenios, tipo, modalidade);
}
