using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A TRAVA DO REPASSE pelo desfecho dos horários (dez/2026, pedido do dono: "nenhum horário sem desfecho,
/// porque isso atrapalha a guia, a baixa e o repasse"). O fechamento do repasse de um profissional é
/// recusado enquanto houver horário dele, na competência, ainda "Agendado" depois do dia. O Gerente pode
/// liberar com justificativa, que vai para a auditoria no mesmo SaveChanges do fechamento.
/// A regra mora em <c>FechamentoRepasseService.FecharAsync</c>; aqui só as frases e o período.
/// </summary>
public static class TravaDoRepasse
{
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

    /// <summary>A recusa — diz quantos, de quem, e onde se resolve.</summary>
    public static string Recusa(string profissional, int quantos, DateOnly competencia)
        => $"{profissional} tem {Quantos(quantos)} sem desfecho em {competencia:MM/yyyy}. "
           + "Dê o desfecho (veio, faltou, remarcou ou cancelou) na conferência da agenda antes de fechar o repasse, "
           + "ou peça ao Gerente para liberar com justificativa.";

    /// <summary>O aviso do formulário de fechamento.</summary>
    public static string Aviso(int quantos)
        => $"{char.ToUpper(Quantos(quantos)[0])}{Quantos(quantos)[1..]} deste profissional na competência {(quantos == 1 ? "está" : "estão")} sem desfecho. "
           + "O repasse só fecha depois do desfecho de cada um, ou com a liberação do Gerente.";

    /// <summary>O link do aviso do fechamento, que abre a conferência só deste profissional.</summary>
    public static string VerOsHorarios(int quantos) => quantos == 1 ? "Ver o horário" : $"Ver os {quantos} horários";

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
