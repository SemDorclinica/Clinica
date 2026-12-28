using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// Uma linha de fornecedor: o que está em aberto com ele, o que já foi pago no ano e a última compra.
/// <see cref="VencidoDesde"/> é o vencimento mais antigo que passou sem pagar — quando tudo está
/// vencido, é a data que a coluna mostra no lugar do "próximo".
/// </summary>
public sealed record FornecedorNaTela(
    string Nome, decimal EmAberto, decimal Vencido, int ContasEmAberto, DateOnly? ProximoVencimento,
    decimal PagoNoAno, int ContasPagasNoAno, int EntradasNoEstoque, DateOnly? UltimoMovimento,
    DateOnly? VencidoDesde = null)
{
    public bool TemVencido => Vencido > 0;
}

/// <summary>O quadro da aba Fornecedores.</summary>
public sealed record QuadroDeFornecedores(
    int Ano, IReadOnlyList<FornecedorNaTela> Fornecedores, int ContasSemFornecedor, decimal ValorSemFornecedor)
{
    public decimal EmAberto => Fornecedores.Sum(f => f.EmAberto);
    public decimal Vencido => Fornecedores.Sum(f => f.Vencido);
    public decimal PagoNoAno => Fornecedores.Sum(f => f.PagoNoAno);
}

/// <summary>
/// Fornecedores (Gerente v2, #108, etapa B item 2). NÃO há cadastro novo: o fornecedor é o nome que a
/// conta a pagar já guarda (<see cref="LancamentoFinanceiro.Contraparte"/>) e o da entrada no estoque
/// (<see cref="MovimentoEstoque.Fornecedor"/>). O nome é agrupado sem acento, caixa e espaço sobrando —
/// "Distribuidora Vida" e "distribuidora  vida" são o mesmo. O repasse ao profissional não é fornecedor
/// (a conta do repasse leva o nome dele): sai pelo nome da equipe. Dinheiro só vem das contas — a compra do
/// estoque gera a conta, e contar as duas seria contar duas vezes. Pura, com teste.
/// </summary>
public static class FornecedoresDaClinica
{
    /// <param name="saidas">Contas de SAÍDA da clínica: as pagas no ano e as em aberto (previstas), sem repetir.</param>
    /// <param name="movimentos">Movimentos do estoque no ano (só as entradas com fornecedor contam).</param>
    /// <param name="equipe">Os nomes dos profissionais: conta em nome deles é repasse, não fornecedor.</param>
    public static QuadroDeFornecedores Montar(
        int ano, IEnumerable<LancamentoFinanceiro> saidas, IEnumerable<MovimentoEstoque> movimentos,
        IEnumerable<string> equipe, DateOnly hoje)
    {
        var daEquipe = equipe.Select(Chave).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);
        var contas = saidas
            .Where(l => l.Tipo == TipoLancamento.Saida && l.Status != StatusLancamento.Cancelado)
            .GroupBy(l => l.Id).Select(g => g.First())
            .ToList();

        var abertas = contas.Where(l => l.Status == StatusLancamento.Previsto).ToList();
        var pagasNoAno = contas.Where(l => l.Status == StatusLancamento.Realizado && (l.DataPagamento ?? l.Data).Year == ano).ToList();

        var semNome = abertas.Concat(pagasNoAno).Where(l => Chave(l.Contraparte).Length == 0).ToList();

        var grupos = new Dictionary<string, Acumulado>(StringComparer.Ordinal);
        Acumulado Do(string? nome)
        {
            var k = Chave(nome);
            if (!grupos.TryGetValue(k, out var a)) grupos[k] = a = new Acumulado(nome!.Trim());
            return a;
        }

        foreach (var l in abertas.Where(l => Valido(l.Contraparte, daEquipe)))
        {
            var a = Do(l.Contraparte);
            var venc = l.DataVencimento ?? l.Data;
            a.EmAberto += l.Valor;
            a.ContasEmAberto++;
            if (venc < hoje)
            {
                a.Vencido += l.Valor;
                if (a.VencidoDesde is null || venc < a.VencidoDesde) a.VencidoDesde = venc;
            }
            else if (a.ProximoVencimento is null || venc < a.ProximoVencimento) a.ProximoVencimento = venc;
            // A conta em aberto é movimento só pela data que JÁ passou: a competência de uma conta
            // lançada para março não é "último movimento" em dezembro (a coluna mostrava data futura).
            if (l.Data <= hoje) a.Ultimo = Max(a.Ultimo, l.Data);
        }
        foreach (var l in pagasNoAno.Where(l => Valido(l.Contraparte, daEquipe)))
        {
            var a = Do(l.Contraparte);
            a.PagoNoAno += l.Valor;
            a.ContasPagas++;
            a.Ultimo = Max(a.Ultimo, l.DataPagamento ?? l.Data);
        }
        foreach (var m in movimentos.Where(m => m.Data.Year == ano && Valido(m.Fornecedor, daEquipe)))
        {
            var a = Do(m.Fornecedor);
            a.Entradas++;
            a.Ultimo = Max(a.Ultimo, m.Data);
        }

        var lista = grupos.Values
            .Select(a => new FornecedorNaTela(a.Nome, a.EmAberto, a.Vencido, a.ContasEmAberto, a.ProximoVencimento,
                a.PagoNoAno, a.ContasPagas, a.Entradas, a.Ultimo, a.VencidoDesde))
            .OrderByDescending(f => f.Vencido)
            .ThenByDescending(f => f.EmAberto)
            .ThenByDescending(f => f.PagoNoAno)
            .ThenBy(f => f.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new QuadroDeFornecedores(ano, lista, semNome.Count, semNome.Sum(l => l.Valor));
    }

    private static bool Valido(string? nome, HashSet<string> daEquipe)
    {
        var k = Chave(nome);
        return k.Length > 0 && !daEquipe.Contains(k);
    }

    private static DateOnly? Max(DateOnly? a, DateOnly b) => a is null || b > a ? b : a;

    /// <summary>A forma em que dois nomes são o mesmo fornecedor: sem acento, minúsculo e um espaço só.</summary>
    public static string Chave(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome)) return string.Empty;
        var t = nome.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sem = new string(t.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return string.Join(' ', sem.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed class Acumulado(string nome)
    {
        public string Nome { get; } = nome;
        public decimal EmAberto, Vencido, PagoNoAno;
        public int ContasEmAberto, ContasPagas, Entradas;
        public DateOnly? ProximoVencimento, Ultimo, VencidoDesde;
    }
}
