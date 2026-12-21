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
    /// A regra do profissional vigente no dia do ATENDIMENTO que alcança o item. Ganha a da ESPECIALIDADE da
    /// consulta quando há (dez/2026), depois a mais específica (mais filtros preenchidos), depois a vigência mais
    /// recente, depois o maior Id.
    ///
    /// A especialidade (dez/2026, pedido do dono: o seletor da especialidade na consulta de especialidade): a regra
    /// com <see cref="RegraRepasse.EspecialidadeCodigo"/> só alcança a CONSULTA daquela especialidade, seja o código
    /// "Consulta" ou "Consulta de especialidade" (é a especialidade que diferencia a consulta de psiquiatria da de
    /// geriatria, como no preço particular). A consulta de especialidade sem regra própria cai na regra dela sem
    /// especialidade (as gravadas antes do seletor) e, sem ela, no valor PADRÃO da consulta: a coluna Consulta da
    /// grade é uma só, e a especialidade é a exceção dentro dela.
    /// </summary>
    public static RegraRepasse? EscolherRegra(
        IEnumerable<RegraRepasse> regras, int profissionalId, DateOnly diaDoAtendimento,
        IReadOnlyList<string> convenios, TipoCodigo? tipo, string? modalidade, string? especialidade = null)
        => regras
            .Where(r => r.ProfissionalId == profissionalId && r.VigenteEm(diaDoAtendimento)
                        && (string.IsNullOrWhiteSpace(r.ConvenioCodigo)
                            || convenios.Any(c => string.Equals(c, r.ConvenioCodigo.Trim(), StringComparison.OrdinalIgnoreCase)))
                        && AlcancaOTipo(r, tipo, especialidade)
                        && (string.IsNullOrWhiteSpace(r.ModalidadeCodigo)
                            || string.Equals(r.ModalidadeCodigo.Trim(), modalidade, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => TemEspecialidade(r) ? 1 : 0)
            .ThenByDescending(r => (string.IsNullOrWhiteSpace(r.ConvenioCodigo) ? 0m : 1m)
                                   + PesoDoTipo(r, tipo)
                                   + (string.IsNullOrWhiteSpace(r.ModalidadeCodigo) ? 0m : 1m))
            .ThenByDescending(r => r.VigenteDe ?? DateOnly.MinValue)
            .ThenByDescending(r => r.Id)
            .FirstOrDefault();

    /// <summary>Consulta e consulta de especialidade: os dois tipos que a coluna Consulta da grade escreve.</summary>
    public static bool EhConsulta(TipoCodigo? tipo) => tipo is TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade;

    private static bool TemEspecialidade(RegraRepasse r) => !string.IsNullOrWhiteSpace(r.EspecialidadeCodigo);

    /// <summary>
    /// A regra alcança o tipo (e a especialidade) do item? Sem tipo, alcança todos; com tipo, o mesmo tipo; a de
    /// especialidade, a consulta daquela especialidade; e a de consulta, também a consulta de especialidade.
    /// </summary>
    private static bool AlcancaOTipo(RegraRepasse r, TipoCodigo? tipo, string? especialidade)
    {
        if (TemEspecialidade(r))
            return EhConsulta(tipo) && (r.TipoGuia is null || EhConsulta(r.TipoGuia))
                   && string.Equals(r.EspecialidadeCodigo!.Trim(), especialidade?.Trim(), StringComparison.OrdinalIgnoreCase);
        return r.TipoGuia is null || r.TipoGuia == tipo
               || (r.TipoGuia == TipoCodigo.Consulta && tipo == TipoCodigo.ConsultaEspecialidade);
    }

    /// <summary>
    /// O peso do tipo na escolha: o mesmo tipo vale 1 (como sempre valeu, ao lado do convênio e da modalidade); a
    /// regra da consulta alcançando a consulta de especialidade vale meio, para a regra própria da consulta de
    /// especialidade vencê-la e ela vencer a regra sem tipo.
    /// </summary>
    private static decimal PesoDoTipo(RegraRepasse r, TipoCodigo? tipo)
        => r.TipoGuia is null ? 0m : r.TipoGuia == tipo || TemEspecialidade(r) ? 1m : 0.5m;

    /// <summary>
    /// A especialidade da consulta de um código de convênio: a do código (a da rotação da Petrobras, a da consulta
    /// avulsa) e, sem ela, a da consulta no atendimento. Nula fora da consulta.
    /// </summary>
    public static string? EspecialidadeDoCodigo(CodigoFaturamento c)
        => !EhConsulta(c.Tipo) ? null
            : Limpo(c.EspecialidadeCodigo) ?? c.Especialidade?.ToString() ?? EspecialidadeDoAtendimento(c.Atendimento);

    /// <summary>A especialidade da consulta no atendimento (código do catálogo, ou a embutida).</summary>
    public static string? EspecialidadeDoAtendimento(Atendimento? a)
        => a is null ? null : Limpo(a.EspecialidadeConsultaCodigo) ?? a.EspecialidadeConsulta?.ToString();

    private static string? Limpo(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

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
    /// ela, a regra geral do profissional. O valor da ESPECIALIDADE da consulta (dez/2026) vence a regra escrita para o
    /// particular sem especialidade: é o valor que a grade mostra para aquela consulta.
    /// </summary>
    public static RegraRepasse? EscolherRegraParticular(
        IReadOnlyList<RegraRepasse> regras, int profissionalId, DateOnly dia,
        IReadOnlyList<string> convenios, TipoCodigo tipo, string? modalidade, string? especialidade = null)
        => EscolherRegra(regras.Where(r => !string.IsNullOrWhiteSpace(r.ConvenioCodigo) || TemEspecialidade(r)),
               profissionalId, dia, convenios, tipo, modalidade, especialidade)
           ?? EscolherRegra(regras, profissionalId, dia, convenios, tipo, modalidade, especialidade);
}
