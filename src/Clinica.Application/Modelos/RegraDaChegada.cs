using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A REGRA DO "CHEGOU" (dez/2026, decisão da direção) — as frases e as pequenas decisões dela, num lugar só.
///
/// O que ela garante: ninguém pula de "Agendado" para "Realizado" pelo balcão; o profissional nunca é
/// barrado (a chegada que faltou é carimbada na entrada dele, marcada "sem registro da recepção"); a
/// hora da chegada é sempre a do relógio; e quem já chegou não vira falta nem cancelado sem motivo.
/// As recusas só valem com a chave de Configurações ligada (<c>ParametrosService.ChegadaObrigatoriaAsync</c>);
/// a marca "sem registro da recepção" vale sempre, e é ela que as Exceções da agenda contam.
/// </summary>
public static class RegraDaChegada
{
    /// <summary>A ação da trilha para a chegada carimbada pelo sistema (não é o "FilaChegada" do balcão).</summary>
    public const string AcaoSemRecepcao = "FilaChegadaSemRecepcao";

    /// <summary>O que falta para o balcão poder concluir este horário.</summary>
    public enum Falta { Nada, ChegadaDeHoje, ChegadaDeOutroDia }

    public static Falta OQueFalta(bool chaveLigada, StatusAgendamento status, DateTime? chegadaEm,
        DateTime? inicioEm, DateTime dataHora, DateTime agora)
        => !chaveLigada || status != StatusAgendamento.Agendado || chegadaEm is not null || inicioEm is not null
            ? Falta.Nada
            : dataHora.Date == agora.Date ? Falta.ChegadaDeHoje : Falta.ChegadaDeOutroDia;

    public static string RecusaDeConcluirSemChegada(DateTime dataHora, DateTime agora)
        => dataHora.Date == agora.Date
            ? "Este paciente ainda não tem a chegada registrada. Registre a chegada (\"Chegou\") antes de concluir a sessão."
            : $"Este horário é de {dataHora:dd/MM/yyyy} e ficou sem a chegada registrada. Registre a chegada dizendo o motivo de ela entrar só agora, e depois conclua.";

    public static string RecusaForaDoDia(DateTime dataHora)
        => $"Este horário é de {dataHora:dd/MM/yyyy}. Para registrar a chegada em outro dia, diga o motivo — ele fica na auditoria.";

    public static string RecusaSemMotivo(StatusAgendamento destino, DateTime chegada)
        => $"Este paciente tem a chegada registrada às {chegada:HH:mm}. Diga o motivo "
           + (destino == StatusAgendamento.Faltou ? "da falta" : "do cancelamento")
           + " — quem chegou e não foi atendido aparece para a direção com o motivo ao lado.";

    public const string PerguntaDoMotivo = "O paciente já tinha chegado. O que aconteceu?";

    /// <summary>Motivo aparado; vazio é nulo; recusa o que passa do teto da coluna.</summary>
    public static string? Motivo(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo)) return null;
        var limpo = motivo.Trim();
        return limpo.Length > 500 ? throw new InvalidOperationException("O motivo passa de 500 caracteres.") : limpo;
    }
}
