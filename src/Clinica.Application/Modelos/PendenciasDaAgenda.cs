using System.Globalization;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>Um horário do próximo dia de agenda que ainda não tem "confirmou".</summary>
public sealed record SemConfirmacao(int AgendamentoId, string Hora, string Paciente, string Profissional, string Atendimento, string Situacao, bool PedeLigacao);

/// <summary>Uma falta ou um cancelamento do mês.</summary>
public sealed record FaltaOuCancelamento(int AgendamentoId, DateTime DataHora, string Quando, string Paciente, string Profissional, string Atendimento, bool Falta);

/// <summary>Faltas e cancelamentos do mês, com a taxa sobre os horários que já passaram.</summary>
public sealed record FaltasDoMes(IReadOnlyList<FaltaOuCancelamento> Linhas, int Faltas, int Cancelamentos, int Horarios)
{
    /// <summary>"12,5% dos horários do mês" — sem horário nenhum não há taxa.</summary>
    public string Nota => Horarios == 0
        ? "nenhum horário no mês até agora"
        : $"{((Faltas + Cancelamentos) * 100m / Horarios).ToString("0.#", PendenciasDaAgenda.PtBr)}% dos {Horarios} horários até agora";
}

/// <summary>
/// FALTAS E PENDÊNCIAS (21/12/2026): o que a gestora precisa cobrar na agenda, numa página só: quem ainda não confirmou o
/// próximo dia, quem foi atendido e continua sem evolução, e as faltas do mês. As leituras são as que já existiam (a rodada
/// de confirmação, a dívida de evolução e a agenda do período); aqui fica só o cruzamento. Pura, com teste.
/// </summary>
public static class PendenciasDaAgenda
{
    internal static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Até quantos dias à frente se procura o próximo dia com agenda (o feriado prolongado cabe).</summary>
    public const int DiasAFrente = 5;

    /// <summary>
    /// O próximo dia, a partir de amanhã, com horário marcado: na sexta é a segunda-feira que pede confirmação, e não um
    /// sábado vazio. Sem nada marcado, amanhã.
    /// </summary>
    public static DateOnly ProximoDia(IEnumerable<Agendamento> aFrente, DateOnly hoje)
    {
        var amanha = hoje.AddDays(1);
        return aFrente
            .Where(a => a.Status == StatusAgendamento.Agendado)
            .Select(a => DateOnly.FromDateTime(a.DataHora))
            .Where(d => d >= amanha)
            .OrderBy(d => d)
            .Select(d => (DateOnly?)d)
            .FirstOrDefault() ?? amanha;
    }

    /// <summary>
    /// Os horários marcados do dia sem "confirmou". O contato da rodada diz a situação de cada um; o horário que ainda nem
    /// entrou na rodada aparece como "não avisado". Dispensado saiu da rodada de propósito: não é pendência.
    /// </summary>
    public static IReadOnlyList<SemConfirmacao> SemConfirmar(
        IEnumerable<Agendamento> doDia, IEnumerable<ContatoCampanha> contatos, DateOnly dia)
    {
        var porHorario = contatos.Where(c => c.AgendamentoId is not null)
            .GroupBy(c => c.AgendamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Id)
                .Select(c => RodadaDeConfirmacao.Classificar(c.Status, c.EnviadoEm, c.Comentario)).First());
        return doDia
            .Where(a => a.Status == StatusAgendamento.Agendado && DateOnly.FromDateTime(a.DataHora) == dia)
            .Select(a => (Horario: a, Estado: porHorario.TryGetValue(a.Id, out var e) ? e : SituacaoConfirmacao.NaoAvisado))
            .Where(x => x.Estado is not (SituacaoConfirmacao.Confirmou or SituacaoConfirmacao.Dispensado))
            .OrderByDescending(x => PedeLigacao(x.Estado)).ThenBy(x => x.Horario.DataHora).ThenBy(x => x.Horario.Id)
            .Select(x => new SemConfirmacao(x.Horario.Id, x.Horario.DataHora.ToString("HH:mm", PtBr), Paciente(x.Horario),
                Profissional(x.Horario), CatalogoModalidades.NomeDoHorario(x.Horario), Situacao(x.Estado), PedeLigacao(x.Estado)))
            .ToList();
    }

    private static bool PedeLigacao(SituacaoConfirmacao e) => e is SituacaoConfirmacao.PediuRemarcar or SituacaoConfirmacao.PediuCancelar;

    public static string Situacao(SituacaoConfirmacao e) => e switch
    {
        SituacaoConfirmacao.AvisadoSemResposta => "avisado, sem resposta",
        SituacaoConfirmacao.PediuRemarcar => "pediu para remarcar",
        SituacaoConfirmacao.PediuCancelar => "pediu para cancelar",
        SituacaoConfirmacao.Confirmou => "confirmou",
        SituacaoConfirmacao.Dispensado => "dispensado",
        _ => "não avisado"
    };

    /// <summary>
    /// Faltas e cancelamentos dos horários do período, do mais novo para o mais antigo. A taxa é sobre os horários que JÁ
    /// passaram (o que está marcado para a frente ainda não faltou) mais os já cancelados; o substituído não conta, porque a
    /// sessão aconteceu noutro horário.
    /// </summary>
    public static FaltasDoMes Faltas(IEnumerable<Agendamento> doPeriodo, DateTime agora)
    {
        var lista = doPeriodo.Where(a => a.Status != StatusAgendamento.Substituido).ToList();
        var linhas = lista
            .Where(a => a.Status is StatusAgendamento.Faltou or StatusAgendamento.Cancelado)
            .OrderByDescending(a => a.DataHora).ThenBy(a => a.Id)
            .Select(a => new FaltaOuCancelamento(a.Id, a.DataHora, a.DataHora.ToString("dd/MM 'às' HH:mm", PtBr), Paciente(a),
                Profissional(a), CatalogoModalidades.NomeDoHorario(a), a.Status == StatusAgendamento.Faltou))
            .ToList();
        return new FaltasDoMes(linhas, linhas.Count(l => l.Falta), linhas.Count(l => !l.Falta),
            lista.Count(a => a.DataHora <= agora || a.Status is StatusAgendamento.Faltou or StatusAgendamento.Cancelado));
    }

    /// <summary>"amanhã, 22/12" ou "segunda-feira, 21/12".</summary>
    public static string NomeDoDia(DateOnly dia, DateOnly hoje) => dia == hoje.AddDays(1)
        ? $"amanhã, {dia.ToString("dd/MM", PtBr)}"
        : $"{PtBr.DateTimeFormat.GetDayName(dia.DayOfWeek)}, {dia.ToString("dd/MM", PtBr)}";

    private static string Paciente(Agendamento a) => a.Paciente?.Nome?.Trim() is { Length: > 0 } n ? n : "Paciente";
    private static string Profissional(Agendamento a) => a.Profissional?.Rotulo ?? "sem profissional";
}
