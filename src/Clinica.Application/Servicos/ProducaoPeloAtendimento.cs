using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Um ATENDIMENTO realizado com o que ele vale pela regra da gestão. <see cref="Horario"/> é o horário da
/// agenda ligado a ele (de onde vem o profissional), nulo quando não houver. <see cref="SemPreco"/> diz que
/// falta preço: no convênio, alguma guia sem preço na tabela (o que tem preço já está em <see cref="Valor"/>,
/// como na aba Produção pela tabela); no particular, nada entrou no balcão (<see cref="Valor"/> zero).
/// </summary>
public sealed record SessaoProduzida(Atendimento Atendimento, Agendamento? Horario, decimal Valor, bool SemPreco);

/// <summary>
/// O que cada atendimento realizado do período vale (Gerente v2, dez/2026 — decisão da direção: "nada se
/// baseia por guia"). A base são os ATENDIMENTOS lançados com presença confirmada, a MESMA leitura da aba
/// Produção pela tabela: convênio = atendimento × preço da tabela (<see cref="ProducaoPorAtendimentoService"/>,
/// sem reescrever a regra), particular = o que entrou no balcão ligado ao atendimento
/// (<see cref="ValorDoAtendimentoService.BalcaoAsync"/>). Nunca pela guia baixada nem pelo caixa do mês.
/// Um lugar só para a DRE do Resultado do mês e a meta de produção (Metas e a régua da Mesa): as três telas
/// dão o mesmo número de convênio. Só LÊ, em fila no mesmo repositório.
/// </summary>
public static class ProducaoPeloAtendimento
{
    /// <summary>
    /// A sessão que conta como REALIZADA em toda tela da gestão (D38, dez/2026): presença confirmada, não
    /// estornada, com paciente, e particular ou com alguma guia que conte (convênio só com "não aplicável" não
    /// é produção). É a mesma pergunta da DRE, da Mesa, dos Indicadores e da Margem; o Repasse do mês parte dela
    /// e acrescenta só a sessão de convênio que o paciente pagou no balcão (<see cref="ContaNoRepasse"/>).
    /// </summary>
    public static bool ContaComoSessao(Atendimento a)
        => Realizada(a)
           && (SessaoParticular.Eh(a.Paciente, a.Particular) || ProducaoPorAtendimentoService.ContaComoConvenio(a));

    /// <summary>
    /// A sessão que conta no REPASSE (D207, 22/12/2026): a de toda tela (<see cref="ContaComoSessao"/>) e a de
    /// convênio sem guia que conte cujo dinheiro entrou no balcão. Ela não é produção de convênio, mas o
    /// profissional atendeu e o paciente pagou: o repasse é pelo recebido, como na particular.
    /// </summary>
    public static bool ContaNoRepasse(Atendimento a, decimal recebido)
        => ContaComoSessao(a) || (Realizada(a) && recebido > 0m);

    /// <summary>Presença confirmada, não estornada e com paciente: aconteceu, conte ou não como produção.</summary>
    private static bool Realizada(Atendimento a)
        => a.RealizadoEm is not null && a.EstornadoEm is null && a.Paciente is not null;

    /// <summary>
    /// Tudo o que ACONTECEU no período, com o horário que diz quem atendeu, inclusive o convênio sem guia que
    /// conte: quem chama decide pelo recebido (<see cref="ContaNoRepasse"/>).
    /// </summary>
    public static Task<IReadOnlyList<(Atendimento Atendimento, Agendamento? Horario)>> RealizadasAsync(
        IClinicaRepositorio repo, DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => LerSessoesAsync(repo, inicio, fim, Realizada, comHorarios: true, ct);

    /// <summary>
    /// As sessões realizadas do período, com o horário que diz quem atendeu (<see cref="QuemAtendeu"/>), sem
    /// calcular valor: a leitura única da contagem de sessões (D38). Só LÊ, em fila no mesmo repositório.
    /// </summary>
    public static Task<IReadOnlyList<(Atendimento Atendimento, Agendamento? Horario)>> SessoesAsync(
        IClinicaRepositorio repo, DateOnly inicio, DateOnly fim, bool comHorarios = true, CancellationToken ct = default)
        => LerSessoesAsync(repo, inicio, fim, ContaComoSessao, comHorarios, ct);

    private static async Task<IReadOnlyList<(Atendimento Atendimento, Agendamento? Horario)>> LerSessoesAsync(
        IClinicaRepositorio repo, DateOnly inicio, DateOnly fim, Func<Atendimento, bool> conta, bool comHorarios, CancellationToken ct)
    {
        var atendimentos = (await repo.AtendimentosNoPeriodoAsync(inicio, fim, ct)).Where(conta).ToList();
        if (atendimentos.Count == 0) return [];
        var horarios = !comHorarios ? new Dictionary<int, Agendamento>() : QuemAtendeu(await repo.AgendamentosNoPeriodoParaLeituraAsync(
            inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct));
        return atendimentos.Select(a => (a, horarios.GetValueOrDefault(a.Id))).ToList();
    }

    /// <summary>
    /// O horário que diz QUEM ATENDEU cada atendimento, como a main fazia no repasse (FechamentoRepasseService,
    /// D38): o que aponta pelo <c>AtendimentoId</c> antes do substituído (<c>AtendimentoSubstitutoId</c>), o
    /// realizado antes do outro, o com profissional antes do sem, e o mais novo.
    /// </summary>
    public static Dictionary<int, Agendamento> QuemAtendeu(IEnumerable<Agendamento> horarios)
        => horarios
            .Select(h => (Id: h.AtendimentoId ?? h.AtendimentoSubstitutoId, Substituido: h.AtendimentoId is null, Horario: h))
            .Where(x => x.Id is not null)
            .GroupBy(x => x.Id!.Value)
            .ToDictionary(g => g.Key, g => g
                .OrderBy(x => x.Horario.ProfissionalId is null)
                .ThenBy(x => x.Substituido)
                .ThenBy(x => x.Horario.Status != StatusAgendamento.Realizado)
                .ThenByDescending(x => x.Horario.Id)
                .First().Horario);

    public static async Task<IReadOnlyList<SessaoProduzida>> LerAsync(
        IClinicaRepositorio repo, ValorDoAtendimentoService valores, DateOnly inicio, DateOnly fim,
        bool comHorarios = true, CancellationToken ct = default)
    {
        var atendimentos = (await repo.AtendimentosNoPeriodoAsync(inicio, fim, ct))
            .Where(a => a.RealizadoEm is not null && a.EstornadoEm is null && a.Paciente is not null)
            .ToList();
        if (atendimentos.Count == 0) return [];

        var convenio = (await new ProducaoPorAtendimentoService(repo, new PrecoConvenioService(repo))
                .DeConvenioAsync(atendimentos, ct))
            .ToDictionary(c => c.AtendimentoId);
        var particulares = atendimentos.Where(a => SessaoParticular.Eh(a.Paciente!, a.Particular)).Select(a => a.Id).ToHashSet();
        var balcao = await valores.BalcaoAsync(particulares, ct);

        // O horário só diz QUEM atendeu: o recorte por profissional da meta. O mais recente ganha, como no repasse.
        // Quem não recorta (a DRE, a meta da clínica inteira) não paga essa ida: a Mesa a fazia em fila na abertura.
        var horarios = !comHorarios ? new Dictionary<int, Agendamento>() : QuemAtendeu(await repo.AgendamentosNoPeriodoParaLeituraAsync(
                inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct));

        var lista = new List<SessaoProduzida>(atendimentos.Count);
        foreach (var a in atendimentos)
        {
            var horario = horarios.GetValueOrDefault(a.Id);
            if (convenio.TryGetValue(a.Id, out var c))
                lista.Add(new SessaoProduzida(a, horario, c.ValorTabela, c.SemPreco));
            else if (particulares.Contains(a.Id))
                lista.Add(balcao.TryGetValue(a.Id, out var b)
                    ? new SessaoProduzida(a, horario, b, false)
                    : new SessaoProduzida(a, horario, 0m, true));
            // Convênio sem nenhuma guia que conte (todas não aplicáveis) não é produção — a aba Produção também o deixa de fora.
        }
        return lista;
    }
}
