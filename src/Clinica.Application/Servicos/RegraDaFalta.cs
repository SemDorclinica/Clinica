using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Quando um horário pode virar FALTA (homologação da Recepção, 11/12/2026: R1-B1, R4-A3,
/// R15-B1 e R20-B2). A regra mora AQUI, e não só no menu, porque são várias portas — o "⋯"
/// da lista do dia, a janela do horário, o "Só … veio" do casal e a Conciliação — e uma aba
/// aberta desde cedo mostra o horário como estava, não como está.
///
/// Falta é de quem NÃO VEIO, num horário que JÁ ACONTECEU e ainda está MARCADO:
/// <list type="bullet">
/// <item>cancelado, falta, atendido ou substituído não viram falta (a outra aba já decidiu — R20-B2);</item>
/// <item>quem já chegou está no local: falta apagaria a chegada e culparia o paciente (R1-B1, R4-A3);</item>
/// <item>horário de um dia que ainda não chegou não aconteceu: cancela-se ou remarca-se (R15-B1).</item>
/// </list>
/// O mesmo dia antes da hora continua possível (o paciente avisou que não vem): a tela pergunta.
/// </summary>
public static class RegraDaFalta
{
    /// <summary>Por que este horário NÃO pode virar falta agora; nulo quando pode.</summary>
    public static string? Recusa(Agendamento ag, DateTime agora)
    {
        if (ag.Status != StatusAgendamento.Agendado)
            return $"Este horário já está como \"{Rotulo(ag.Status)}\" — alguém mudou em outra tela. "
                   + "Atualize a agenda antes de marcar a falta.";
        if (ag.ChegadaEm is { } chegou)
            return $"{PrimeiroNome(ag)} está no local (chegou às {chegou:HH\\:mm}): não é falta. "
                   + "Se foi embora sem ser atendido, cancele o horário com o motivo.";
        if (DateOnly.FromDateTime(ag.DataHora) > DateOnly.FromDateTime(agora))
            return $"O horário é de {ag.DataHora:dd/MM} e ainda não aconteceu: falta só no dia. "
                   + "Para liberar a vaga, cancele ou remarque.";
        return null;
    }

    /// <summary>
    /// A pergunta do "Marcar falta" (R4-A2: um clique marcava, sem confirmar, até horário que ainda
    /// não tinha começado). Antes da hora, a pergunta diz isso com todas as letras.
    /// </summary>
    public static string Pergunta(string paciente, string horario, DateTime dataHora, DateTime agora)
        => dataHora > agora
            ? $"O horário de {paciente} ({horario}) ainda NÃO COMEÇOU — começa às {dataHora:HH\\:mm}. "
              + "Marcar falta mesmo assim? Se o paciente avisou que não vem, o certo costuma ser cancelar o horário."
            : $"Marcar falta de {paciente} ({horario})? A falta fica no histórico do paciente.";

    /// <summary>
    /// O complemento da pergunta de CANCELAR quando a pessoa já chegou (R17-A2): cancelar quem está
    /// sentado na recepção é raro o bastante para a pergunta dizer isso. Em atendimento, a frase
    /// diz "em atendimento" (2ª rodada): "no local" contradizia a recusa que vinha depois.
    /// </summary>
    public static string AvisoNoLocal(string paciente, bool emAtendimento = false)
        => emAtendimento
            ? $" Atenção: {paciente} está em atendimento (já entrou na sala)."
            : $" Atenção: {paciente} está no local (já chegou).";

    private static string PrimeiroNome(Agendamento ag)
        => ag.Paciente?.Nome?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "O paciente";

    private static string Rotulo(StatusAgendamento s) => s switch
    {
        StatusAgendamento.Cancelado => "Cancelado",
        StatusAgendamento.Faltou => "Faltou",
        StatusAgendamento.Realizado => "Atendido",
        StatusAgendamento.Substituido => "Substituído",
        _ => s.ToString()
    };
}

/// <summary>
/// Como o horário estava quando o formulário ABRIU (homologação, dez/2026, R20-B1): o Remarcar
/// confere na gravação, e a aba esquecida aberta não grava por cima do que outra tela já decidiu.
/// </summary>
public sealed record EstadoDoHorario(StatusAgendamento Status, DateTime DataHora)
{
    public static EstadoDoHorario De(Agendamento ag) => new(ag.Status, ag.DataHora);

    /// <summary>Nulo quando o horário continua como estava; senão, a frase da recusa.</summary>
    public string? Recusa(Agendamento atual)
    {
        if (atual.Status != Status)
            return $"Este horário mudou em outra tela desde que você abriu o formulário (agora está "
                   + $"\"{RotuloDoStatus(atual.Status)}\"). Feche e abra o horário de novo — nada foi gravado.";
        if (atual.DataHora != DataHora)
            return $"Este horário foi remarcado em outra tela para {atual.DataHora:dd/MM HH\\:mm} desde que você abriu "
                   + "o formulário. Feche e abra o horário de novo — nada foi gravado.";
        return null;
    }

    private static string RotuloDoStatus(StatusAgendamento s) => s switch
    {
        StatusAgendamento.Agendado => "Marcado",
        StatusAgendamento.Cancelado => "Cancelado",
        StatusAgendamento.Faltou => "Faltou",
        StatusAgendamento.Realizado => "Atendido",
        StatusAgendamento.Substituido => "Substituído",
        _ => s.ToString()
    };
}

/// <summary>
/// Os limites de bom senso da MARCAÇÃO (homologação, dez/2026): um zero a mais na duração
/// (R1-A7, R2-A3, R8-A1: "9999" ocupava o resto do dia) e o ano digitado errado (R2-A1, R31-A1:
/// 2020, 2099) passavam calados. Valem para toda porta que grava um horário.
/// </summary>
public static class LimitesDaMarcacao
{
    /// <summary>Oito horas: mais que isso não é um horário, é um dia inteiro (fecha-se a agenda).</summary>
    public const int DuracaoMaximaMinutos = 480;

    /// <summary>Quantos anos à frente a agenda aceita.</summary>
    public const int AnosAFrente = 2;

    public static string? RecusaDaDuracao(int? duracaoMinutos) => duracaoMinutos switch
    {
        null => null,
        <= 0 => "A duração do horário precisa ser maior que zero.",
        > DuracaoMaximaMinutos => $"A duração de {duracaoMinutos} minutos passa de 8 horas. Confira o número "
                                  + $"(o máximo é {DuracaoMaximaMinutos}); para o dia inteiro, use \"Fechar agenda\".",
        _ => null
    };

    public static string? RecusaDaData(DateTime dataHora, DateTime agora)
    {
        if (dataHora.Year < agora.Year - 1)
            return $"Confira o ano: {dataHora:dd/MM/yyyy} é muito antigo para marcar um horário.";
        if (dataHora > agora.AddYears(AnosAFrente))
            return $"Confira o ano: {dataHora:dd/MM/yyyy} está a mais de {AnosAFrente} anos daqui. "
                   + "A agenda aceita marcar até " + agora.AddYears(AnosAFrente).ToString("dd/MM/yyyy") + ".";
        return null;
    }

    /// <summary>A pergunta da tela quando a data escolhida já passou (R1-A6, R2-A1, R31-A1).</summary>
    /// <param name="remarcar">D62 (homologação 19/12/2026): no Remarcar a pergunta falava em "Marcar mesmo assim".</param>
    public static string? PerguntaDataPassada(DateTime dataHora, DateTime agora, bool remarcar = false)
        => dataHora.Date < agora.Date
            ? $"A data {dataHora:dd/MM/yyyy} já passou. {(remarcar ? "Remarcar mesmo assim para" : "Marcar mesmo assim num")} dia passado? "
              + "(Use só para registrar um atendimento que já aconteceu.)"
            : null;

    /// <summary>O botão que aceita o dia passado, com o verbo da pergunta (D62).</summary>
    public static string RotuloDataPassada(bool remarcar) => remarcar ? "Remarcar mesmo assim" : "Marcar mesmo assim";
}

/// <summary>
/// O paciente que JÁ ESTÁ NA CLÍNICA (homologação de 11/12/2026: R8-B2, R9-A8, R6-A10, R8-A1).
/// Remarcar para outro dia apaga a chegada, a chamada e a entrada na sala — e o que a enfermagem
/// ou o médico estão registrando naquele instante vai parar na sessão de outro dia, sem aviso a
/// ninguém. Cancelar quem está na sala tira a sessão do médico no meio da evolução.
///
/// Só vale para o horário de HOJE com o carimbo de hoje: um horário de dias atrás com a chegada esquecida é a
/// conciliação, e continua remarcável. Para quem chegou por engano, a saída é o
/// "Desfazer a chegada" (o <c>VoltarEtapaAsync</c>, com trilha) — e aí remarcar volta a valer.
/// </summary>
public static class RegraDoNoLocal
{
    public const string RotuloDesfazerChegada = "Desfazer a chegada";

    /// <summary>Remarcar para OUTRO DIA quem está no local ou em atendimento hoje: recusa.</summary>
    public static string? RecusaAoMudarDia(Agendamento ag, DateTime novaData, DateTime agora)
    {
        if (ag.Status != StatusAgendamento.Agendado || novaData.Date == ag.DataHora.Date
            || ag.DataHora.Date != agora.Date) return null;
        if (EmAtendimentoHoje(ag, agora) is { } entrou)
            return $"{Nome(ag)} está em atendimento agora (entrou na sala às {entrou:HH\\:mm}): o horário não pode ir "
                 + "para outro dia, senão o que o profissional registra vai para a sessão errada. "
                 + "Espere o atendimento terminar e então remarque.";
        if (ag.ChegadaEm is { } chegou && chegou.Date == agora.Date)
            return $"{Nome(ag)} está no local (chegou às {chegou:HH\\:mm}): remarcar para outro dia apagaria a chegada "
                 + "e o que a enfermagem estiver registrando iria para a sessão do outro dia. "
                 + $"Se a chegada foi marcada por engano, use \"{RotuloDesfazerChegada}\" e depois remarque.";
        return null;
    }

    /// <summary>Cancelar quem está NA SALA hoje: recusa (a falta já recusa quem chegou — <see cref="RegraDaFalta"/>).</summary>
    public static string? RecusaAoEncerrar(Agendamento ag, DateTime agora)
        => ag.Status == StatusAgendamento.Agendado && ag.DataHora.Date == agora.Date && EmAtendimentoHoje(ag, agora) is { } entrou
            ? $"{Nome(ag)} está em atendimento agora (entrou na sala às {entrou:HH\\:mm}): não dá para cancelar "
              + "no meio do atendimento. Espere o profissional encerrar."
            : null;

    /// <summary>
    /// O aviso que vai na PERGUNTA do cancelamento quando a sessão já tem registro clínico
    /// (R6-A10, R8-A1): a recepção decide sabendo. Nulo quando não há nada.
    /// </summary>
    public static string? AvisoDeRegistros(bool enfermagem, bool evolucaoEmEscrita)
        => (enfermagem, evolucaoEmEscrita) switch
        {
            (true, true) => " Atenção: esta sessão já tem registro de enfermagem e uma evolução sendo escrita.",
            (true, false) => " Atenção: esta sessão já tem registro de enfermagem.",
            (false, true) => " Atenção: o profissional está escrevendo a evolução desta sessão.",
            _ => null
        };

    private static DateTime? EmAtendimentoHoje(Agendamento ag, DateTime agora)
        => ag.InicioAtendimentoEm is { } entrou && ag.FimAtendimentoEm is null && entrou.Date == agora.Date ? entrou : null;

    private static string Nome(Agendamento ag) => ag.Paciente?.Nome?.Trim() is { Length: > 0 } n ? n : "O paciente";
}
