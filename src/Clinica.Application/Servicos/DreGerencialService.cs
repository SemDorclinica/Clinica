using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Monta a DRE gerencial do mês pelo atendimento. Produzido e repasse saem do atendimento realizado (o mesmo
/// valor da Saúde dos pacientes, via <see cref="ValorDoAtendimentoService"/>); despesas são as da competência
/// separadas por categoria pela competência (a leitura de lançamentos datados do Teto de gasto). Só LÊ.
/// </summary>
public sealed class DreGerencialService(
    IClinicaRepositorio repo,
    ValorDoAtendimentoService valores,
    RepasseService repasse)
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
        // As despesas vêm da MESMA leitura de lançamentos datados que o Teto de gasto usa (OrcamentoService),
        // separadas pela competência; o total é a soma das categorias, para a conta fechar na tela.
        var categorias = PontoDeEquilibrioNaTela.DespesasDaCompetencia(
            await repo.LancamentosDatadosNoPeriodoAsync(inicio, fim, ct), inicio, fim);
        var despesas = categorias.Sum(c => c.Valor);

        return new DreGerencial(ano, mes, produzido, comPreco, semPreco, repassePeriodo.Sum(r => r.Valor), despesas)
        {
            SessoesRealizadas = realizados.Count,
            Categorias = categorias
        };
    }
}
