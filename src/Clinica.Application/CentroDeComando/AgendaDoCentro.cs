using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

// O motor da previsão pela agenda (PrevisaoPelaAgendaService + IndicadorDePerdasService) na tela do
// centro de comando. Aqui mora o que a tela AFIRMA: os recortes da produção e os quatro números de
// perda, cada um com as linhas de origem. A tela só desenha. Os seis números do dono continuam
// vindo de VisaoExecutivaCalculo: este detalhamento NÃO os substitui.

/// <summary>Os três recortes da produção pela agenda.</summary>
public enum RecorteDaProducao { Convenio, Profissional, Procedimento }

/// <summary>
/// Uma linha de um recorte. Produzido = sessões realizadas no mês; Agendado = horários de hoje
/// até o fim do mês; Projetado = os dois (a mesma conta do cartão "Projetado"). Só o valor FIRME
/// (sessão com preço completo) entra nos totais; o resto é contado em <see cref="SemValorCompleto"/>.
/// </summary>
public sealed record LinhaDoRecorte(
    string Rotulo,
    int Produzidas,
    decimal ProduzidoFirme,
    int Agendadas,
    decimal AgendadoFirme,
    int SemValorCompleto,
    int CobertasPorPacote = 0)
{
    public decimal ProjetadoFirme => ProduzidoFirme + AgendadoFirme;
}

/// <summary>Os quatro números de perda da agenda.</summary>
public enum PerdaDoMes { Cancelados, Faltas, RecuperadasComEncaixe, OportunidadeNaoRecuperada }

/// <summary>
/// Um número de perda: quantos horários, o valor firme deles (nulo quando o número é só contagem
/// sem preço algum) e as linhas da agenda que o compõem (cada uma abre a agenda).
/// </summary>
public sealed record NumeroDePerda(
    PerdaDoMes Tipo,
    int Quantidade,
    decimal ValorFirme,
    int SemValorCompleto,
    IReadOnlyList<LinhaDaOrigem> Linhas);

/// <summary>A produção pela agenda e as perdas do mês, prontas para a tela.</summary>
public sealed record AgendaDoCentro(
    IReadOnlyDictionary<RecorteDaProducao, IReadOnlyList<LinhaDoRecorte>> Recortes,
    LinhaDoRecorte Total,
    IReadOnlyDictionary<PerdaDoMes, NumeroDePerda> Perdas,
    int Remarcacoes,
    int EmRevisao,
    /// <summary>
    /// Diferença entre o produzido firme do detalhamento e o cartão "Produzido" (o número oficial).
    /// Zero = batem. Diferente de zero, a tela diz quanto: o detalhamento soma só sessões com valor
    /// completo e fora de revisão; o cartão soma também a parte conhecida das incompletas.
    /// </summary>
    decimal DiferencaDoCartaoProduzido)
{
    public IReadOnlyList<LinhaDoRecorte> this[RecorteDaProducao r] => Recortes[r];
    public NumeroDePerda this[PerdaDoMes p] => Perdas[p];
}

public static class AgendaDoCentroCalculo
{
    public const string SemProfissional = "Sem profissional";

    /// <summary>A ordem dos pagadores que o dono acompanha; os demais vêm depois, em ordem alfabética.</summary>
    private static readonly string[] OrdemDosPagadores =
        ["Unimed Costa do Sol", "SulAmérica", "Saúde Petrobras", "Amil", "Particular"];

    /// <summary>O rótulo do pagador na tela (o motor agrupa pela família; a tela diz o nome do dono).</summary>
    public static string RotuloDoPagador(string grupo) => grupo switch
    {
        "Unimed" => "Unimed Costa do Sol",
        "Petrobras" => "Saúde Petrobras",
        _ when string.Equals(grupo.Replace(" ", ""), "SulAmérica", StringComparison.OrdinalIgnoreCase)
               || string.Equals(grupo.Replace(" ", ""), "SulAmericaSaúde", StringComparison.OrdinalIgnoreCase)
               || string.Equals(grupo.Replace(" ", ""), "SulAméricaSaúde", StringComparison.OrdinalIgnoreCase) => "SulAmérica",
        _ => grupo,
    };

    public static AgendaDoCentro Montar(PrevisaoDoMes previsao, IndicadorDePerdas perdas,
        IReadOnlyDictionary<int, string> profissionais, decimal produzidoDoCartao)
    {
        ArgumentNullException.ThrowIfNull(previsao);
        ArgumentNullException.ThrowIfNull(perdas);
        ArgumentNullException.ThrowIfNull(profissionais);

        string NomeDoProfissional(int? id) =>
            id is int i && profissionais.TryGetValue(i, out var nome) && !string.IsNullOrWhiteSpace(nome) ? nome
            : id is int j ? $"Profissional nº {j}" : SemProfissional;

        var contam = previsao.Linhas.Where(l => l.Estado is EstadoNaPrevisao.Produzido or EstadoNaPrevisao.Projetado).ToList();
        var recortes = new Dictionary<RecorteDaProducao, IReadOnlyList<LinhaDoRecorte>>
        {
            [RecorteDaProducao.Convenio] = Agrupar(contam, l => RotuloDoPagador(l.Pagador), OrdemDePagador),
            [RecorteDaProducao.Profissional] = Agrupar(contam, l => NomeDoProfissional(l.ProfissionalId), OrdemSemProfissionalPorUltimo),
            [RecorteDaProducao.Procedimento] = Agrupar(contam, l => l.Procedimento, r => (0, r)),
        };
        var total = Somar("Total", contam);

        var origem = perdas.Perdas.OrderBy(p => p.Data).ThenBy(p => p.AgendamentoId).ToList();
        LinhaDaOrigem Linha(PerdaDaAgenda p) => new(
            p.Data,
            p.Motivo == StatusAgendamento.Faltou ? "Falta" : "Cancelado",
            p.RecuperadaPorEncaixeId is int e ? $"Horário nº {p.AgendamentoId} · ocupado pelo encaixe nº {e}" : $"Horário nº {p.AgendamentoId}",
            RotuloDoPagador(p.Pagador),
            p.Valor.Total,
            p.Valor.Total is null ? string.Join("; ", p.Valor.Pendencias.Distinct()) is { Length: > 0 } t ? t : "sem valor completo" : null,
            VisaoExecutivaCalculo.DestinoAgenda);
        NumeroDePerda Numero(PerdaDoMes tipo, IEnumerable<PerdaDaAgenda> lista)
        {
            var l = lista.ToList();
            return new NumeroDePerda(tipo, l.Count, l.Where(p => p.Valor.Total is not null).Sum(p => p.Valor.Total!.Value),
                l.Count(p => p.Valor.Total is null), l.Select(Linha).ToList());
        }
        var numeros = new Dictionary<PerdaDoMes, NumeroDePerda>
        {
            [PerdaDoMes.Cancelados] = Numero(PerdaDoMes.Cancelados, origem.Where(p => p.Motivo == StatusAgendamento.Cancelado)),
            [PerdaDoMes.Faltas] = Numero(PerdaDoMes.Faltas, origem.Where(p => p.Motivo == StatusAgendamento.Faltou)),
            [PerdaDoMes.RecuperadasComEncaixe] = Numero(PerdaDoMes.RecuperadasComEncaixe, origem.Where(p => p.RecuperadaPorEncaixeId is not null)),
            [PerdaDoMes.OportunidadeNaoRecuperada] = Numero(PerdaDoMes.OportunidadeNaoRecuperada, origem.Where(p => p.RecuperadaPorEncaixeId is null)),
        };

        return new AgendaDoCentro(recortes, total, numeros, perdas.Remarcacoes, previsao.EmRevisao.Count(),
            total.ProduzidoFirme - produzidoDoCartao);
    }

    private static (int, string) OrdemDePagador(string rotulo)
    {
        var i = Array.IndexOf(OrdemDosPagadores, rotulo);
        return (i >= 0 ? i : rotulo == "A definir" ? int.MaxValue : OrdemDosPagadores.Length, rotulo);
    }

    private static (int, string) OrdemSemProfissionalPorUltimo(string rotulo) => (rotulo == SemProfissional ? 1 : 0, rotulo);

    private static IReadOnlyList<LinhaDoRecorte> Agrupar(IEnumerable<LinhaDaPrevisao> linhas, Func<LinhaDaPrevisao, string> chave,
        Func<string, (int, string)> ordem) =>
        linhas.GroupBy(chave)
            .Select(g => Somar(g.Key, g))
            .OrderBy(r => ordem(r.Rotulo).Item1)
            .ThenBy(r => ordem(r.Rotulo).Item2, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), true))
            .ToList();

    /// <summary>As somas são as do motor (<see cref="PrevisaoPelaAgendaService.Agregar"/>): sessão coberta por pacote não soma de novo.</summary>
    private static LinhaDoRecorte Somar(string rotulo, IEnumerable<LinhaDaPrevisao> linhas)
    {
        var l = linhas.ToList();
        var produzido = PrevisaoPelaAgendaService.Agregar(rotulo, l.Where(x => x.Estado == EstadoNaPrevisao.Produzido));
        var agendado = PrevisaoPelaAgendaService.Agregar(rotulo, l.Where(x => x.Estado == EstadoNaPrevisao.Projetado));
        return new LinhaDoRecorte(rotulo, produzido.Sessoes, produzido.ValorFirme, agendado.Sessoes, agendado.ValorFirme,
            produzido.SessoesParciais + produzido.SessoesPendentes + agendado.SessoesParciais + agendado.SessoesPendentes,
            produzido.CobertasPorPacote + agendado.CobertasPorPacote);
    }
}
