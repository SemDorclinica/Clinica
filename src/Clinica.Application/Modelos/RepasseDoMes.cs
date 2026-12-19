using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>A situação do repasse de um profissional no mês, pelo ATENDIMENTO.</summary>
public enum SituacaoDoRepasseDoMes { SemRegra, SemValor, AApurar, Apurado }

/// <summary>
/// Um item do repasse do mês: um código de convênio (atendimento × tipo, ao preço da tabela) ou uma
/// sessão particular (pelo que entrou). <see cref="Regra"/> nula = nenhuma regra alcança o item;
/// <see cref="BaseDaRegra"/> é a base da regra que o alcançou.
/// </summary>
public sealed record ItemDoRepasseDoMes(
    int AtendimentoId, DateOnly Data, string Paciente, string Convenio, string Tipo,
    decimal Base, decimal Valor, string? Regra,
    string ConvenioCodigo = "", TipoCodigo? TipoCodigo = null, BaseRepasse? BaseDaRegra = null)
{
    /// <summary>Código de convênio sem preço na tabela na data: base zero não é atendimento de valor zero.</summary>
    public bool SemPreco => TipoCodigo is not null && Base <= 0m;
}

/// <summary>
/// Um profissional no repasse do mês (Gerente v2, 18/12/2026: "repasse por atendimento"). A regra é
/// escolhida ITEM A ITEM — convênio, tipo e modalidade, vigente no dia do atendimento, a mesma escolha
/// do repasse (<c>RegraDoRepasse.EscolherRegra</c>) —, porque as regras da clínica são por
/// convênio. A apuração, quando já feita, é a que vale: o valor gravado não muda.
/// </summary>
public sealed record LinhaDoRepasseDoMes(
    int ProfissionalId, string Profissional, IReadOnlyList<ItemDoRepasseDoMes> Itens, RepasseApurado? Apuracao)
{
    public int Sessoes => Itens.Select(i => i.AtendimentoId).Distinct().Count();
    public decimal Base => Itens.Sum(i => i.Base);
    public decimal Calculado => Itens.Sum(i => i.Valor);
    public int ItensSemRegra => Itens.Count(i => i.Regra is null);

    /// <summary>As sessões de convênio com código sem preço na tabela: a linha e o Apurar dizem quantas (D98).</summary>
    public int SessoesSemPreco => Itens.Where(i => i.SemPreco).Select(i => i.AtendimentoId).Distinct().Count();

    /// <summary>Das sessões sem preço, as que a regra de percentual pagaria com R$ 0,00: o Apurar recusa (D98).</summary>
    public int SessoesSemPrecoNoPercentual => Itens
        .Where(i => i.SemPreco && i.BaseDaRegra == BaseRepasse.PercentualDaReceita)
        .Select(i => i.AtendimentoId).Distinct().Count();

    public string RegraDescricao
    {
        get
        {
            if (Apuracao?.RegraDescricao is { Length: > 0 } gravada) return gravada;
            var regras = Itens.Where(i => i.Regra is not null).Select(i => i.Regra!).Distinct().ToList();
            return regras.Count switch { 0 => "—", 1 => regras[0], _ => $"{regras.Count} regras" };
        }
    }

    public SituacaoDoRepasseDoMes Situacao =>
        Apuracao is not null ? SituacaoDoRepasseDoMes.Apurado
        : Itens.Count > 0 && ItensSemRegra == Itens.Count ? SituacaoDoRepasseDoMes.SemRegra
        : Calculado <= 0m ? SituacaoDoRepasseDoMes.SemValor
        : SituacaoDoRepasseDoMes.AApurar;

    /// <summary>O que a clínica deve a este profissional pelo mês: o apurado, ou o calculado enquanto não apurou.</summary>
    public decimal Valor => Apuracao?.Valor ?? Calculado;

    public bool PodeApurar => Situacao == SituacaoDoRepasseDoMes.AApurar;
}

public sealed record ResumoDoRepasseDoMes(decimal Total, decimal Apurado, decimal AApurar, int Sessoes, int SemRegra);

public static class ContaDoRepasseDoMes
{
    /// <summary>
    /// O valor do item pela regra. Fixo: uma vez por SESSÃO quando os itens dela caem na MESMA regra
    /// (acupuntura + eletro numa regra geral pagam uma vez); regras diferentes pagam cada uma.
    /// Percentual: sobre a base do item.
    /// </summary>
    public static decimal Valor(RegraRepasse regra, decimal baseDoItem, bool fixoJaPagoNaSessao)
        => regra.Base == BaseRepasse.ValorPorAtendimento
            ? fixoJaPagoNaSessao ? 0m : Math.Round(regra.ValorPorAtendimento ?? 0m, 2, MidpointRounding.AwayFromZero)
            : Math.Round(baseDoItem * (regra.Percentual ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero);

    public static ResumoDoRepasseDoMes Resumir(IReadOnlyList<LinhaDoRepasseDoMes> linhas) => new(
        linhas.Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.Apurado).Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.AApurar).Sum(l => l.Valor),
        linhas.Sum(l => l.Sessoes),
        linhas.Count(l => l.ItensSemRegra > 0 && l.Situacao != SituacaoDoRepasseDoMes.Apurado));

    /// <summary>O aviso da linha: "1 sessão de convênio sem preço na tabela" (D98).</summary>
    public static string SemPreco(int sessoes)
        => sessoes == 1 ? "1 sessão de convênio sem preço na tabela" : $"{sessoes} sessões de convênio sem preço na tabela";

    /// <summary>
    /// A recusa do Apurar, dita também na tela antes dele: a regra de percentual sobre um código sem preço
    /// pagaria R$ 0,00, e a apuração fecha o mês do profissional (D98).
    /// </summary>
    public static string MensagemSemPrecoNoPercentual(int sessoes)
        => (sessoes == 1 ? "1 sessão de convênio está sem preço" : $"{sessoes} sessões de convênio estão sem preço")
           + " na Tabela de preço, e a regra de percentual pagaria R$ 0,00 por "
           + (sessoes == 1 ? "ela" : "elas") + ". Cadastre o preço antes de apurar.";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static readonly IReadOnlyList<string> CabecalhoCsv =
        ["Profissional", "Data", "Paciente", "Convênio", "Tipo", "Base", "Regra", "Repasse", "Situação"];

    /// <summary>
    /// A planilha do repasse do mês: uma linha por item (o que se confere com o profissional) e, depois
    /// dos itens de cada um, a linha "Total" com as sessões e o valor que a clínica deve — o APURADO
    /// quando a apuração existe (o gravado manda, mesmo que a tabela tenha mudado depois), senão o
    /// calculado. Item sem regra sai com "sem regra" e repasse zero, como na tela. Base zero é
    /// "sem preço": convênio sem preço na tabela não é atendimento de valor zero.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> LinhasCsv(IEnumerable<LinhaDoRepasseDoMes> linhas)
    {
        var saida = new List<IReadOnlyList<string>>();
        foreach (var l in linhas)
        {
            var situacao = Rotulo(l.Situacao);
            foreach (var i in l.Itens.OrderBy(i => i.Data).ThenBy(i => i.Paciente, StringComparer.CurrentCulture))
                saida.Add([l.Profissional, i.Data.ToString("dd/MM/yyyy", PtBr), i.Paciente, i.Convenio, i.Tipo,
                    i.Base > 0m ? Dinheiro(i.Base) : "sem preço", i.Regra ?? "sem regra", Dinheiro(i.Valor), situacao]);
            saida.Add([l.Profissional, "Total", $"{l.Sessoes.ToString(PtBr)} sessões", "", "",
                Dinheiro(l.Apuracao?.BaseCalculo ?? l.Base), l.RegraDescricao,
                l.Situacao == SituacaoDoRepasseDoMes.SemRegra ? "—" : Dinheiro(l.Valor), situacao]);
        }
        return saida;
    }

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);

    public static string Rotulo(SituacaoDoRepasseDoMes s) => s switch
    {
        SituacaoDoRepasseDoMes.Apurado => "Apurado",
        SituacaoDoRepasseDoMes.SemRegra => "Sem regra",
        SituacaoDoRepasseDoMes.SemValor => "Sem valor",
        _ => "A apurar"
    };

    public static string Tom(SituacaoDoRepasseDoMes s) => s switch
    {
        SituacaoDoRepasseDoMes.Apurado => "sucesso",
        SituacaoDoRepasseDoMes.SemRegra => "perigo",
        SituacaoDoRepasseDoMes.SemValor => "neutro",
        _ => "aviso"
    };
}
