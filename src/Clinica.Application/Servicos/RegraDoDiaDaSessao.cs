using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Sessão de um dia que AINDA NÃO CHEGOU não se conclui nem ganha evolução (homologação do PR 108,
/// 19/12/2026, D132): pela Semana do Minha agenda, o profissional abriu a sessão de 22/12 às 06:32
/// de 19/12, e o "Salvar e concluir sessão" gravou no prontuário uma evolução de 22/12 e marcou a
/// sessão como Realizada, com presença e guias, três dias antes. A regra mora AQUI, e não na tela,
/// porque são várias portas — a folha do Consultório e do portal, o tablet, a conclusão do gerente e
/// a rotina do rascunho vencido — como a hora futura da enfermagem
/// (<see cref="EvolucaoEnfermagemService"/>).
///
/// Vale por DIA, não por hora: a sessão de hoje conclui antes da hora marcada (o atendimento das
/// 15:00 que começou às 14:50), e a de dia passado conclui a qualquer momento (a pendência).
/// </summary>
public static class RegraDoDiaDaSessao
{
    /// <summary>
    /// O "agora" da regra: o mais adiantado entre o relógio da máquina e a hora da clínica. Na clínica
    /// os dois são o mesmo; numa máquina em UTC (o CI, um servidor sem fuso), a máquina está até 3 h à
    /// frente, e o horário marcado pelo relógio dela não pode parecer "de amanhã" depois das 21:00.
    /// </summary>
    public static DateTime Agora()
    {
        var maquina = DateTime.Now;
        var clinica = HoraDaClinica.Agora();
        return maquina > clinica ? maquina : clinica;
    }

    /// <summary>O dia da sessão é depois de hoje.</summary>
    public static bool AindaNaoChegou(DateTime dataHoraDaSessao, DateTime agora)
        => dataHoraDaSessao.Date > agora.Date;

    /// <summary>A pílula do horário de outro dia: o dia e a hora, já que o "Horário de 15:00" de hoje não diz qual.</summary>
    public static string Rotulo(DateTime dataHoraDaSessao) => $"Sessão de {dataHoraDaSessao:dd/MM/yyyy} às {dataHoraDaSessao:HH\\:mm}";

    /// <summary>Por que este horário NÃO pode ser concluído agora; nulo quando pode.</summary>
    public static string? RecusaAoConcluir(Agendamento ag, DateTime agora)
        => AindaNaoChegou(ag.DataHora, agora)
            ? $"A {Minuscula(Rotulo(ag.DataHora))} ainda não aconteceu: ela só se conclui no dia, depois do atendimento. "
              + "Nada foi concluído nem registrado."
            : null;

    /// <summary>
    /// Por que esta evolução NÃO pode ser gravada; nulo quando pode. O prontuário registra o que já
    /// aconteceu: nem a data da evolução nem o horário a que ela se prende podem ser de um dia que não chegou.
    /// </summary>
    public static string? RecusaDaEvolucao(DateOnly dataDaEvolucao, DateTime? horarioVinculado, DateTime agora)
    {
        if (horarioVinculado is { } horario && AindaNaoChegou(horario, agora))
            return $"Esta é a {Minuscula(Rotulo(horario))}, e o dia ainda não chegou: a evolução e a conclusão "
                   + "ficam para o dia da sessão. O que você escreveu continua na tela.";
        if (dataDaEvolucao > DateOnly.FromDateTime(agora))
            return $"A data da sessão ({dataDaEvolucao:dd/MM/yyyy}) ainda não chegou: o prontuário só registra o que "
                   + "já aconteceu. Confira a data da sessão.";
        return null;
    }

    /// <summary>
    /// QUANDO a sessão aconteceu, para o <c>Atendimento.RealizadoEm</c> (dez/2026, evolução pendente). No dia
    /// da sessão é o agora, como sempre foi. Concluída num dia POSTERIOR (o médico evoluiu no dia seguinte, a
    /// conclusão automática por prazo virou a meia-noite), o carimbo é do dia do horário: o último fato da fila
    /// que caiu nele (fim, entrada na sala, chegada) ou, sem nenhum, a hora marcada. Sem isso o atendimento de
    /// 31/12 concluído em 01/01 ancorava no mês seguinte quem lê o RealizadoEm (retenção, comissão de recuperação).
    /// O mês do valor já vem do <c>Atendimento.Data</c>, que nasce do dia do horário.
    /// </summary>
    public static DateTime MomentoDoRealizado(Agendamento ag, DateTime agora)
    {
        var dia = ag.DataHora.Date;
        if (agora.Date <= dia) return agora;
        DateTime? NoDia(DateTime? carimbo) => carimbo is { } c && c.Date == dia ? c : null;
        return NoDia(ag.FimAtendimentoEm) ?? NoDia(ag.InicioAtendimentoEm) ?? NoDia(ag.ChegadaEm) ?? ag.DataHora;
    }

    /// <summary>
    /// QUANDO o atendimento terminou, para o <c>Agendamento.FimAtendimentoEm</c> gravado na conclusão (D189,
    /// homologação do PR 112). No dia da sessão é o agora, como sempre foi. Concluída num dia POSTERIOR (o
    /// paciente entrou na sala ontem e ninguém encerrou), o fim é o início no dia do horário mais a duração do
    /// horário: sem isso a sessão de 19/12 10:35 concluída em 21/12 09:30 durava 47 h. Sem entrada na sala
    /// naquele dia, conta da hora marcada; o fim nunca passa do dia do horário.
    /// </summary>
    public static DateTime MomentoDoFim(Agendamento ag, DateTime agora)
    {
        var dia = ag.DataHora.Date;
        if (agora.Date <= dia) return agora;
        var inicio = ag.InicioAtendimentoEm is { } i && i.Date == dia ? i : ag.DataHora;
        var fim = inicio.AddMinutes(ag.DuracaoEfetiva);
        return fim.Date == dia ? fim : dia.AddDays(1).AddMinutes(-1);
    }

    private static string Minuscula(string frase) => char.ToLowerInvariant(frase[0]) + frase[1..];
}
