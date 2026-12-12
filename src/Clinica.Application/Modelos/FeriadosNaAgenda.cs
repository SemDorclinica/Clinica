using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// R6-D4 (homologação R2): a Grade e o Marcar AVISAM quando o dia é feriado nacional (fixo ou a
/// Paixão de Cristo, calculada pela Páscoa) ou ponto facultativo nacional de data móvel (Carnaval e
/// Corpus Christi). Só avisa — não recusa: a clínica pode atender no feriado, e quem decide fechar
/// usa "Fechar a agenda". A lista de feriados é a do <see cref="FeriadosNacionais"/> (a mesma da janela
/// de envio TISS); os pontos facultativos ficam AQUI porque o prazo TISS não os conta.
/// Feriados estaduais e municipais não entram (o sistema não sabe a cidade da clínica).
/// </summary>
public static class FeriadosNaAgenda
{
    /// <summary>O complemento das duas frases: avisar, não bloquear, e dizer onde se fecha.</summary>
    public const string NaoFecha =
        "A agenda não fecha sozinha e a marcação continua permitida: se a clínica não abre, feche a agenda em Profissionais e salas › Agenda fechada.";

    /// <summary>O ponto facultativo nacional de data móvel do dia, ou nulo.</summary>
    public static string? PontoFacultativo(DateOnly dia)
    {
        var pascoa = FeriadosNacionais.Pascoa(dia.Year);
        if (dia == pascoa.AddDays(-48) || dia == pascoa.AddDays(-47)) return "Carnaval";
        if (dia == pascoa.AddDays(60)) return "Corpus Christi";
        return null;
    }

    /// <summary>"25/12/2026 é feriado nacional (Natal)." — ou nulo quando é dia comum.</summary>
    public static string? Descricao(DateOnly dia)
    {
        if (FeriadosNacionais.Nome(dia) is { } feriado) return $"{dia:dd/MM/yyyy} é feriado nacional ({feriado}).";
        if (PontoFacultativo(dia) is { } ponto) return $"{dia:dd/MM/yyyy} é ponto facultativo nacional ({ponto}).";
        return null;
    }

    /// <summary>A frase do aviso para UM dia (o Marcar), ou nulo quando é dia comum.</summary>
    public static string? Aviso(DateOnly dia) => Descricao(dia) is { } d ? $"{d} {NaoFecha}" : null;

    /// <summary>O aviso para os dias à vista na grade (um dia ou a semana); nulo se nenhum é feriado.</summary>
    public static string? AvisoDoPeriodo(IEnumerable<DateOnly> dias)
    {
        var frases = dias.Select(Descricao).OfType<string>().ToList();
        return frases.Count == 0 ? null : $"{string.Join(" ", frases)} {NaoFecha}";
    }

    /// <summary>O aviso da grade: o dia, ou a semana inteira (segunda a domingo) no modo semana.</summary>
    public static string? AvisoDaGrade(DateOnly dia, bool modoSemana)
    {
        var (inicio, fim) = GradeDaAgendaNaTela.Periodo(dia, modoSemana);
        return AvisoDoPeriodo(Enumerable.Range(0, fim.DayNumber - inicio.DayNumber + 1).Select(inicio.AddDays));
    }
}
