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
}
