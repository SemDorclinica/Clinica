using Clinica.Application.Abstracoes;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Um horário realizado com o valor dele pela regra da gestão. <see cref="Valor"/> nulo = sem preço.</summary>
public sealed record SessaoProduzida(Agendamento Horario, decimal? Valor);

/// <summary>
/// O que cada sessão realizada do período vale pelo ATENDIMENTO (Gerente v2, dez/2026): convênio pelo preço
/// da tabela, particular pelo que entrou no balcão ligado ao atendimento (<see cref="ValorDoAtendimentoService"/>).
/// Sessão sem nenhum dos dois fica SEM PREÇO, nunca zero somado. Nunca pela guia nem pelo dinheiro do caixa.
/// Um lugar só para a DRE do Resultado do mês e a meta de produção (Metas e a régua da Mesa), para as duas
/// telas darem o mesmo número. Só LÊ, em fila no mesmo repositório.
/// </summary>
public static class ProducaoPeloAtendimento
{
    public static int? AtendimentoDe(Agendamento a) => a.AtendimentoId ?? a.AtendimentoSubstitutoId;

    public static async Task<IReadOnlyList<SessaoProduzida>> LerAsync(
        IClinicaRepositorio repo, ValorDoAtendimentoService valores, DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var agenda = await repo.AgendamentosNoPeriodoParaLeituraAsync(
            inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct);
        var realizados = agenda.Where(a => a.Status == StatusAgendamento.Realizado).ToList();

        var ids = realizados.Select(AtendimentoDe).Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var tabela = await valores.TabelaAsync(ids, inicio, fim, ct);
        var balcao = await valores.BalcaoAsync(
            realizados.Where(SessaoParticular.Eh).Select(AtendimentoDe)
                .Where(id => id is not null).Select(id => id!.Value)
                .Where(id => !tabela.ContainsKey(id)).Distinct().ToList(), ct);

        return realizados.Select(a => new SessaoProduzida(a, Valor(a, tabela, balcao))).ToList();
    }

    /// <summary>A tabela, se houver; senão o balcão, só para a sessão particular; senão nulo (sem preço).</summary>
    public static decimal? Valor(Agendamento a, IReadOnlyDictionary<int, decimal> tabela, IReadOnlyDictionary<int, decimal> balcao)
    {
        if (AtendimentoDe(a) is not { } k) return null;
        if (tabela.TryGetValue(k, out var t)) return t;
        return SessaoParticular.Eh(a) && balcao.TryGetValue(k, out var b) ? b : null;
    }
}
