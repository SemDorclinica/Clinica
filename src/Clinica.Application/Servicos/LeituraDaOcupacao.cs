namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela DIZ quando a ocupação passa de 100% (homologação dez/2026: "131% sem dizer por
/// quê"). O número continua o mesmo — minutos marcados ÷ jornada aberta —, e passar de 100% é
/// legítimo: duas salas atendendo ao mesmo tempo, ou um encaixe sobre um horário já ocupado,
/// somam minutos que a jornada de UMA agenda não tem. Esconder (cortar em 100%) mentiria sobre
/// a carga; mostrar sem explicar parece defeito. Um lugar só para a frase, as três telas
/// (Mesa da direção, Indicadores, Meus números) a leem daqui.
/// </summary>
public static class LeituraDaOcupacao
{
    /// <summary>A nota curta que vai sob o número, ou nulo quando não há o que explicar.</summary>
    public static string? NotaCurta(double? percentual) =>
        AcimaDoTeto(percentual) ? "acima de 100%: horários simultâneos" : null;

    /// <summary>A explicação inteira (dica do cartão), ou nulo quando não há o que explicar.</summary>
    public static string? Explicacao(double? percentual) =>
        AcimaDoTeto(percentual)
            ? "Passa de 100% quando há atendimentos ao mesmo tempo — salas em paralelo ou encaixes " +
              "sobre um horário já marcado — e os minutos marcados somam mais que a jornada aberta."
            : null;

    /// <summary>Arredondado como a tela mostra: 100,04% aparece "100%" e não pede explicação.</summary>
    public static bool AcimaDoTeto(double? percentual) =>
        percentual is { } p && Math.Round(p, 1) > 100;
}
