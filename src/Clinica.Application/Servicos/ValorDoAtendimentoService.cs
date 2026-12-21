using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// O valor de um ATENDIMENTO realizado, pela regra da gestão (Gerente v2): nunca pela guia.
/// - convênio: o preço da TABELA do convênio na data do atendimento, por código (<see cref="PrecoConvenioService.Escolher"/>).
///   Código não aplicável fica de fora; a NÃO CONFORMIDADE conta (é problema da guia, o atendimento aconteceu —
///   18/12/2026), a mesma base da Produção pela tabela (<see cref="ProducaoPorAtendimentoService.DeConvenioAsync"/>);
/// - particular (e o que não tem preço de tabela): o que entrou no balcão, ligado ao atendimento.
/// Atendimento sem nenhum dos dois não tem valor: a conta o deixa "a apurar", nunca zero.
/// Só LÊ. Quem chama já escolheu o período e os atendimentos.
/// </summary>
public sealed class ValorDoAtendimentoService(IClinicaRepositorio repo, PrecoConvenioService precos)
{
    /// <summary>Preço de tabela por atendimento (só os que têm preço > 0).</summary>
    public async Task<Dictionary<int, decimal>> TabelaAsync(
        IReadOnlyCollection<int> atendimentoIds, DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => (await TabelaDoPeriodoAsync(atendimentoIds, inicio, fim, ct)).Valores;

    /// <summary>
    /// O preço de tabela por atendimento e, da MESMA leitura, quais atendimentos têm guia em não conformidade
    /// (o valor deles conta igual; dez/2026: nenhuma tela da Gestão avisa mais disso, guia não é base de nada).
    /// </summary>
    public async Task<ValorDeTabelaDoPeriodo> TabelaDoPeriodoAsync(
        IReadOnlyCollection<int> atendimentoIds, DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var valores = new Dictionary<int, decimal>();
        if (atendimentoIds.Count == 0) return new ValorDeTabelaDoPeriodo(valores, new HashSet<int>());

        var ids = atendimentoIds.ToHashSet();
        var codigos = (await repo.CodigosNoPeriodoParaLeituraAsync(inicio, fim, ct))
            .Where(c => ids.Contains(c.AtendimentoId) && c.Atendimento?.EstornadoEm is null
                        && c.Status != StatusCodigo.NaoAplicavel)
            .ToList();
        var comNaoConformidade = codigos.Where(c => c.Status == StatusCodigo.NaoConformidade)
            .Select(c => c.AtendimentoId).ToHashSet();
        if (codigos.Count == 0) return new ValorDeTabelaDoPeriodo(valores, comNaoConformidade);

        var tabela = (await precos.CatalogoAsync(somenteAtivos: true, ct)).Where(p => p.Ativo).ToList();
        foreach (var c in codigos)
        {
            var paciente = c.Atendimento?.Paciente;
            if (paciente is null) continue;
            var preco = PrecoConvenioService.Escolher(
                tabela, paciente.ConvenioCodigo ?? paciente.Convenio.ToString(), c.Tipo, c.Atendimento!.Data, c.Especialidade);
            if (preco is null || preco.Valor <= 0m) continue;
            valores[c.AtendimentoId] = valores.GetValueOrDefault(c.AtendimentoId) + preco.Valor;
        }
        return new ValorDeTabelaDoPeriodo(valores, comNaoConformidade);
    }

    /// <summary>O que entrou no balcão, ligado ao atendimento (lançamento de entrada realizado, com valor > 0).</summary>
    public async Task<Dictionary<int, decimal>> BalcaoAsync(IReadOnlyCollection<int> atendimentoIds, CancellationToken ct = default)
    {
        if (atendimentoIds.Count == 0) return new Dictionary<int, decimal>();
        return (await repo.LancamentosDosAtendimentosAsync(atendimentoIds, ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null)
            .GroupBy(l => l.AtendimentoId!.Value)
            .Where(g => g.Sum(l => l.Valor) > 0m)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));
    }
}

/// <summary>O preço de tabela por atendimento e os atendimentos com guia em não conformidade, da mesma leitura.</summary>
public sealed record ValorDeTabelaDoPeriodo(Dictionary<int, decimal> Valores, IReadOnlySet<int> ComGuiaEmNaoConformidade);
