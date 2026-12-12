using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// O HORÁRIO DE ATENDIMENTO que vale, numa regra só (dez/2026, homologação R9-A2). Antes, três
/// telas respondiam três coisas para o mesmo profissional sem horário cadastrado: a Visão geral
/// dizia "Ninguém tem horário de atendimento cadastrado" (e não media nada), o mapa Por tipo
/// presumia 07–20 de segunda a sábado e dava "8% · 288 livres de 312", e a Grade oferecia
/// "Disponível" das 07 às 20.
///
/// A regra, para TODAS as telas da agenda (Visão geral, Por tipo, Grade, busca de vagas e as
/// pílulas do Marcar):
/// <list type="number">
/// <item>vale o horário CADASTRADO em Profissionais e salas › Horário de atendimento;</item>
/// <item>quem não cadastrou nada atende no HORÁRIO PADRÃO DA CLÍNICA: segunda a sábado, das
/// <see cref="Agendamento.AberturaPadraoGrade"/> às <see cref="Agendamento.FechamentoPadraoGrade"/>
/// (a mesma janela da grade) — e a tela DIZ que é o padrão, para a recepção cadastrar o de
/// verdade.</item>
/// </list>
/// A Proteção da agenda (recusar fora do horário) continua valendo só para horário CADASTRADO:
/// o padrão serve para medir e oferecer vaga, nunca para recusar marcação.
/// </summary>
public static class HorarioEfetivo
{
    public static TimeOnly Abertura => Agendamento.AberturaPadraoGrade;
    public static TimeOnly Fechamento => Agendamento.FechamentoPadraoGrade;

    /// <summary>"segunda a sábado, 07:00–20:00".</summary>
    public static string DescricaoDoPadrao => $"segunda a sábado, {Abertura:HH\\:mm}–{Fechamento:HH\\:mm}";

    /// <summary>A frase única de quem está no padrão — a mesma nas três telas e no editor.</summary>
    public static string FraseDoPadrao => $"Sem horário cadastrado: vale o horário padrão da clínica ({DescricaoDoPadrao}).";

    /// <summary>Está no horário padrão da clínica (nada cadastrado)?</summary>
    public static bool NoPadrao(Profissional p) => !p.JornadaDeclarada;

    /// <summary>As faixas do dia: as cadastradas; sem cadastro, as do padrão (domingo fechado).</summary>
    public static IReadOnlyList<FaixaDeAtendimento> FaixasDoDia(Profissional p, DayOfWeek dia)
        => BuscaDeVagas.FaixasDoDia(p, dia, Abertura, Fechamento);

    /// <summary>O horário dele em uma linha: o cadastrado, ou "horário padrão da clínica (…)".</summary>
    public static string Descricao(Profissional p)
        => p.DescricaoJornada ?? $"horário padrão da clínica ({DescricaoDoPadrao})";
}
