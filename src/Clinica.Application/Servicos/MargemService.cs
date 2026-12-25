using Clinica.Application.Abstracoes;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Uma sessão realizada, com o que ela trouxe e o que ela custou.</summary>
public sealed record SessaoParaMargem(
    int AtendimentoId,
    string Profissional,
    string Modalidade,
    string Pagador,
    decimal Receita,
    decimal Deducoes,
    decimal Insumo,
    bool InsumoIncompleto,
    decimal Repasse,
    bool TemReceita)
{
    /// <summary>O que sobra da sessão: receita menos taxa e imposto, insumo e repasse.</summary>
    public decimal Margem => Receita - Deducoes - Insumo - Repasse;
}

/// <summary>Uma linha da tabela de margem (por modalidade, profissional ou pagador).</summary>
public sealed record LinhaMargem(
    string Nome,
    int Sessoes,
    int SessoesComReceita,
    decimal Receita,
    decimal Deducoes,
    decimal Insumo,
    decimal Repasse)
{
    public decimal Margem => Receita - Deducoes - Insumo - Repasse;

    /// <summary>A margem média das sessões que TÊM receita. Nula sem nenhuma — nunca zero.</summary>
    public decimal? MargemPorSessao => SessoesComReceita > 0 ? Math.Round(Margem / SessoesComReceita, 2) : null;

    /// <summary>O que sobra de cada real que entrou. Nula sem receita.</summary>
    public double? FracaoDaReceita => Receita > 0m ? (double)(Margem / Receita) : null;
}

/// <summary>A margem do período, nos três recortes, e o que ficou de fora dela.</summary>
public sealed record MargemDoPeriodo(
    DateOnly Inicio,
    DateOnly Fim,
    LinhaMargem Total,
    IReadOnlyList<LinhaMargem> PorModalidade,
    IReadOnlyList<LinhaMargem> PorProfissional,
    IReadOnlyList<LinhaMargem> PorPagador,
    int SessoesSemReceita,
    int SessoesComInsumoIncompleto);

/// <summary>
/// A margem por sessão (out/2026, etapa "Produção e margem" do Gerente): quanto sobra de cada
/// sessão depois da taxa, do imposto, do insumo e do repasse — por modalidade, profissional e
/// pagador. Não recalcula nada que outro serviço já calcula: a receita e o repasse são os itens do
/// Repasse do mês (<see cref="RepasseService.DoMesAsync"/>: convênio pela tabela, particular pelo que
/// entrou — dez/2026, "sempre atendimento"), o insumo é o do <see cref="EstoqueService"/>.
///
/// Sessão sem receita (convênio sem preço na tabela, particular ainda não pago) fica
/// FORA da margem e é contada à parte: entrar com receita zero e custo cheio daria uma margem
/// negativa que não aconteceu.
/// </summary>
public sealed class MargemService(IClinicaRepositorio repo, EstoqueService estoque, RepasseService repasse)
{
    public async Task<MargemDoPeriodo> CalcularAsync(DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        if (fim < inicio) (inicio, fim) = (fim, inicio);
        return MargemNaTela.Montar(inicio, fim, await SessoesAsync(inicio, fim, ct));
    }

    /// <summary>
    /// Cada sessão do período com o que sobrou dela. Indicadores e metas agrupa daqui (pela chave da tendência) e chega à
    /// mesma margem desta tela, sem casar linha por nome.
    /// </summary>
    public async Task<IReadOnlyList<SessaoParaMargem>> SessoesAsync(DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        // D38: as MESMAS sessões da DRE, da Mesa, dos Indicadores e do Repasse do mês, de uma leitura só; a
        // sessão sem horário na agenda entra como "Sem profissional", em vez de sumir da margem.
        var sessoesDoPeriodo = await ProducaoPeloAtendimento.SessoesAsync(repo, inicio, fim, ct: ct);
        var ids = sessoesDoPeriodo.Select(s => s.Atendimento.Id).ToList();

        var lancamentos = ids.Count == 0 ? [] : await repo.LancamentosDosAtendimentosAsync(ids, ct);
        var deducoes = lancamentos
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null)
            .GroupBy(l => l.AtendimentoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => (l.ValorTaxa ?? 0m) + (l.ValorImposto ?? 0m)));

        var insumo = (await estoque.CustosDeSessaoAsync(inicio, fim, ct)).ToDictionary(c => c.AtendimentoId);

        // Receita e repasse pelo ATENDIMENTO (18/12/2026): os itens do Repasse do mês — convênio ao preço
        // da tabela, particular pelo que entrou, e o repasse de cada item pela regra que o alcança. Sem
        // rateio: cada sessão leva o repasse que ela mesma gerou.
        var itens = new Dictionary<int, (decimal Base, decimal Repasse)>();
        for (var mes = new DateOnly(inicio.Year, inicio.Month, 1); mes <= fim; mes = mes.AddMonths(1))
            foreach (var linha in await repasse.DoMesAsync(mes, ct))
                foreach (var item in linha.Itens.Where(x => x.Data >= inicio && x.Data <= fim))
                {
                    // A guia que o fechamento do mês dela não alcançou (D250) e a particular paga depois dele (D290) contam
                    // inteiras no mês da sessão, a receita e o repasse; no mês em que o repasse entra não contam de novo.
                    if (item.DeOutroMes || item.SoNoFechamento) continue;
                    itens.TryGetValue(item.AtendimentoId, out var soma);
                    // D293: a receita é a de hoje, como na DRE, mesmo quando o fechamento gravou outra; o repasse é o gravado.
                    itens[item.AtendimentoId] = (soma.Base + (item.BaseDeHoje ?? item.Base) + item.BaseNoOutroRepasse,
                        soma.Repasse + item.Valor + item.ValorNoOutroRepasse);
                }

        var sessoes = new List<SessaoParaMargem>();
        foreach (var (a, h) in sessoesDoPeriodo)
        {
            var id = a.Id;
            var temReceita = itens.TryGetValue(id, out var it) && it.Base > 0m;
            insumo.TryGetValue(id, out var custo);
            sessoes.Add(new SessaoParaMargem(
                id,
                h?.Profissional?.Rotulo ?? "Sem profissional",
                CatalogoModalidades.Nome(h?.ModalidadeCodigo ?? (h?.ModalidadePrevista ?? a.Modalidade).ToString()),
                // D289: quem PAGA a sessão, pela mesma pergunta da DRE; a particular de quem tem plano não é do convênio.
                SessaoParticular.Eh(a.Paciente, a.Particular) ? "Particular" : a.Paciente?.ConvenioNome ?? "Sem convênio",
                temReceita ? it.Base : 0m,
                temReceita ? deducoes.GetValueOrDefault(id) : 0m,
                custo?.Custo ?? 0m,
                custo is { Completo: false },
                temReceita ? it.Repasse : 0m,
                temReceita));
        }

        return sessoes;
    }
}

/// <summary>A conta da margem, pura: o que a tela mostra sai daqui.</summary>
public static class MargemNaTela
{
    private static readonly System.Globalization.CultureInfo PtBr = new("pt-BR");

    /// <summary>"38%" — ou "—" quando não houve receita (0% diria que entrou e não sobrou nada).</summary>
    public static string Percentual(double? fracao) => fracao is { } f ? f.ToString("P0", PtBr) : "—";

    /// <summary>A frase de cima da tabela: quantas sessões entraram na conta e de que período.</summary>
    public static string ResumoDoPeriodo(MargemDoPeriodo m)
    {
        var t = m.Total;
        if (t.Sessoes == 0) return "Nenhuma sessão realizada no período.";
        var com = t.SessoesComReceita == 1 ? "1 sessão com receita" : $"{t.SessoesComReceita} sessões com receita";
        return t.SessoesComReceita == t.Sessoes
            ? $"{com} entre {m.Inicio:dd/MM} e {m.Fim:dd/MM}."
            : $"{com} de {t.Sessoes} realizadas entre {m.Inicio:dd/MM} e {m.Fim:dd/MM}.";
    }

    /// <summary>
    /// O que ficou FORA da margem, dito por extenso. Nulo quando nada ficou: frase que diz
    /// "zero sessões sem receita" em todo mês ensina a não ler o rodapé.
    /// </summary>
    public static string? ForaDaMargem(MargemDoPeriodo m)
    {
        var partes = new List<string>();
        if (m.SessoesSemReceita > 0)
            partes.Add(m.SessoesSemReceita == 1
                ? "1 sessão realizada ainda não tem receita (convênio sem preço na tabela ou particular em aberto) e ficou fora da conta"
                : $"{m.SessoesSemReceita} sessões realizadas ainda não têm receita (convênio sem preço na tabela ou particular em aberto) e ficaram fora da conta");
        if (m.SessoesComInsumoIncompleto > 0)
            partes.Add(m.SessoesComInsumoIncompleto == 1
                ? "1 sessão usou insumo sem custo cadastrado — a margem dela está um pouco acima da real"
                : $"{m.SessoesComInsumoIncompleto} sessões usaram insumo sem custo cadastrado — a margem delas está um pouco acima da real");
        return partes.Count == 0 ? null : string.Join(". ", partes) + ".";
    }

    public static MargemDoPeriodo Montar(DateOnly inicio, DateOnly fim, IReadOnlyList<SessaoParaMargem> sessoes)
    {
        // Só as sessões com receita entram na margem; as outras são contadas à parte.
        var comReceita = sessoes.Where(s => s.TemReceita).ToList();

        LinhaMargem Linha(string nome, IEnumerable<SessaoParaMargem> grupo)
        {
            var g = grupo.ToList();
            var r = g.Where(s => s.TemReceita).ToList();
            return new LinhaMargem(nome, g.Count, r.Count,
                r.Sum(s => s.Receita), r.Sum(s => s.Deducoes), r.Sum(s => s.Insumo), r.Sum(s => s.Repasse));
        }

        IReadOnlyList<LinhaMargem> Por(Func<SessaoParaMargem, string> chave) => sessoes
            .GroupBy(chave)
            .Select(g => Linha(g.Key, g))
            .OrderByDescending(l => l.Margem)
            .ThenBy(l => l.Nome, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), false))
            .ToList();

        return new MargemDoPeriodo(inicio, fim,
            Linha("Clínica", sessoes),
            Por(s => s.Modalidade), Por(s => s.Profissional), Por(s => s.Pagador),
            sessoes.Count - comReceita.Count,
            comReceita.Count(s => s.InsumoIncompleto));
    }
}
