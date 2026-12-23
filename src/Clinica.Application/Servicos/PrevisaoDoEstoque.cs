using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Um item com o consumo médio recente e a previsão de quando o saldo acaba (Gerente v2, Compras,
/// 18/12/2026). <see cref="DiasAteAcabar"/> nulo = sem previsão: o item não teve saída na janela, ou
/// o histórico dele é curto demais para virar média.
/// </summary>
public sealed record PrevisaoDeConsumo(SaldoItemEstoque Item, decimal ConsumoPorDia, int? DiasAteAcabar)
{
    /// <summary>Consumo médio de 30 dias, a unidade em que quem compra pensa ("200 un por mês").</summary>
    public decimal ConsumoPorMes => Math.Round(ConsumoPorDia * 30m, 1, MidpointRounding.AwayFromZero);

    /// <summary>Acaba dentro da janela de alerta pelo consumo médio.</summary>
    public bool AcabaLogo => DiasAteAcabar is { } d && d <= PrevisaoDoEstoque.DiasDeAlerta;

    /// <summary>Entra em Compras: ativo e no mínimo, ou ativo e acabando pelo consumo.</summary>
    public bool PedeCompra => Item.Ativo && (Item.AbaixoDoMinimo || AcabaLogo);
}

/// <summary>
/// A previsão de consumo do estoque: o que vai acabar antes de bater no mínimo. O mínimo sozinho só
/// avisa quando o saldo JÁ caiu; o item sem mínimo configurado nunca avisa. Pela média de saída dos
/// últimos <see cref="DiasDeConsumo"/> dias, a clínica vê com antecedência o que comprar.
///
/// Só a SAÍDA conta como consumo (rotina e sessão). Perda e acerto de inventário não se repetem por
/// ritmo — usá-los na média faria uma quebra isolada parecer consumo. Pura, com teste
/// (<c>PrevisaoDoEstoqueTests</c>); o serviço só junta os movimentos.
/// </summary>
public static class PrevisaoDoEstoque
{
    /// <summary>A janela da média de consumo.</summary>
    public const int DiasDeConsumo = 90;

    /// <summary>Acabar em até estes dias pede compra.</summary>
    public const int DiasDeAlerta = 30;

    /// <summary>Menos histórico que isto não vira média: dois dias de uso não dizem o ritmo do mês.</summary>
    public const int HistoricoMinimo = 14;

    /// <summary>
    /// A previsão de um item. <paramref name="movimentos"/> são os do item, de qualquer época; os
    /// posteriores a <paramref name="hoje"/> (compra lançada adiantada) não entram na média. A janela
    /// começa no primeiro movimento do item quando ele é mais novo que <see cref="DiasDeConsumo"/>
    /// dias — item cadastrado há um mês não divide o consumo por noventa.
    /// </summary>
    public static PrevisaoDeConsumo Calcular(SaldoItemEstoque item, IEnumerable<MovimentoEstoque> movimentos, DateOnly hoje)
    {
        var ate = movimentos.Where(m => m.Data <= hoje).ToList();
        if (ate.Count == 0) return new(item, 0m, null);
        var inicioDaJanela = hoje.AddDays(-(DiasDeConsumo - 1));
        var primeiro = ate.Min(m => m.Data);
        var inicio = primeiro > inicioDaJanela ? primeiro : inicioDaJanela;
        var dias = hoje.DayNumber - inicio.DayNumber + 1;
        // A saída lançada errada e estornada não foi consumo: contá-la inflava a sugestão de compra por 90 dias.
        var estornados = ate.Select(TelaDoEstoque.MovimentoEstornado).OfType<int>().ToHashSet();
        var consumo = ate.Where(m => m.Tipo == TipoMovimentoEstoque.Saida && m.Data >= inicio && !estornados.Contains(m.Id)).Sum(m => m.Quantidade);
        if (consumo <= 0m || dias < HistoricoMinimo) return new(item, 0m, null);
        var porDia = consumo / dias;
        var restam = item.Saldo <= 0m ? 0 : (int)Math.Floor(item.Saldo / porDia);
        return new(item, porDia, restam);
    }

    /// <summary>
    /// Quanto comprar: o maior entre a regra de sempre (até o máximo, ou o dobro do mínimo —
    /// <see cref="TelaDoEstoque.SugestaoDeCompra"/>) e o que cobre <see cref="DiasDeAlerta"/> × 2 dias
    /// de consumo médio. Sem a segunda parte, o item sem mínimo que está acabando teria sugestão zero.
    /// Arredonda para cima: não se compra meia unidade.
    /// </summary>
    public static decimal SugestaoDeCompra(PrevisaoDeConsumo p)
    {
        var pelaRegra = TelaDoEstoque.SugestaoDeCompra(p.Item);
        var peloConsumo = Math.Max(Math.Ceiling(p.ConsumoPorDia * DiasDeAlerta * 2) - p.Item.Saldo, 0m);
        return Math.Max(pelaRegra, peloConsumo);
    }

    /// <summary>
    /// O valor da coluna "Acaba em": "hoje", "1 dia", "12 dias" ou "—" sem previsão. Homologação 21/12/2026: a lista
    /// de compras em CSV repetia o cabeçalho na célula ("Acaba em: acaba em 10 dias"). A tela usa a MESMA frase.
    /// </summary>
    public static string AcabaEm(PrevisaoDeConsumo p) => p.DiasAteAcabar switch
    {
        null => "—",
        0 => "hoje",
        1 => "1 dia",
        { } d => $"{d} dias"
    };

    /// <summary>O que entra em Compras, do que acaba primeiro ao que só bateu no mínimo sem consumo recente.</summary>
    public static IReadOnlyList<PrevisaoDeConsumo> ParaComprar(IEnumerable<PrevisaoDeConsumo> previsoes)
        => previsoes.Where(p => p.PedeCompra)
            .OrderBy(p => p.DiasAteAcabar ?? int.MaxValue)
            .ThenBy(p => p.Item.Nome, StringComparer.CurrentCulture)
            .ToList();

    public static readonly IReadOnlyList<string> CabecalhoCsv =
        ["Item", "Unidade", "Saldo", "Mínimo", "Situação", "Consumo por mês", "Acaba em", "Sugestão de compra", "Em embalagens de compra", "Custo médio"];

    /// <summary>
    /// A lista de compras que vai ao fornecedor, com a previsão ao lado da sugestão. As colunas e as frases são as da
    /// aba Compras (Situação = <see cref="TelaDoEstoque.SituacaoDoMinimo"/>, Acaba em = <see cref="AcabaEm"/>).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> LinhasCsv(IEnumerable<PrevisaoDeConsumo> paraComprar)
        => paraComprar.Select(p =>
        {
            var sugestao = SugestaoDeCompra(p);
            return (IReadOnlyList<string>)
            [
                p.Item.Nome, p.Item.Unidade, TelaDoEstoque.Quantidade(p.Item.Saldo), TelaDoEstoque.Quantidade(p.Item.EstoqueMinimo),
                TelaDoEstoque.SituacaoDoMinimo(p.Item) ?? "—", p.ConsumoPorDia > 0m ? TelaDoEstoque.Quantidade(p.ConsumoPorMes) : "—", AcabaEm(p),
                TelaDoEstoque.Quantidade(sugestao), TelaDoEstoque.EmEmbalagens(p.Item, sugestao) ?? "—", TelaDoEstoque.CustoMedio(p.Item)
            ];
        }).ToList();
}
