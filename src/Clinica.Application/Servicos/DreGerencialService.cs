using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Monta a DRE do mês pelo atendimento, a única da Gestão. A receita e o repasse saem do atendimento realizado
/// (<see cref="ProducaoPeloAtendimento"/> e <see cref="RepasseService.DoMesAsync"/>); taxas e impostos, dos
/// recebimentos ligados às sessões e do que os convênios retiveram no pagamento do mês; as despesas são as da
/// competência por categoria, menos a do repasse, que já tem a linha dela. Só LÊ.
/// </summary>
public sealed class DreGerencialService(
    IClinicaRepositorio repo,
    ValorDoAtendimentoService valores,
    RepasseService repasse,
    ILeituraParalela? paralela = null)
{
    /// <summary>O nome da linha que fecha a conta quando a apuração pagou diferente do que as sessões do mês dão.</summary>
    public const string AjusteDoRepasse = "Repasse ajustado na apuração";

    public async Task<DreGerencial> CalcularAsync(int ano, int mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(ano, mes, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        // O repasse é a metade mais longa da leitura e não depende do resto: com a leitura paralela (o app) ele corre no
        // escopo dele, junto; sem ela (os testes), é lido em fila, na vez dele.
        var repasseJunto = paralela?.LerAsync<RepasseService, IReadOnlyList<LinhaDoRepasseDoMes>>(s => s.DoMesAsync(inicio, ct));
        // A falha é tratada por quem espera; isto só evita exceção não observada se a leitura parar antes.
        _ = repasseJunto?.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

        // O valor de cada atendimento realizado mora em ProducaoPeloAtendimento (o mesmo da meta de produção
        // e, no convênio, o da aba Produção pela tabela).
        var sessoes = await ProducaoPeloAtendimento.LerAsync(repo, valores, inicio, fim, comHorarios: false, ct: ct);
        var produzido = sessoes.Sum(s => s.Valor);
        var comPreco = sessoes.Count(s => !s.SemPreco);
        var semPreco = sessoes.Count - comPreco;

        // O desconto de cada sessão é o copiado no recebimento dela — a mesma leitura da margem por sessão.
        var ids = sessoes.Select(s => s.Atendimento.Id).ToList();
        var recebimentos = (ids.Count == 0 ? [] : await repo.LancamentosDosAtendimentosAsync(ids, ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null)
            .ToLookup(l => l.AtendimentoId!.Value);
        var retidos = (await repo.PagamentosDeConvenioPorCompetenciaAsync(inicio, fim, ct))
            .Where(PrevisaoDeRecebimentoService.EhPagamentoDoConvenio)
            .Where(l => l.ValorImposto is > 0m || l.ValorTaxa is > 0m)
            .ToList();

        // O repasse do mês pelo atendimento, com a regra escolhida item a item (a mesma conta do Repasse do mês).
        var linhasDoRepasse = await (repasseJunto ?? repasse.DoMesAsync(inicio, ct));
        var totalDoRepasse = linhasDoRepasse.Sum(r => r.Valor);
        var repassePorSessao = linhasDoRepasse.SelectMany(l => l.Itens).Where(i => !i.DeOutroMes && !i.SoNoFechamento)
            .GroupBy(i => i.AtendimentoId).ToDictionary(g => g.Key, g => g.Sum(i => i.Valor));

        var pagadores = PorPagador(sessoes, recebimentos, retidos, repassePorSessao, totalDoRepasse);

        // As despesas vêm da MESMA leitura de lançamentos datados que o Teto de gasto usa (OrcamentoService),
        // separadas pela competência; o total é a soma das categorias, para a conta fechar na tela. A categoria do
        // repasse sai: a apuração lança nela a conta a pagar do mesmo repasse que já foi descontado acima.
        var categoriaDoRepasse = (await repo.CategoriasFinanceirasAsync(ct)).FirstOrDefault(c => c.Tipo == TipoLancamento.Saida
            && string.Equals(c.Codigo, CategoriaPorOrigem.Repasse, StringComparison.OrdinalIgnoreCase));
        var categorias = PontoDeEquilibrioNaTela.DespesasDaCompetencia(
            (await repo.LancamentosDatadosNoPeriodoAsync(inicio, fim, ct))
                .Where(l => categoriaDoRepasse is null || l.CategoriaId != categoriaDoRepasse.Id),
            inicio, fim);

        return new DreGerencial(ano, mes, produzido, comPreco, semPreco, totalDoRepasse, categorias.Sum(c => c.Valor))
        {
            ReceitaParticular = sessoes.Where(EhParticular).Sum(s => s.Valor),
            Taxas = pagadores.Sum(p => p.Taxas),
            Impostos = pagadores.Sum(p => p.Impostos),
            SessoesRealizadas = sessoes.Count,
            Categorias = categorias,
            Pagadores = pagadores,
            CategoriaDoRepasse = categoriaDoRepasse?.Nome
        };
    }

    private static bool EhParticular(SessaoProduzida s) => SessaoParticular.Eh(s.Atendimento.Paciente, s.Atendimento.Particular);

    private static IReadOnlyList<LinhaDoPagador> PorPagador(
        IReadOnlyList<SessaoProduzida> sessoes, ILookup<int, LancamentoFinanceiro> recebimentos,
        IReadOnlyList<LancamentoFinanceiro> retidos, IReadOnlyDictionary<int, decimal> repassePorSessao, decimal totalDoRepasse)
    {
        static string Chave(SessaoProduzida s) => EhParticular(s)
            ? ConvenioCadastro.CodigoParticular
            : ProducaoPorAtendimentoService.ChaveDoConvenio(s.Atendimento.Paciente!);

        // O convênio que só pagou (sem sessão no mês) também tem linha: o imposto que ele reteve não some da soma.
        var porChave = sessoes.ToLookup(Chave, StringComparer.OrdinalIgnoreCase);
        var retidoPorChave = retidos.ToLookup(l => l.ConvenioCodigo!, StringComparer.OrdinalIgnoreCase);
        var linhas = porChave.Select(g => g.Key).Concat(retidoPorChave.Select(g => g.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(chave =>
            {
                var doGrupo = porChave[chave].ToList();
                var entradas = doGrupo.SelectMany(s => recebimentos[s.Atendimento.Id]).Concat(retidoPorChave[chave]).ToList();
                return new LinhaDoPagador(
                    string.Equals(chave, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
                        ? "Particular" : CatalogoConvenios.NomeOuCodigo(chave),
                    doGrupo.Count,
                    doGrupo.Count(s => !s.SemPreco),
                    doGrupo.Sum(s => s.Valor),
                    entradas.Sum(l => l.ValorTaxa ?? 0m),
                    entradas.Sum(l => l.ValorImposto ?? 0m),
                    doGrupo.Sum(s => repassePorSessao.GetValueOrDefault(s.Atendimento.Id)));
            })
            .OrderByDescending(l => l.Margem)
            .ThenBy(l => l.Nome, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), true))
            .ToList();

        var diferenca = totalDoRepasse - linhas.Sum(l => l.Repasse);
        if (diferenca != 0m) linhas.Add(new LinhaDoPagador(AjusteDoRepasse, 0, 0, 0m, 0m, 0m, diferenca));
        return linhas;
    }
}
