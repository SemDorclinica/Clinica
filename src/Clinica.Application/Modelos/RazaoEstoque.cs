using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>Reconstituição cronológica do estoque. Compras futuras não reprecificam consumos anteriores.</summary>
public sealed class RazaoEstoque
{
    public sealed class LoteDisponivel
    {
        public required MovimentoEstoque Entrada { get; init; }
        public decimal Quantidade { get; set; }
    }

    public List<LoteDisponivel> Lotes { get; } = [];
    public Dictionary<int, decimal?> CustosDosMovimentos { get; } = [];
    public decimal Saldo => Lotes.Sum(l => l.Quantidade);
    public decimal? CustoMedio { get; private set; }

    public static RazaoEstoque Calcular(IEnumerable<MovimentoEstoque> movimentos)
    {
        var todos = movimentos.OrderBy(m => m.Data).ThenBy(m => m.Id).ToList();
        var razao = Percorrer(todos);

        // O que foi ESTORNADO não aconteceu, e o custo médio também não pode guardá-lo: uma entrada digitada a R$ 100 no
        // lugar de R$ 1 continuava encarecendo o item depois de desfeita. O médio é o da história sem o par (movimento e
        // estorno), quando ela fecha no mesmo saldo; se alguém consumiu daquela entrada antes do estorno, fica o de antes.
        var desfeitos = new HashSet<int>();
        foreach (var m in todos)
            if (TelaDoEstoque.MovimentoEstornado(m) is { } id) { desfeitos.Add(id); desfeitos.Add(m.Id); }
        if (desfeitos.Count == 0) return razao;
        var semEles = Percorrer(todos.Where(m => !desfeitos.Contains(m.Id)));
        if (semEles.CustoMedio is { } medio && semEles.Saldo == razao.Saldo) razao.CustoMedio = medio;
        return razao;
    }

    private static RazaoEstoque Percorrer(IEnumerable<MovimentoEstoque> emOrdem)
    {
        var razao = new RazaoEstoque();
        foreach (var m in emOrdem)
        {
            var custo = m.Tipo == TipoMovimentoEstoque.Entrada ? m.CustoUnitario : m.CustoUnitario ?? razao.CustoMedio;
            razao.CustosDosMovimentos[m.Id] = custo;
            if (m.Delta > 0)
            {
                var saldo = razao.Saldo;
                razao.CustoMedio = saldo == 0 ? custo
                    : razao.CustoMedio is { } medio && custo is { } novo
                        ? Math.Round((saldo * medio + m.Quantidade * novo) / (saldo + m.Quantidade), 4)
                        : null;
                razao.Lotes.Add(new LoteDisponivel { Entrada = m, Quantidade = m.Quantidade });
            }
            else
            {
                var restante = m.Quantidade;
                // O estorno de uma entrada tira primeiro do que ela mesma pôs.
                var desfeita = TelaDoEstoque.MovimentoEstornado(m);
                // Movimentos antigos sem lote são alocados por validade e ordem de entrada.
                foreach (var lote in razao.Lotes
                    .Where(l => string.IsNullOrWhiteSpace(m.Lote) || l.Entrada.Lote == m.Lote)
                    .OrderByDescending(l => l.Entrada.Id == desfeita)
                    .ThenBy(l => l.Entrada.Validade ?? DateOnly.MaxValue).ThenBy(l => l.Entrada.Id))
                {
                    var baixa = Math.Min(restante, lote.Quantidade);
                    lote.Quantidade -= baixa;
                    restante -= baixa;
                    if (restante == 0) break;
                }
                if (razao.Saldo == 0) razao.CustoMedio = null;
            }
        }
        return razao;
    }
}
