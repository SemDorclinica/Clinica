using Clinica.Application.CentroDeComando;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// A leitura do centro de comando: SÓ CONSULTA, sem rastreamento, sem SaveChanges. Usa o
/// <see cref="ClinicaDbContext"/> direto (as tabelas que já existem) para não acrescentar
/// método ao repositório que as outras áreas usam (docs/gerente-centro-de-comando.md).
///
/// Janela: horários pela DataHora local, do dia 1 até ANTES do dia 1 seguinte (fim exclusivo, a
/// meia-noite do mês seguinte fica fora). As sessões ligadas a esses horários são lidas por ID
/// mesmo fora do mês, para a remarcação e a substituição não duplicarem nem sumirem.
/// </summary>
public sealed class LeituraDoCentroDeComando(ClinicaDbContext db) : ILeituraDoCentroDeComando
{
    public async Task<FotoDoMes> LerAsync(DateOnly inicio, DateOnly fimExclusivo, CancellationToken ct = default)
    {
        var de = inicio.ToDateTime(TimeOnly.MinValue);
        var ate = fimExclusivo.ToDateTime(TimeOnly.MinValue);

        var agendamentos = await db.Agendamentos.AsNoTracking()
            .Where(a => a.DataHora >= de && a.DataHora < ate)
            .ToListAsync(ct);

        var ligados = agendamentos.SelectMany(a => new[] { a.AtendimentoId, a.AtendimentoSubstitutoId })
            .Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();

        var atendimentos = await db.Atendimentos.AsNoTracking()
            .Include(a => a.Codigos)
            .Where(a => (a.Data >= inicio && a.Data < fimExclusivo) || ligados.Contains(a.Id))
            // UMA coleção incluída (os códigos, 1 a 3 por sessão): o JOIN não multiplica linhas, e
            // consulta única não precisa de buffer entre comandos.
            .AsSingleQuery()
            .ToListAsync(ct);

        // Horários de OUTROS meses que apontam para as sessões do mês (o vínculo dá o profissional e o casal).
        var idsSessoes = atendimentos.Select(a => a.Id).ToList();
        var idsHorarios = agendamentos.Select(a => a.Id).ToHashSet();
        var deFora = await db.Agendamentos.AsNoTracking()
            .Where(a => (a.AtendimentoId != null && idsSessoes.Contains(a.AtendimentoId.Value))
                        || (a.AtendimentoSubstitutoId != null && idsSessoes.Contains(a.AtendimentoSubstitutoId.Value)))
            .ToListAsync(ct);
        agendamentos.AddRange(deFora.Where(a => !idsHorarios.Contains(a.Id)));

        var idsPacientes = agendamentos.Select(a => a.PacienteId)
            .Concat(atendimentos.Select(a => a.PacienteId)).Distinct().ToList();
        var pacientes = await db.Pacientes.AsNoTracking()
            .Where(p => idsPacientes.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        var todosHorarios = agendamentos.Select(a => a.Id).Distinct().ToList();
        var idsCodigos = atendimentos.SelectMany(a => a.Codigos).Select(c => c.Id).ToList();
        var ligadas = await db.Lancamentos.AsNoTracking()
            .Where(l => l.Tipo == TipoLancamento.Entrada)
            .Where(l => (l.AtendimentoId != null && idsSessoes.Contains(l.AtendimentoId.Value))
                        || (l.AgendamentoId != null && todosHorarios.Contains(l.AgendamentoId.Value))
                        || (l.CodigoFaturamentoId != null && idsCodigos.Contains(l.CodigoFaturamentoId.Value)))
            .ToListAsync(ct);

        var recebidos = await db.Lancamentos.AsNoTracking()
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado)
            .Where(l => (l.DataPagamento != null && l.DataPagamento >= inicio && l.DataPagamento < fimExclusivo)
                        || (l.DataPagamento == null && l.Data >= inicio && l.Data < fimExclusivo))
            .ToListAsync(ct);

        var consumos = await db.ConsumosPacote.AsNoTracking()
            .Where(c => (c.AtendimentoId != null && idsSessoes.Contains(c.AtendimentoId.Value))
                        || (c.AgendamentoId != null && todosHorarios.Contains(c.AgendamentoId.Value)))
            .ToListAsync(ct);

        // Repasse devido é saldo, não fluxo do mês: todo fechamento conferido e não cancelado cuja
        // saída ainda não foi realizada, de qualquer competência.
        var repasses = await db.RepassesFechamentos.AsNoTracking()
            .Include(r => r.Lancamento)
            .Where(r => r.CanceladoEm == null)
            .Where(r => r.Lancamento == null || r.Lancamento.Status != StatusLancamento.Realizado)
            .ToListAsync(ct);

        return new FotoDoMes(inicio, fimExclusivo, agendamentos, atendimentos, pacientes, ligadas, recebidos, consumos, repasses);
    }
}
