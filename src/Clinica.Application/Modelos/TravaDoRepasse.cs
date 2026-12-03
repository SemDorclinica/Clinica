using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A TRAVA DO REPASSE pelo desfecho dos horários (dez/2026, pedido do dono: "nenhum horário sem desfecho,
/// porque isso atrapalha a guia, a baixa e o repasse"). O fechamento do repasse de um profissional é
/// recusado enquanto houver horário dele ainda "Agendado" depois do dia. O Gerente pode
/// liberar com justificativa, que vai para a auditoria no mesmo SaveChanges do fechamento.
/// A regra mora em <c>FechamentoRepasseService.FecharAsync</c>; aqui só as frases e o período.
/// <para>
/// ⚠️ O PERÍODO ACOMPANHA O QUE SE PAGA (dez/2026): o fechamento leva os recebimentos até o fim da
/// competência, MESES ANTERIORES INCLUSIVE — então a trava começa no atendimento mais antigo que este
/// fechamento paga, e não no dia 1º da competência. Olhando só a competência, bastava escolher um mês
/// adiante (ou fechar no dia 2) para pagar o mês anterior sem ninguém conferir os horários dele.
/// Pela mesma razão, competência que ainda não começou não se fecha.
/// </para>
/// </summary>
public static class TravaDoRepasse
{
    /// <summary>
    /// De quando a trava olha: o dia 1º da competência ou o atendimento mais antigo que o fechamento
    /// vai pagar, o que vier ANTES.
    /// </summary>
    public static DateOnly Desde(DateOnly inicioDaCompetencia, IEnumerable<DateOnly> atendimentosPagos)
    {
        var desde = inicioDaCompetencia;
        foreach (var dia in atendimentosPagos)
            if (dia < desde) desde = dia;
        return desde;
    }

    /// <summary>Quantos horários sem desfecho o profissional tem de <paramref name="desde"/> em diante.</summary>
    public static int Contar(IEnumerable<HorarioSemDesfecho> horarios, int profissionalId, DateOnly desde)
    {
        var de = desde.ToDateTime(TimeOnly.MinValue);
        return horarios.Count(h => h.ProfissionalId == profissionalId && h.DataHora >= de);
    }

    /// <summary>Competência que ainda não começou não se fecha: a trava não teria um dia sequer para olhar.</summary>
    public static bool CompetenciaFutura(DateOnly inicioDaCompetencia, DateTime agora)
        => inicioDaCompetencia > DateOnly.FromDateTime(agora);

    /// <summary>A recusa da competência futura.</summary>
    public static string RecusaDeCompetenciaFutura(DateOnly inicioDaCompetencia)
        => $"A competência {inicioDaCompetencia:MM/yyyy} ainda não começou. Feche o repasse pela competência em que o convênio pagou.";

    /// <summary>Menor justificativa aceita: "ok" não explica nada para quem ler a trilha depois.</summary>
    public const int MinimoDaJustificativa = 10;

    /// <summary>Teto da justificativa (cabe na linha da auditoria com folga).</summary>
    public const int MaximoDaJustificativa = 500;

    /// <summary>
    /// O período que a trava olha: a competência inteira, mas só até ONTEM — o horário de hoje ainda
    /// pode acontecer, e não trava nada. Fim exclusivo.
    /// </summary>
    public static (DateTime Inicio, DateTime Fim) Periodo(DateOnly inicio, DateOnly fim, DateTime agora)
    {
        var de = inicio.ToDateTime(TimeOnly.MinValue);
        var ate = fim.AddDays(1).ToDateTime(TimeOnly.MinValue);
        if (ate > agora.Date) ate = agora.Date;
        return (de, ate < de ? de : ate);
    }

    /// <summary>Quem pode liberar: o perfil Gerente (como as outras liberações da gestão).</summary>
    public static bool PodeLiberar(SessaoUsuario sessao) => sessao.Perfil == PerfilAcesso.Gerente;

    /// <summary>A recusa — diz quantos, de quem, desde quando, e onde se resolve.</summary>
    public static string Recusa(string profissional, int quantos, DateOnly competencia, DateOnly? desde = null)
        => $"{profissional} tem {Quantos(quantos)} sem desfecho {Onde(competencia, desde)}. "
           + "Dê o desfecho (veio, faltou, remarcou ou cancelou) na conferência da agenda antes de fechar o repasse, "
           + "ou peça ao Gerente para liberar com justificativa.";

    /// <summary>
    /// "em 09/2026" quando a trava olha só a competência; "desde 08/2026" quando o fechamento também paga
    /// atendimento de mês anterior (e é lá que a pessoa vai achar o horário).
    /// </summary>
    private static string Onde(DateOnly competencia, DateOnly? desde)
        => desde is { } d && (d.Year, d.Month) != (competencia.Year, competencia.Month)
            ? $"desde {d:MM/yyyy} (este fechamento paga atendimentos desde então)"
            : $"em {competencia:MM/yyyy}";

    /// <summary>O aviso do formulário de fechamento.</summary>
    public static string Aviso(int quantos)
        => $"{char.ToUpper(Quantos(quantos)[0])}{Quantos(quantos)[1..]} deste profissional, no período que este fechamento paga, {(quantos == 1 ? "está" : "estão")} sem desfecho. "
           + "O repasse só fecha depois do desfecho de cada um, ou com a liberação do Gerente.";

    /// <summary>A parte da linha do profissional na lista ("3 horários sem desfecho").</summary>
    public static string Quantos(int quantos) => quantos == 1 ? "1 horário" : $"{quantos} horários";

    /// <summary>
    /// A ajuda sob o campo, contando enquanto a pessoa digita (QA do Design, dez/2026): o "Liberar e fechar" fica
    /// apagado até o mínimo, e o botão apagado explica o porquê (as duas barreiras).
    /// </summary>
    public static string ContadorDaJustificativa(string? justificativa)
        => $"Mínimo {MinimoDaJustificativa} letras · {Math.Min(justificativa?.Trim().Length ?? 0, MinimoDaJustificativa)}/{MinimoDaJustificativa}";

    /// <summary>Confere a justificativa da liberação; devolve o texto limpo ou recusa com a frase.</summary>
    public static string ValidarJustificativa(string? justificativa)
    {
        var texto = justificativa?.Trim() ?? "";
        if (texto.Length < MinimoDaJustificativa)
            throw new InvalidOperationException(
                $"Escreva a justificativa da liberação (pelo menos {MinimoDaJustificativa} letras): ela vai para a auditoria.");
        if (texto.Length > MaximoDaJustificativa)
            throw new InvalidOperationException($"A justificativa passa de {MaximoDaJustificativa} caracteres.");
        return texto;
    }
}

/// <summary>Um horário ainda "Agendado" depois do dia. Profissional 0 = horário sem profissional.</summary>
public sealed record HorarioSemDesfecho(int ProfissionalId, DateTime DataHora);
