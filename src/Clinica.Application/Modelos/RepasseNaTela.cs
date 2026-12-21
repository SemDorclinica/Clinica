using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

// ============================================================================================
// O QUE A TABELA DE REPASSE AFIRMA — "Repasse médico" (as regras, no Gerente e no Financeiro).
// A tela "Repasses" por guia recebida saiu inteira em 18/12/2026 (direção: "nada se baseia por
// guia"); o repasse é o Repasse do mês, pelo atendimento (RepasseService.DoMesAsync).
//
// Razor não decide: as frases e a situação de cada regra moram aqui, puras e com teste
// (RepasseNaTelaTests).
//
// Dinheiro e data em pt-BR FIXO: a tela roda no Windows da clínica e na prévia em Linux, onde a
// cultura do processo é a invariante.
// ============================================================================================

/// <summary>Uma linha da tabela de repasse ("Repasse médico"), já escrita.</summary>
public sealed record LinhaDaRegraRepasse(
    RegraRepasse Regra,
    string Profissional,
    string Convenio,
    string TipoGuia,
    string Modalidade,
    string Valor,
    string Vigencia,
    string Situacao,
    /// <summary>Tom do selo: sucesso (vale hoje), info (começa depois), neutro (encerrada/desativada).</summary>
    string Tom,
    bool ValendoHoje);

public static class RepasseNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string TodosOsProfissionais = "Todos os profissionais";
    public const string TodosOsConvenios = "Todos os convênios";

    // ==================== Tabela de repasse (regras) ====================

    /// <summary>A unidade de uma regra na tela: a "sessão" (o atendimento realizado) — nada se conta por guia.</summary>
        public const string UnidadeDaSessao = "sessão";

    public static LinhaDaRegraRepasse LinhaDe(RegraRepasse r, DateOnly hoje, string unidade = UnidadeDaSessao)
    {
        var (situacao, tom) = SituacaoDaRegra(r, hoje);
        return new LinhaDaRegraRepasse(
            r,
            r.Profissional?.Rotulo ?? $"Profissional {r.ProfissionalId}",
            string.IsNullOrWhiteSpace(r.ConvenioCodigo) ? TodosOsConvenios : CatalogoConvenios.NomeOuCodigo(r.ConvenioCodigo),
            r.TipoGuia is { } t ? RotulosEnum.De(t) : "Todos os tipos",
            string.IsNullOrWhiteSpace(r.ModalidadeCodigo) ? "Todas" : CatalogoModalidades.Nome(r.ModalidadeCodigo),
            ValorDaRegra(r, unidade),
            Vigencia(r.VigenteDe, r.VigenteAte),
            situacao, tom,
            r.VigenteEm(hoje));
    }

    /// <summary>"R$ 65,00 por sessão" ou "40% do valor da sessão" — como se lê na conversa com o médico.</summary>
    public static string ValorDaRegra(RegraRepasse r, string unidade = UnidadeDaSessao) => r.Base == BaseRepasse.PercentualDaReceita
        ? string.Format(PtBr, "{0:0.##}% do valor da sessão", r.Percentual ?? 0m)
        : string.Format(PtBr, "{0:C} por {1}", r.ValorPorAtendimento ?? 0m, unidade);

    public static (string Texto, string Tom) SituacaoDaRegra(RegraRepasse r, DateOnly hoje)
    {
        if (!r.Ativa) return ("Desativada", "neutro");
        // As datas já estão na coluna Vigência: o selo diz só o estado (cabe em 1024).
        if (r.VigenteAte is { } ate && ate < hoje) return ("Encerrada", "neutro");
        if (r.VigenteDe is { } de && de > hoje) return ("Ainda não vale", "info");
        return ("Vale hoje", "sucesso");
    }

    /// <summary>Ordem de leitura: médico, convênio, tipo; o que vale hoje antes do histórico.</summary>
    public static IReadOnlyList<LinhaDaRegraRepasse> Ordenar(IEnumerable<LinhaDaRegraRepasse> linhas)
    {
        var cmp = StringComparer.Create(PtBr, true);
        return linhas.OrderBy(l => l.Profissional, cmp)
            .ThenBy(l => l.Convenio == TodosOsConvenios ? 1 : 0).ThenBy(l => l.Convenio, cmp)
            .ThenBy(l => l.TipoGuia, cmp)
            .ThenBy(l => l.ValendoHoje ? 0 : 1)
            .ThenByDescending(l => l.Regra.VigenteDe ?? DateOnly.MinValue)
            .ToList();
    }

    public static IReadOnlyList<string> OpcoesDeProfissional(IEnumerable<LinhaDaRegraRepasse> linhas)
        => [TodosOsProfissionais, .. linhas.Select(l => l.Profissional).Distinct().OrderBy(n => n, StringComparer.Create(PtBr, true))];

    public static IReadOnlyList<string> OpcoesDeConvenio(IEnumerable<LinhaDaRegraRepasse> linhas)
        => [TodosOsConvenios, .. linhas.Select(l => l.Convenio).Where(c => c != TodosOsConvenios).Distinct()
            .OrderBy(n => n, StringComparer.Create(PtBr, true))];

    /// <summary>
    /// O filtro da tabela. O convênio escolhido traz também as regras de "todos os convênios"
    /// daquele médico — são elas que valem para aquele convênio quando não há uma específica.
    /// </summary>
    public static IReadOnlyList<LinhaDaRegraRepasse> Filtrar(
        IEnumerable<LinhaDaRegraRepasse> linhas, string profissional, string convenio, bool soVigentes)
        => linhas.Where(l => profissional == TodosOsProfissionais || l.Profissional == profissional)
            .Where(l => convenio == TodosOsConvenios || l.Convenio == convenio || l.Convenio == TodosOsConvenios)
            .Where(l => !soVigentes || l.ValendoHoje)
            .ToList();

    /// <summary>
    /// Por profissional, os convênios (e tipos de guia) em que ele tem guia PAGA e conciliada
    /// esperando por uma regra — lido da prévia do repasse, a mesma conta da tela de fechamento.
    /// </summary>
    /// <summary>"3 valendo hoje · 5 no total · 2 no filtro".</summary>
    public static string ResumoDaTabela(IReadOnlyCollection<LinhaDaRegraRepasse> todas, int noFiltro, bool filtroAtivo)
        => $"{todas.Count(l => l.ValendoHoje).ToString(PtBr)} valendo hoje · {Plural(todas.Count, "regra", "regras")} no total"
           + (filtroAtivo ? $" · {noFiltro.ToString(PtBr)} no filtro" : "");

    public static string PerguntaDeDesativar(LinhaDaRegraRepasse l)
        => $"Desativar a regra de {l.Profissional} ({l.Convenio} · {l.TipoGuia} · {l.Valor})? Ela deixa de pagar as sessões que ainda não "
           + "foram apuradas; o que já foi apurado não muda. Dá para reativar depois.";

    /// <summary>A pergunta do reajuste, que deixa claro o que ele NÃO muda.</summary>
    public static string ExplicacaoDoReajuste(RegraRepasse r, DateOnly aPartirDe, string unidade = UnidadeDaSessao)
        => $"A regra atual ({ValorDaRegra(r, unidade)}) passa a valer até {Data(aPartirDe.AddDays(-1))} e a nova começa em {Data(aPartirDe)}. "
           + "O que já foi apurado não muda.";

    // ==================== apoio ====================

    /// <summary>"a partir de 01/09/2026", "até …", "01/09/2026 a 30/09/2026" ou "sempre".</summary>
    public static string Vigencia(DateOnly? de, DateOnly? ate) => (de, ate) switch
    {
        (null, null) => "sempre",
        ({ } d, null) => $"a partir de {Data(d)}",
        (null, { } a) => $"até {Data(a)}",
        var (d, a) => $"{Data(d!.Value)} a {Data(a!.Value)}"
    };

    private static string Data(DateOnly d) => d.ToString("dd/MM/yyyy", PtBr);
    private static string Plural(int n, string um, string varios) => $"{n.ToString(PtBr)} {(n == 1 ? um : varios)}";
}
