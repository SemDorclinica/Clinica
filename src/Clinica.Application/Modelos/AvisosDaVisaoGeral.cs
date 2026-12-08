using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// Os avisos de UMA linha da lista de horários da Visão geral (dez/2026, o dono: "Preciso que
/// apareça!"): os mesmos que a Agenda do dia mostra por linha — o VENCIDO (guia e consulta, em
/// neon) e o selo do CASAL. Nada aqui é regra nova: o vencido é o de <see cref="AvisosDeVencido"/>
/// e o casal é o de <see cref="CasalNaAgenda"/>.
/// </summary>
public sealed record AvisosDaLinhaOcupacao(IReadOnlyList<SeloDeVencido> SelosDeVencido, string? SeloDoCasal, string? DicaDoCasal)
{
    public static readonly AvisosDaLinhaOcupacao Nenhum = new([], null, null);

    /// <summary>Guia OU consulta já vencida — a linha inteira em neon (a classe <c>vencida</c>), como na Agenda do dia.</summary>
    public bool Vencido => SelosDeVencido.Any(s => s.Vencido);
}

/// <summary>
/// Monta os avisos por linha da Visão geral. A linha CANCELADA ou FALTA (apagada) não recebe
/// vencido, pela mesma regra da Agenda do dia: a guia só acende em horário vivo
/// (<see cref="AvisosDeVencido.HorarioRecebeAvisoDeGuia"/>) e a consulta só em horário em aberto
/// (<c>ConsultaService.HorarioCobraRenovacao</c>). O selo do casal fica também nela — é a
/// classificação do horário, como na Agenda do dia.
/// </summary>
public static class AvisosDaVisaoGeral
{
    /// <param name="horarios">Os horários da lista, com o paciente (o nome do outro do casal sai daqui).</param>
    /// <param name="vencidos">Os vencidos lidos sobre esses horários (<c>LeituraDeVencidos</c>).</param>
    public static IReadOnlyDictionary<int, AvisosDaLinhaOcupacao> PorHorario(
        IReadOnlyCollection<Agendamento> horarios, VencidosDosHorarios vencidos)
    {
        var porHorario = new Dictionary<int, AvisosDaLinhaOcupacao>();
        foreach (var a in horarios)
        {
            var selos = AvisosDeVencido.Selos(vencidos.Do(a.Id), vencidos.PrazoGuiaDias);
            var casal = CasalNaAgenda.Selo(a, horarios);
            if (selos.Count == 0 && casal is null) continue;
            porHorario[a.Id] = new AvisosDaLinhaOcupacao(selos, casal, CasalNaAgenda.DicaDoSelo(a, horarios));
        }
        return porHorario;
    }

    public static AvisosDaLinhaOcupacao Da(IReadOnlyDictionary<int, AvisosDaLinhaOcupacao> avisos, int agendamentoId)
        => avisos.TryGetValue(agendamentoId, out var a) ? a : AvisosDaLinhaOcupacao.Nenhum;

    /// <summary>
    /// Os vencidos de só alguns horários — a faixa do topo conta o DIA, e a lista do período lê
    /// mais horários na MESMA leitura (uma ida às guias, não duas).
    /// </summary>
    public static VencidosDosHorarios Recorte(VencidosDosHorarios vencidos, IEnumerable<int> agendamentoIds)
    {
        var ids = agendamentoIds.ToHashSet();
        return vencidos with { PorHorario = vencidos.PorHorario.Where(p => ids.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value) };
    }
}
