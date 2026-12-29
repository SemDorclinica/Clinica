using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>Uma hora oferecida no passo "Quando e com quem" — ocupada aparece tracejada.</summary>
public sealed record PilulaDeHorario(TimeOnly Hora, bool Ocupada)
{
    public string Rotulo => Hora.ToString("HH:mm");
    public string Dica => Ocupada
        ? $"{Rotulo} já tem paciente com este profissional — dá para marcar assim mesmo (a agenda avisa, não impede)"
        : $"{Rotulo} livre";

    /// <summary>
    /// O nome que o leitor de tela lê (D42, homologação 19/12/2026): o "ocupado" era só o tracejado,
    /// e quem não enxerga a borda ouvia "10:00" na hora que já tem paciente.
    /// </summary>
    public string NomeAcessivel => Ocupada ? $"{Rotulo}, ocupado" : Rotulo;
}

/// <summary>
/// As horas do dia de UM profissional como pílulas (out/2026, mockup aprovado "6 · Marcar").
/// Pura, pela regra da casa.
///
/// - **A jornada declarada manda**; sem ela, o horário padrão da clínica (<see cref="HorarioEfetivo"/>,
///   7h–20h de segunda a sábado — o mesmo da Grade e da Visão geral desde dez/2026): a pílula
///   é atalho para a hora, e o campo "Outro horário" continua aceitando qualquer uma.
/// - **O passo é a duração da sessão** (a do campo, senão a do profissional, senão a da
///   casa) — é o que faz "14:30" e "15:20" serem as horas que de fato cabem.
/// - **Ocupada não some: fica tracejada e clicável** — a agenda avisa e não impede
///   (set/2026); sumir com ela esconderia que há alguém ali.
/// - **Hoje começa agora**: hora que já passou não é oferecida.
/// </summary>
public static class PilulasDeHorario
{
    public static readonly TimeOnly AberturaPresumida = HorarioEfetivo.Abertura;
    public static readonly TimeOnly FechamentoPresumido = HorarioEfetivo.Fechamento;

    public static IReadOnlyList<PilulaDeHorario> Montar(
        Profissional profissional,
        DateOnly dia,
        IEnumerable<(DateTime Inicio, DateTime Fim)> ocupados,
        int? duracaoMinutos,
        DateTime agora)
    {
        var passo = duracaoMinutos is > 0 ? duracaoMinutos.Value
            : profissional.DuracaoPadraoMinutos is > 0 ? profissional.DuracaoPadraoMinutos.Value
            : Agendamento.DuracaoPadraoMinutos;
        if (dia < DateOnly.FromDateTime(agora)) return [];
        var lista = ocupados.ToList();
        var pilulas = new List<PilulaDeHorario>();
        foreach (var faixa in BuscaDeVagas.FaixasDoDia(profissional, dia.DayOfWeek, AberturaPresumida, FechamentoPresumido))
        for (var t = dia.ToDateTime(faixa.Inicio); t.AddMinutes(passo) <= dia.ToDateTime(faixa.Fim); t = t.AddMinutes(passo))
        {
            if (t < agora) continue;
            var fim = t.AddMinutes(passo);
            pilulas.Add(new PilulaDeHorario(TimeOnly.FromDateTime(t), lista.Any(o => o.Inicio < fim && o.Fim > t)));
        }
        return pilulas;
    }
}
