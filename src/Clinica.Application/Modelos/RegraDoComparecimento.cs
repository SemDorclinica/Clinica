using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A declaração de comparecimento PROVA que a pessoa esteve aqui (homologação 11/12/2026 —
/// R1-A9, R4-A1 e R16-A1, risco legal). A clínica emitia "compareceu em 31/12/2099", sem
/// ninguém assinando e para quem a própria agenda dizia "Faltou". Três regras, num lugar só:
/// <list type="bullet">
/// <item>dia futuro é RECUSADO, no serviço (nenhuma porta passa);</item>
/// <item>sem quem assina, a folha não emite (a linha "Profissional responsável" saía em branco);</item>
/// <item>quando a agenda não mostra presença naquele dia, a tela PERGUNTA antes — a agenda pode
/// estar incompleta (o paciente veio sem horário), então é confirmação, não recusa.</item>
/// </list>
/// </summary>
public static class RegraDoComparecimento
{
    public const string RecusaDiaFuturo =
        "A declaração de comparecimento prova uma presença que já aconteceu: o dia do atendimento não pode ser depois de hoje.";

    public const string RecusaSemAssinante =
        "A declaração de comparecimento sai em nome de quem a assina — escolha o profissional em “Emitindo como”.";

    public static string? RecusaDoDia(DateOnly? dia, DateOnly hoje)
        => dia is { } d && d > hoje ? RecusaDiaFuturo : null;

    /// <summary>
    /// As horas de chegada e saída que a declaração imprime, lidas dos horários do paciente NAQUELE dia
    /// (dez/2026, R6-A5/R8-D5: a do posto saía "no horário do atendimento", a da gestão "das 01:00 às 01:40").
    /// Chegada: a mais cedo entre chegada registrada e início do atendimento; saída: o fim de atendimento mais
    /// tarde. Saída antes da chegada não sai (dado incoerente vira papel incoerente).
    /// </summary>
    public static (TimeOnly? Chegada, TimeOnly? Saida) HorasDoDia(IEnumerable<Agendamento> horariosDoDia)
    {
        var lista = horariosDoDia.Where(a => a.Status is not (StatusAgendamento.Cancelado or StatusAgendamento.Faltou)).ToList();
        var chegada = lista.Select(a => a.ChegadaEm ?? a.InicioAtendimentoEm).Where(h => h is not null).Min();
        var saida = lista.Select(a => a.FimAtendimentoEm).Where(h => h is not null).Max();
        TimeOnly? c = chegada is { } x ? TimeOnly.FromDateTime(x) : null;
        TimeOnly? s = saida is { } y ? TimeOnly.FromDateTime(y) : null;
        if (chegada is not null && saida is not null && saida < chegada) s = null;
        return (c, s);
    }

    /// <summary>
    /// A pergunta antes de emitir, lida dos horários do paciente NAQUELE dia. Nula quando a agenda
    /// mostra presença (chegada registrada, sessão realizada ou lançada por fora).
    /// </summary>
    public static string? PerguntaAntesDeEmitir(IEnumerable<Agendamento> horariosDoDia, DateOnly dia)
    {
        var lista = horariosDoDia.ToList();
        if (lista.Any(a => a.ChegadaEm is not null
                           || a.Status is StatusAgendamento.Realizado or StatusAgendamento.Substituido))
            return null;

        var quando = dia.ToString("dd/MM/yyyy");
        if (lista.Count == 0)
            return $"A agenda não tem horário deste paciente em {quando}. A declaração afirma que ele compareceu — "
                   + "confira o dia antes de emitir.";
        if (lista.All(a => a.Status == StatusAgendamento.Faltou))
            return $"A agenda diz que o paciente FALTOU em {quando}. Emitir uma declaração de que ele compareceu?";
        if (lista.All(a => a.Status is StatusAgendamento.Faltou or StatusAgendamento.Cancelado))
            return $"O horário deste paciente em {quando} está CANCELADO (ou marcado como falta). Emitir uma declaração de que ele compareceu?";
        return $"A chegada deste paciente em {quando} não foi registrada na agenda. Emitir a declaração de comparecimento assim mesmo?";
    }
}
