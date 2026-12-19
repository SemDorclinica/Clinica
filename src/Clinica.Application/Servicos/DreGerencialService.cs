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

        // O valor de cada atendimento realizado mora em ProducaoPeloAtendimento (o mesmo da meta de produção
        // e, no convênio, o da aba Produção pela tabela).
        var sessoes = await ProducaoPeloAtendimento.LerAsync(repo, valores, inicio, fim, comHorarios: false, ct: ct);
        var produzido = sessoes.Sum(s => s.Valor);
        var comPreco = sessoes.Count(s => !s.SemPreco);
        var semPreco = sessoes.Count - comPreco;

        // O repasse do mês pelo atendimento, com a regra escolhida item a item (a mesma conta da aba Repasse do mês).
        var repassePeriodo = await repasse.DoMesAsync(new DateOnly(ano, mes, 1), ct);
        // As despesas vêm da MESMA leitura de lançamentos datados que o Teto de gasto usa (OrcamentoService),
        // separadas pela competência; o total é a soma das categorias, para a conta fechar na tela.
        var categorias = PontoDeEquilibrioNaTela.DespesasDaCompetencia(
            await repo.LancamentosDatadosNoPeriodoAsync(inicio, fim, ct), inicio, fim);
        var despesas = categorias.Sum(c => c.Valor);

        return new DreGerencial(ano, mes, produzido, comPreco, semPreco, repassePeriodo.Sum(r => r.Valor), despesas)
        {
            SessoesRealizadas = sessoes.Count,
            AtendimentosComGuiaEmNaoConformidade = sessoes.Count(s => GuiaEmNaoConformidade.Tem(s.Atendimento)),
            Categorias = categorias
        };
    }
}
