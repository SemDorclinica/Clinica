using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// As leituras e o registro da aba Demonstrativos (Gerente v2, Convênios, #108), pelo ATENDIMENTO: não
/// há baixa de guia nem lote no caminho. Leituras em FILA. Uma linha por atendimento; o previsto dele é
/// o da Produção pela tabela (a soma dos itens com preço na tabela do convênio).
/// O recebido é o pagamento do convênio registrado pelo mês (<see cref="PrevisaoDeRecebimentoService.PagamentosDoConvenioAsync"/>,
/// a fonte única) mais o que já tinha entrado ligado ao atendimento. A conta é de <see cref="DemonstrativosDoMes"/>.
/// </summary>
public sealed class DemonstrativosService(IClinicaRepositorio repo, PrecoConvenioService precos,
    PrevisaoDeRecebimentoService previsao, FinanceiroService financeiro)
{
    public async Task<IReadOnlyList<LinhaDoDemonstrativo>> MesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var atendimentos = await AtendimentosDoMesAsync(mes, ct);
        var pagamentos = await previsao.PagamentosDoConvenioAsync(mes, ct);
        return DemonstrativosDoMes.Montar(atendimentos, pagamentos);
    }

    /// <summary>
    /// O mesmo que <see cref="MesAsync"/> para vários meses seguidos, com UMA leitura do período: a lista de contas olha
    /// doze meses, e mês a mês seriam dezenas de idas ao banco.
    /// </summary>
    public async Task<IReadOnlyList<(DateOnly Mes, IReadOnlyList<LinhaDoDemonstrativo> Linhas)>> MesesAsync(
        DateOnly primeiro, DateOnly ultimo, CancellationToken ct = default)
    {
        static DateOnly MesDe(DateOnly d) => new(d.Year, d.Month, 1);
        var inicio = MesDe(primeiro);
        var fim = MesDe(ultimo).AddMonths(1).AddDays(-1);
        var atendimentos = (await AtendimentosDoPeriodoAsync(inicio, fim, ct)).ToLookup(a => MesDe(a.Data));
        var pagamentos = (await previsao.PagamentosDoConvenioNoPeriodoAsync(inicio, fim, ct)).ToLookup(p => MesDe(p.Competencia));
        var meses = new List<(DateOnly, IReadOnlyList<LinhaDoDemonstrativo>)>();
        for (var m = inicio; m <= fim; m = m.AddMonths(1))
            meses.Add((m, DemonstrativosDoMes.Montar(atendimentos[m], pagamentos[m])));
        return meses;
    }

    /// <summary>
    /// Os atendimentos de convênio REALIZADOS no mês, UM POR LINHA (decisão da direção, 18/12/2026), com
    /// os itens dentro. O valor é o de <see cref="ProducaoPorAtendimentoService.DeConvenioAsync"/> — a
    /// mesma leitura da Produção pela tabela, da Previsão e da Mesa —, então o total do mês bate com o
    /// convênio de lá. O recebido vinculado é o que entrou ligado a qualquer item do atendimento.
    /// </summary>
    public Task<IReadOnlyList<AtendimentoNoDemonstrativo>> AtendimentosDoMesAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        return AtendimentosDoPeriodoAsync(inicio, inicio.AddMonths(1).AddDays(-1), ct);
    }

    /// <summary>
    /// A MESMA leitura de <see cref="AtendimentosDoMesAsync"/> para um período qualquer: o a receber dos convênios lê doze
    /// meses de uma vez, em vez de repetir as idas ao banco mês a mês.
    /// </summary>
    public async Task<IReadOnlyList<AtendimentoNoDemonstrativo>> AtendimentosDoPeriodoAsync(DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var lidos = (await repo.AtendimentosNoPeriodoAsync(inicio, fim, ct))
            .Where(ProducaoPorAtendimentoService.ContaComoConvenio)
            .ToList();
        if (lidos.Count == 0) return [];
        var porId = lidos.ToDictionary(a => a.Id);
        // Leituras em FILA no mesmo repositório.
        var deConvenio = await new ProducaoPorAtendimentoService(repo, precos).DeConvenioAsync(lidos, ct);
        var codigoIds = deConvenio.SelectMany(c => c.CodigoIds).ToList();
        var lancamentos = codigoIds.Count == 0 ? [] : await repo.LancamentosDeCodigosAsync(codigoIds, ct);
        var recebidoPorCodigo = lancamentos
            .Where(l => l.CodigoFaturamentoId is not null && l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado)
            .GroupBy(l => l.CodigoFaturamentoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));

        return deConvenio.Select(c =>
            {
                var a = porId[c.AtendimentoId];
                var itens = a.Codigos.Where(x => c.CodigoIds.Contains(x.Id))
                    .GroupBy(x => x.Tipo)
                    .OrderBy(g => g.Min(x => x.Id))
                    .Select(g => new ItemDoAtendimento(AtendimentoDoBalcaoNaTela.RotularTipo(g.Key), g.Count()))
                    .ToList();
                return new AtendimentoNoDemonstrativo(c.AtendimentoId, c.ConvenioChave, a.Paciente!.Nome, c.Data, itens,
                    c.ValorTabela, c.SemPreco, c.CodigoIds.Sum(id => recebidoPorCodigo.GetValueOrDefault(id)));
            })
            .ToList();
    }

    /// <summary>
    /// Registra o que o convênio pagou PELO MÊS de atendimento (o crédito na conta), sem guia: uma
    /// entrada realizada com o convênio, a competência no 1º dia do mês e a referência do pagamento.
    /// Recusa valor zerado, crédito no futuro, o particular e o código que o catálogo não conhece
    /// (homologação da 108, D67: o texto "_convenioDoPagamento" virava um convênio no caixa).
    /// </summary>
    public async Task<LancamentoFinanceiro> RegistrarPagamentoAsync(string convenioCodigo, DateOnly mes, DateOnly recebidoEm,
        decimal valor, string? referencia, string? operador, DateOnly hoje, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(convenioCodigo)
            || string.Equals(convenioCodigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Escolha o convênio que pagou.");
        if (valor <= 0m) throw new InvalidOperationException("Informe o valor que entrou na conta.");
        if (recebidoEm > hoje) throw new InvalidOperationException("A data do crédito está no futuro: registre quando o dinheiro entrar.");
        var codigo = (await new ConvenioCatalogoService(repo).BuscarAsync(convenioCodigo, ct))?.Codigo
            ?? throw new InvalidOperationException("Escolha o convênio que pagou.");
        var competencia = new DateOnly(mes.Year, mes.Month, 1);
        var nome = CatalogoConvenios.NomeOuCodigo(codigo);
        var refe = string.IsNullOrWhiteSpace(referencia) ? null : referencia.Trim();
        return await financeiro.LancarAsync(
            data: competencia,
            tipo: TipoLancamento.Entrada,
            descricao: $"{nome} — pagamento dos atendimentos de {competencia.ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}",
            valor: valor,
            status: StatusLancamento.Realizado,
            formaPagamento: FormaPagamento.Convenio,
            convenio: CatalogoConvenios.Familia(codigo),
            convenioCodigo: codigo,
            dataPagamento: recebidoEm,
            operador: operador,
            ct: ct,
            documentoReferencia: refe);
    }
}
