using System.Globalization;

namespace Clinica.Application.Modelos;

/// <summary>
/// Uma sessão realizada (horário com presença), já com o valor do ATENDIMENTO: o preço da tabela do
/// convênio na data dele, ou o que entrou no balcão do particular. <c>Valor</c> nulo é "a apurar" — sessão
/// sem preço não entra na média e nunca vira zero.
/// </summary>
public sealed record SessaoParaSaude(int PacienteId, string Nome, DateOnly Data, decimal? Valor);

/// <summary>Um paciente cuja última sessão já passou do prazo de retorno.</summary>
public sealed record PacienteSemRetorno(int PacienteId, string Nome, int Sessoes, DateOnly Ultima, int DiasSemSessao);

/// <summary>
/// A saúde dos pacientes da clínica (Gerente v2, Visão geral, parcela 1 da etapa B): retenção, abandono,
/// ticket médio por atendimento e LTV por paciente. Tudo sai do atendimento realizado e do preço da tabela.
/// </summary>
public sealed record SaudeDosPacientesDoPeriodo(
    DateOnly Hoje,
    int DiasDeCorte,
    DateOnly Mes,
    int BaseRetencao,
    int Retornaram,
    double? TaxaRetencao,
    int SemRetorno,
    IReadOnlyList<PacienteSemRetorno> MaisRecentesSemRetorno,
    int AtendimentosNoMes,
    int AtendimentosComValorNoMes,
    decimal ReceitaNoMes,
    decimal? TicketMedio,
    int PacientesNoHistorico,
    decimal ReceitaNoHistorico,
    decimal? LtvMedio)
{
    /// <summary>Atendimentos do mês (até hoje) com guia em não conformidade: o valor deles conta, e a tela avisa à parte.</summary>
    public int AtendimentosComGuiaEmNaoConformidadeNoMes { get; init; }
}

/// <summary>
/// A conta da saúde dos pacientes, PURA (o serviço só lê o banco e chama <see cref="Montar"/>). Três
/// honestidades ficam escritas aqui e na tela:
/// - RETENÇÃO é de quem tratava: a base são os pacientes com sessão no período ANTERIOR ao de corte
///   (entre 2× e 1× o prazo) e o retorno é ter sessão desde o corte até hoje. Sem base, é "—", nunca zero.
/// - ABANDONO é "sem sessão há mais do que o prazo". Quem já tem horário marcado depois de hoje não entra,
///   porque o horário é a prova de que ele não sumiu.
/// - LTV é a receita OBSERVADA nos últimos 24 meses dividida pelos pacientes atendidos nesse período. Não é
///   projeção: quem começou há um mês ainda não tem LTV, e a tela diz isso.
/// </summary>
public static class SaudeDosPacientesNaTela
{
    /// <summary>Janela de histórico do LTV e do abandono (meses).</summary>
    public const int MesesDeHistorico = 24;

    /// <summary>Quantos pacientes a lista de "sem retorno" mostra (os que saíram há menos tempo, primeiro).</summary>
    public const int TamanhoDaLista = 10;

    /// <summary>Os prazos que a tela oferece. O padrão é 60 dias: duas sessões semanais de acupuntura dão folga de sobra.</summary>
    public static readonly int[] PrazosDisponiveis = [30, 60, 90, 180];
    public const int PrazoPadrao = 60;

    private static readonly CultureInfo PtBr = new("pt-BR");

    public static SaudeDosPacientesDoPeriodo Montar(
        DateOnly hoje,
        int diasDeCorte,
        DateOnly mes,
        IReadOnlyList<SessaoParaSaude> sessoes,
        IReadOnlyCollection<int> pacientesComHorarioMarcado)
    {
        var dias = Math.Clamp(diasDeCorte, 1, 365);
        var corte = hoje.AddDays(-dias);
        var inicioDaBase = hoje.AddDays(-2 * dias);
        var inicioHistorico = hoje.AddMonths(-MesesDeHistorico);
        var inicioDoMes = new DateOnly(mes.Year, mes.Month, 1);
        var fimDoMes = inicioDoMes.AddMonths(1).AddDays(-1);

        // Só o que já aconteceu entra na conta: sessão com data futura não é retorno nem receita.
        var passadas = sessoes.Where(s => s.Data <= hoje).ToList();
        var historico = passadas.Where(s => s.Data >= inicioHistorico).ToList();
        var porPaciente = historico
            .GroupBy(s => s.PacienteId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // RETENÇÃO: base = teve sessão entre 2× e 1× o prazo atrás; retornou = teve sessão desde o corte.
        var base_ = passadas
            .Where(s => s.Data > inicioDaBase && s.Data <= corte)
            .Select(s => s.PacienteId).Distinct().ToList();
        var desdeOCorte = passadas.Where(s => s.Data > corte).Select(s => s.PacienteId).ToHashSet();
        var retornaram = base_.Count(desdeOCorte.Contains);
        var taxa = base_.Count == 0 ? (double?)null : (double)retornaram / base_.Count;

        // ABANDONO: a última sessão do histórico já passou do prazo, e não há horário marcado depois de hoje.
        var semRetorno = porPaciente
            .Where(kv => kv.Value.Max(s => s.Data) <= corte && !pacientesComHorarioMarcado.Contains(kv.Key))
            .Select(kv => new PacienteSemRetorno(
                kv.Key,
                kv.Value[0].Nome,
                kv.Value.Count,
                kv.Value.Max(s => s.Data),
                hoje.DayNumber - kv.Value.Max(s => s.Data).DayNumber))
            .OrderByDescending(p => p.Ultima)
            .ThenBy(p => p.Nome, StringComparer.Create(PtBr, true))
            .ToList();

        // TICKET: receita do mês ÷ atendimentos que TÊM valor. O mês sem valor algum é "—".
        var doMes = passadas.Where(s => s.Data >= inicioDoMes && s.Data <= fimDoMes).ToList();
        var comValorMes = doMes.Where(s => s.Valor is > 0m).ToList();
        var receitaMes = comValorMes.Sum(s => s.Valor!.Value);
        var ticket = comValorMes.Count == 0 ? (decimal?)null : Math.Round(receitaMes / comValorMes.Count, 2);

        // LTV: receita observada no histórico ÷ pacientes atendidos no histórico.
        var receitaHistorico = historico.Where(s => s.Valor is > 0m).Sum(s => s.Valor!.Value);
        var ltv = porPaciente.Count == 0 ? (decimal?)null : Math.Round(receitaHistorico / porPaciente.Count, 2);

        return new SaudeDosPacientesDoPeriodo(
            hoje, dias, inicioDoMes,
            base_.Count, retornaram, taxa,
            semRetorno.Count, semRetorno.Take(TamanhoDaLista).ToList(),
            doMes.Count, comValorMes.Count, receitaMes, ticket,
            porPaciente.Count, receitaHistorico, ltv);
    }

    /// <summary>"42%" — ou "—" sem base (0% diria que todos sumiram).</summary>
    public static string Percentual(double? fracao) => fracao is { } f ? f.ToString("P0", PtBr) : "—";

    /// <summary>A frase de cima da retenção, lida pela pessoa que confere a conta.</summary>
    public static string ResumoRetencao(SaudeDosPacientesDoPeriodo s)
        => s.BaseRetencao == 0
            ? $"Nenhum paciente teve sessão entre {s.DiasDeCorte * 2} e {s.DiasDeCorte} dias atrás, então não há base para medir o retorno."
            : $"{s.Retornaram} de {s.BaseRetencao} pacientes que tiveram sessão há {s.DiasDeCorte} a {s.DiasDeCorte * 2} dias voltaram nos últimos {s.DiasDeCorte} dias.";

    /// <summary>A nota do cartão de abandono: o prazo, dito na tela.</summary>
    public static string NotaAbandono(SaudeDosPacientesDoPeriodo s)
        => s.SemRetorno == 0
            ? $"Ninguém sem sessão há mais de {s.DiasDeCorte} dias."
            : $"Sem sessão há mais de {s.DiasDeCorte} dias, e sem horário marcado.";

    /// <summary>A nota do ticket: quantos atendimentos entraram na média e quantos ficaram a apurar.</summary>
    public static string NotaTicket(SaudeDosPacientesDoPeriodo s)
    {
        var semValor = s.AtendimentosNoMes - s.AtendimentosComValorNoMes;
        if (s.AtendimentosNoMes == 0) return "Nenhum atendimento no mês escolhido.";
        if (s.AtendimentosComValorNoMes == 0) return $"{s.AtendimentosNoMes} atendimento(s) sem preço apurado — não é zero.";
        return semValor == 0
            ? $"Média de {s.AtendimentosComValorNoMes} atendimento(s) com preço."
            : $"Média de {s.AtendimentosComValorNoMes} com preço; {semValor} a apurar ficaram de fora.";
    }

    /// <summary>O que a LTV quer dizer, em uma frase, para quem lê o número.</summary>
    public static string NotaLtv(SaudeDosPacientesDoPeriodo s)
        => s.PacientesNoHistorico == 0
            ? "Sem paciente atendido nos últimos 24 meses."
            : $"Receita observada em 24 meses ÷ {s.PacientesNoHistorico} paciente(s) atendido(s). Quem começou há pouco ainda tem LTV baixo.";
}
