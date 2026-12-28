using System.Globalization;
using Clinica.Application.Servicos;

namespace Clinica.Application.Modelos;

/// <summary>Por onde a tabela de Indicadores e metas agrupa as sessões.</summary>
public enum RecorteDosIndicadores { Tipo, Profissional, Convenio }

/// <summary>O grupo da sessão num recorte: a chave casa, o nome aparece.</summary>
public sealed record GrupoDaSessao(string Chave, string Nome);

/// <summary>
/// Uma sessão realizada (<see cref="ProducaoPeloAtendimento.ContaComoSessao"/>) com o que ela produziu, o que sobrou
/// dela e o grupo em cada recorte. <see cref="Margem"/> é nula quando a sessão não tem receita ainda.
/// </summary>
public sealed record SessaoNoRecorte(
    DateOnly Dia, decimal Producao, bool SemPreco, decimal? Margem,
    GrupoDaSessao Tipo, GrupoDaSessao Profissional, GrupoDaSessao Pagador)
{
    public GrupoDaSessao Grupo(RecorteDosIndicadores r) => r switch
    {
        RecorteDosIndicadores.Tipo => Tipo,
        RecorteDosIndicadores.Profissional => Profissional,
        _ => Pagador
    };
}

/// <summary>
/// Uma linha da tabela "O que vale mais". <see cref="Sessoes"/>, produção e margem são do mês inteiro; a variação compara
/// só o trecho que já passou com o mesmo trecho do mês anterior.
/// </summary>
public sealed record LinhaDoRecorte(
    string Chave, string Nome, int Sessoes, int SessoesDoTrecho, int SessoesAntes,
    decimal Producao, int SemPreco, decimal Margem, int SessoesComMargem)
{
    public double? Variacao => TendenciaAtendimentos.Variacao(SessoesDoTrecho, SessoesAntes);
    public SituacaoTendencia Situacao => TendenciaAtendimentos.Classificar(SessoesDoTrecho, SessoesAntes, MetricaTendencia.Sessoes);

    /// <summary>Produção dividida pelas sessões que têm preço. Nula sem nenhuma, nunca zero.</summary>
    public decimal? PorSessao => Sessoes - SemPreco is var n and > 0 ? Math.Round(Producao / n, 2) : null;

    public decimal? MargemPorSessao => SessoesComMargem > 0 ? Math.Round(Margem / SessoesComMargem, 2) : null;
}

/// <summary>
/// As sessões do mês e as do mesmo trecho do mês anterior, prontas para agrupar (dez/2026). Pura: trocar o recorte na
/// tela não lê o banco de novo, e os três recortes somam o mesmo total.
/// </summary>
public sealed record PainelPorRecorte(
    DateOnly Mes, DateOnly Ate, DateOnly InicioAnterior, DateOnly FimAnterior,
    IReadOnlyList<SessaoNoRecorte> DoMes, IReadOnlyList<SessaoNoRecorte> DoTrechoAnterior)
{
    /// <summary>O mês escolhido ainda não começou: não há o que medir.</summary>
    public bool NaoComecou { get; init; }

    public LinhaDoRecorte Total => Linha("", "Total", DoMes, DoTrechoAnterior);

    /// <summary>Do que mais produziu para o que menos produziu; no empate, pelo nome.</summary>
    public IReadOnlyList<LinhaDoRecorte> Linhas(RecorteDosIndicadores recorte)
    {
        var agora = DoMes.ToLookup(s => s.Grupo(recorte).Chave, StringComparer.OrdinalIgnoreCase);
        var antes = DoTrechoAnterior.ToLookup(s => s.Grupo(recorte).Chave, StringComparer.OrdinalIgnoreCase);
        return agora.Select(g => g.Key).Concat(antes.Select(g => g.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(chave => Linha(chave, agora[chave].Concat(antes[chave]).First().Grupo(recorte).Nome, agora[chave].ToList(), antes[chave].ToList()))
            .OrderByDescending(l => l.Producao).ThenByDescending(l => l.Sessoes)
            .ThenBy(l => l.Nome, StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), true))
            .ToList();
    }

    private LinhaDoRecorte Linha(string chave, string nome, IReadOnlyList<SessaoNoRecorte> agora, IReadOnlyList<SessaoNoRecorte> antes)
        => new(chave, nome, agora.Count, agora.Count(s => s.Dia <= Ate), antes.Count,
            agora.Sum(s => s.Producao), agora.Count(s => s.SemPreco),
            agora.Sum(s => s.Margem ?? 0m), agora.Count(s => s.Margem is not null));
}

/// <summary>As frases e o CSV de Indicadores e metas.</summary>
public static class PainelPorRecorteNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static readonly IReadOnlyList<RecorteDosIndicadores> Recortes =
        [RecorteDosIndicadores.Tipo, RecorteDosIndicadores.Profissional, RecorteDosIndicadores.Convenio];

    public static string Nome(RecorteDosIndicadores r) => r switch
    {
        RecorteDosIndicadores.Tipo => "Tipo de atendimento",
        RecorteDosIndicadores.Profissional => "Profissional",
        _ => "Convênio"
    };

    /// <summary>"Comparado com 01/11 a 21/11, o mesmo trecho do mês anterior."</summary>
    public static string Comparacao(PainelPorRecorte p)
        => p.NaoComecou ? "O mês ainda não começou."
           : $"Comparado com {p.InicioAnterior.ToString("dd/MM", PtBr)} a {p.FimAnterior.ToString("dd/MM", PtBr)}, o mesmo trecho do mês anterior.";

    /// <summary>Tipo e profissional viram meta. Convênio, não: a meta não tem esse recorte.</summary>
    public static bool AceitaMeta(RecorteDosIndicadores r, LinhaDoRecorte l) => r != RecorteDosIndicadores.Convenio && l.Chave.Length > 0;

    public static string Referencia(LinhaDoRecorte l)
        => $"No mês: {Sessoes(l.Sessoes)} · no mesmo trecho do mês anterior: {Sessoes(l.SessoesAntes)}.";

    private static string Sessoes(int n) => n == 1 ? "1 sessão" : $"{n.ToString("N0", PtBr)} sessões";

    /// <summary>"3 sessões sem preço", para a produção não parecer menor sem motivo. Nula quando todas têm.</summary>
    public static string? SemPreco(LinhaDoRecorte l)
        => l.SemPreco == 0 ? null : $"{Sessoes(l.SemPreco)} sem preço, fora da produção";

    /// <summary>"7,1% no mês anterior", ou por que não há comparação.</summary>
    public static string FaltasAntes(IndicadoresAgenda anterior)
        => anterior.Fechados == 0 ? "sem base no mês anterior" : $"{Faltas(anterior)} no mesmo trecho do mês anterior";

    /// <summary>"6,2%", ou "—" quando nenhum horário chegou ao fim: 0% diria que ninguém faltou.</summary>
    public static string Faltas(IndicadoresAgenda a) => a.Fechados == 0 ? "—" : a.TaxaNoShow.ToString("0.#", PtBr) + "%";

    public static IReadOnlyList<string> CabecalhoDoCsv(bool comMargem) => comMargem
        ? ["Recorte", "Grupo", "Sessões", "Variação", "Situação", "Produção", "Sem preço", "Por sessão", "Margem por sessão"]
        : ["Recorte", "Grupo", "Sessões", "Variação", "Situação", "Produção", "Sem preço", "Por sessão"];

    /// <summary>Os três recortes num arquivo só, cada linha dizendo o seu.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Csv(PainelPorRecorte p, bool comMargem)
        => Recortes.SelectMany(r => p.Linhas(r).Select(l =>
        {
            List<string> colunas = [Nome(r), l.Nome, l.Sessoes.ToString(PtBr), TendenciaNaTela.Variacao(l.Variacao), TendenciaNaTela.Rotulo(l.Situacao),
                l.Producao.ToString("C", PtBr), l.SemPreco.ToString(PtBr), l.PorSessao?.ToString("C", PtBr) ?? "—"];
            if (comMargem) colunas.Add(l.MargemPorSessao?.ToString("C", PtBr) ?? "—");
            return (IReadOnlyList<string>)colunas;
        })).ToList();
}
