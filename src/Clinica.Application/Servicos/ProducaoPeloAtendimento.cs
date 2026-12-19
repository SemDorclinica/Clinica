using Clinica.Application.Abstracoes;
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
        var horarios = !comHorarios ? new Dictionary<int, Agendamento>() : (await repo.AgendamentosNoPeriodoParaLeituraAsync(
                inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct))
            .Select(h => (Id: h.AtendimentoId ?? h.AtendimentoSubstitutoId, Horario: h))
            .Where(x => x.Id is not null)
            .GroupBy(x => x.Id!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Horario.Id).First().Horario);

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
