namespace Clinica.Application.Servicos;

public sealed partial class EstoqueService
{
    /// <summary>
    /// A previsão de consumo de cada item ativo (Compras, Gerente v2): o saldo de hoje e a média de
    /// saída recente. A conta mora em <see cref="PrevisaoDoEstoque"/>; aqui só se juntam os movimentos,
    /// numa leitura só, filtrada no banco até <paramref name="hoje"/>.
    /// </summary>
    public async Task<IReadOnlyList<PrevisaoDeConsumo>> PrevisaoDeConsumoAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var saldos = await SaldosAsync(somenteAtivos: true, ct);
        if (saldos.Count == 0) return [];
        var porItem = (await _repo.MovimentosNoPeriodoAsync(DateOnly.MinValue, hoje, ct)).ToLookup(m => m.ItemEstoqueId);
        return saldos.Select(s => PrevisaoDoEstoque.Calcular(s, porItem[s.ItemId], hoje)).ToList();
    }
}
