using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>Uma linha do rastro do horário: quando, quem e o que aconteceu, em português de balcão.</summary>
public sealed record PassoDoRastro(DateTime? Quando, string Quem, string OQue)
{
    /// <summary>"11/12/2026 09:14 · hml.recepcao · remarcou de 04/01/2027 10:00 para 11/01/2027 10:00".</summary>
    public string Texto => Quando is { } q
        ? $"{q.ToString("dd'/'MM'/'yyyy HH':'mm", CultureInfo.InvariantCulture)} · {Quem} · {OQue}"
        : $"{Quem} · {OQue}";
}

/// <summary>
/// O RASTRO DO HORÁRIO (homologação R2, achados R29-A1 e R21-D1): o "Abrir o horário" mostrava só "Marcado por …"
/// — quem remarcou, cancelou ou marcou falta não aparecia em lugar nenhum da tela. Cada mudança já ia para a
/// auditoria, agora com o <c>AgendamentoId</c>; aqui ela vira frase. A primeira linha é a marcação, lida do próprio
/// horário (CriadoPor/CriadoEm), porque a marcação nunca foi um evento da auditoria.
/// </summary>
public static class RastroDoHorario
{
    public const string Titulo = "Histórico do horário";

    public const string SemMudancas = "Nenhuma mudança registrada depois da marcação.";

    /// <summary>O rastro inteiro, do mais antigo ao mais recente: a marcação e cada evento gravado.</summary>
    public static IReadOnlyList<PassoDoRastro> Montar(Agendamento horario, IEnumerable<EventoAuditoria> eventos)
    {
        var passos = new List<PassoDoRastro>();
        if (!string.IsNullOrWhiteSpace(horario.CriadoPor))
            passos.Add(new PassoDoRastro(horario.CriadoEm, horario.CriadoPor.Trim(), "marcou o horário"));
        passos.AddRange(eventos.OrderBy(e => e.DataHora).ThenBy(e => e.Id)
            .Select(e => new PassoDoRastro(e.DataHora, string.IsNullOrWhiteSpace(e.Operador) ? "?" : e.Operador.Trim(), Frase(e))));
        return passos;
    }

    /// <summary>O que o evento quer dizer, sem o nome técnico da ação.</summary>
    public static string Frase(EventoAuditoria e)
    {
        var d = (e.Detalhe ?? "").Trim();
        return e.Acao switch
        {
            "AgendamentoRemarcado" => Remarcou(d),
            "AgendamentoCancelado" => "cancelou o horário" + Motivo(d) + (d.Contains("horário de casal", StringComparison.Ordinal) ? " (o casal)" : ""),
            "AgendamentoFalta" => "marcou falta" + (d.Contains("horário de casal", StringComparison.Ordinal) ? " (o casal)" : ""),
            "AgendamentoSubstituido" => "encerrou o horário pela sessão lançada por fora (conciliação da agenda)",
            "FilaChegada" => $"registrou a chegada{Hora(d, "Check-in às ")}",
            "FilaChamada" => $"chamou o paciente{Hora(d, "Chamado às ")}",
            "FilaChamadaDesfeita" => "desfez a chamada",
            "FilaEntrada" => $"iniciou o atendimento{Hora(d, "Entrou na sala às ")}",
            "FilaAtendimentoEncerrado" => $"encerrou o atendimento{Hora(d, "Atendimento encerrado às ")}",
            "FilaAtendimentoReaberto" => "reabriu o atendimento encerrado",
            // "Apagado o carimbo de check-in (11/12/2026 09:02) — horário de …": o "Desfazer chegada" (R15-A4).
            "FilaEtapaVoltada" => d.Contains("carimbo de check-in", StringComparison.Ordinal)
                ? "desfez a chegada (voltou a \"Marcado\")"
                : "voltou uma etapa da fila" + (d.Length > 0 ? $" ({Antes(d, " — ").Replace("Apagado o carimbo de ", "apagou ", StringComparison.Ordinal)})" : ""),
            "PresencaConfirmada" => "concluiu a sessão",
            "AtendimentoPreparado" => "lançou o atendimento e as guias",
            "SessaoMarcadaParticular" => "passou o horário a PARTICULAR",
            "SessaoVoltouAoConvenio" => "voltou o horário ao convênio",
            "ConfirmacaoReaberta" => "a confirmação do paciente recomeçou na data nova",
            "InfertilidadeGuiaInterna" => "trocou a guia interna da infertilidade",
            "CasalFormado" => "formou o casal",
            "CasalDesfeito" => "desfez o casal",
            "CasalSeparado" => "separou o casal" + (d.Length > 0 ? $" ({Depois(d, "— ").Split(';')[0].Trim()})" : ""),
            "CasalTitularTrocado" or "CasalTitularTrocada" => "trocou quem paga no casal",
            "CasalSoUmCompareceu" => "registrou que só um do casal compareceu",
            "EnfermagemPendenteNaConclusao" => "concluiu com a evolução de enfermagem ainda pendente",
            "EnfermagemConferidaNaConclusao" => "conferiu a enfermagem na conclusão",
            _ => d.Length > 0 ? d : e.Acao
        };
    }

    // "De 04/01/2027 10:00 para 11/01/2027 10:00 · reaberto (estava Cancelado)" → "reabriu o horário (estava cancelado): de … para …".
    private static string Remarcou(string d)
    {
        if (!d.StartsWith("De ", StringComparison.Ordinal))
            return d.Length > 0 ? "alterou o horário: " + Depois(d, "— ") : "alterou o horário";
        var partes = d.Split(" · ", StringSplitOptions.RemoveEmptyEntries);
        var deonde = "d" + partes[0][1..];
        var extras = partes.Skip(1).Where(p => !p.StartsWith("reaberto", StringComparison.Ordinal)).ToList();
        var reaberto = partes.Skip(1).FirstOrDefault(p => p.StartsWith("reaberto", StringComparison.Ordinal));
        var verbo = reaberto is null
            ? (partes[0].Contains(" para ", StringComparison.Ordinal) && Igual(partes[0]) ? "alterou o horário" : "remarcou")
            : "reabriu o horário " + reaberto["reaberto ".Length..].ToLowerInvariant().Replace("faltou", "falta", StringComparison.Ordinal) + ",";
        return $"{verbo} {deonde}" + (extras.Count > 0 ? " · " + string.Join(" · ", extras) : "");
    }

    // "De X para X" (mesma data e hora): ajuste de sala, duração ou observação.
    private static bool Igual(string deParaTexto)
    {
        var i = deParaTexto.IndexOf(" para ", StringComparison.Ordinal);
        return i > 3 && deParaTexto[3..i] == deParaTexto[(i + 6)..];
    }

    private static string Motivo(string d)
    {
        const string marca = " · motivo: ";
        var i = d.IndexOf(marca, StringComparison.Ordinal);
        if (i < 0) return "";
        var motivo = d[(i + marca.Length)..];
        var fim = motivo.IndexOf(" · horário de casal", StringComparison.Ordinal);
        if (fim >= 0) motivo = motivo[..fim];
        return $" — motivo: {motivo.Trim()}";
    }

    private static string Hora(string d, string prefixo)
        => d.StartsWith(prefixo, StringComparison.Ordinal) && d.Length >= prefixo.Length + 5
            ? $" às {d.Substring(prefixo.Length, 5)}"
            : "";

    private static string Antes(string d, string marca)
    {
        var i = d.IndexOf(marca, StringComparison.Ordinal);
        return i < 0 ? d : d[..i];
    }

    private static string Depois(string d, string marca)
    {
        var i = d.IndexOf(marca, StringComparison.Ordinal);
        return i < 0 ? d : d[(i + marca.Length)..];
    }
}
