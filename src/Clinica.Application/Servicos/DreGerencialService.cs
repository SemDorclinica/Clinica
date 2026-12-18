using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Regras;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Monta a DRE gerencial do mês pelo atendimento. Produzido e repasse saem do atendimento realizado (o mesmo
/// valor da Saúde dos pacientes, via <see cref="ValorDoAtendimentoService"/>); despesas são as da competência
/// (<see cref="ResultadoMensalService.CompetenciaDoMesAsync"/>). Só LÊ.
/// </summary>
public sealed class DreGerencialService(
    IClinicaRepositorio repo,
    ValorDoAtendimentoService valores,
    RepasseService repasse,
    ResultadoMensalService resultado)
{
    public async Task<DreGerencial> CalcularAsync(int ano, int mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(ano, mes, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        var agenda = await repo.AgendamentosNoPeriodoParaLeituraAsync(
            inicio.ToDateTime(TimeOnly.MinValue), fim.ToDateTime(TimeOnly.MaxValue), ct);
        var realizados = agenda.Where(a => a.Status == StatusAgendamento.Realizado).ToList();

        var ids = realizados.Select(a => a.AtendimentoId ?? a.AtendimentoSubstitutoId)
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var tabela = await valores.TabelaAsync(ids, inicio, fim, ct);
        var balcao = await valores.BalcaoAsync(
            realizados.Where(a => SessaoParticular.Eh(a))
                .Select(a => a.AtendimentoId ?? a.AtendimentoSubstitutoId)
                .Where(id => id is not null).Select(id => id!.Value)
                .Where(id => !tabela.ContainsKey(id)).Distinct().ToList(), ct);

        decimal produzido = 0m;
        var comPreco = 0;
        var semPreco = 0;
        foreach (var a in realizados)
        {
            var id = a.AtendimentoId ?? a.AtendimentoSubstitutoId;
            decimal? valor = null;
            if (id is { } k)
            {
                if (tabela.TryGetValue(k, out var t)) valor = t;
                else if (SessaoParticular.Eh(a) && balcao.TryGetValue(k, out var b)) valor = b;
            }
            if (valor is { } v) { produzido += v; comPreco++; }
            else semPreco++;
        }

        // O repasse do mês pelo atendimento, com a regra escolhida item a item (a mesma conta da aba Repasse do mês).
        var repassePeriodo = await repasse.DoMesAsync(new DateOnly(ano, mes, 1), ct);
        var despesas = (await resultado.CompetenciaDoMesAsync(ano, mes, ct)).Despesas;

        return new DreGerencial(ano, mes, produzido, comPreco, semPreco, repassePeriodo.Sum(r => r.Valor), despesas);
    }
}
