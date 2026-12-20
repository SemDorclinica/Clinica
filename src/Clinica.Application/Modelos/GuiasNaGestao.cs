using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// Uma guia do mês como DOCUMENTO: o que a recepção ainda precisa pedir ao paciente (Pendências e o
/// cartão "a pedir" da Mesa). Nenhum valor da Gestão sai daqui — a previsão, o circuito e a apuração
/// contam ATENDIMENTOS (<see cref="AtendimentoNaPrevisao"/>), decisão da direção de dez/2026.
/// </summary>
public sealed record GuiaNaPrevisao(
    int CodigoId,
    string ConvenioCodigo,
    bool Baixada,
    decimal Recebido,
    decimal? ALancar,
    DateOnly? VencimentoLancado,
    decimal? PrecoDeTabela,
    bool Eletro = false);

/// <summary>
/// Uma guia do mês como a aba Pendências a lista: a <see cref="GuiaNaPrevisao"/> mais o que o olho
/// precisa para reconhecê-la (data, paciente, quem lançou, tipo) e o prazo de faturamento.
/// </summary>
public sealed record GuiaDetalhada(
    GuiaNaPrevisao Guia,
    DateOnly Data,
    string Paciente,
    string? LancadoPor,
    string Tipo,
    DateOnly PrazoDeFaturamento)
{
    public string Convenio => CatalogoConvenios.NomeOuCodigo(Guia.ConvenioCodigo);


    /// <summary>
    /// O valor previsto da guia, nunca inventado: o que já entrou + o lançado a receber; sem lançamento,
    /// o preço da tabela; sem preço, NULO (a guia é contada, o valor não é zero somado).
    /// </summary>
    public decimal? Previsto
    {
        get
        {
            var g = Guia;
            if (g.Recebido > 0m) return g.Recebido + (g.ALancar ?? 0m);
            var v = g.ALancar is > 0m ? g.ALancar : g.PrecoDeTabela;
            return v is > 0m ? v : null;
        }
    }

    public bool SemPreco => Previsto is null;
}

/// <summary>
/// A faixa de vencimento de um atendimento pela data prevista de recebimento (o prazo do convênio).
/// <see cref="SemPrazo"/>: o convênio não tem prazo informado, ou ele conta do envio do lote.
/// <see cref="Quitada"/>: só o que o convênio pagou além do previsto.
/// </summary>
public enum FaixaDeVencimento { SemPrazo, AVencer, De1a30, De31a60, De61Mais, Quitada }

/// <summary>Os totais de um conjunto de linhas da Previsão (D68).</summary>
public sealed record TotaisDaPrevisao(int Atendimentos, decimal Previsto, decimal Recebido, int SemPreco, decimal FaltaReceber, decimal PagoAlemDoPrevisto);

/// <summary>A tabela filtrada pela faixa, com os totais dela, e os cartões do mês inteiro (D68).</summary>
public sealed record ResumoDaPrevisao(IReadOnlyList<LinhaDaFaixa> Tabela, TotaisDaPrevisao DaTabela, TotaisDaPrevisao DoMes);

public sealed record LinhaDaFaixa(string Convenio, FaixaDeVencimento Faixa, int Atendimentos, decimal Previsto, decimal Recebido, int SemPreco)
{
    public decimal Diferenca => Previsto - Recebido;
}

/// <summary>
/// A previsão por convênio e faixa (Gerente v2, Financeiro › Convênios), pelos ATENDIMENTOS do mês ×
/// tabela — os mesmos da Mesa (<see cref="AtendimentoNaPrevisao"/>). O recebido entra depois, pelo
/// pagamento do convênio registrado pelo mês (<see cref="DemonstrativosDoMes.AplicarNaPrevisao"/>).
/// </summary>
public static class PrevisaoPorFaixa
{
    public static string Rotulo(FaixaDeVencimento f) => f switch
    {
        FaixaDeVencimento.SemPrazo => "Sem prazo",
        FaixaDeVencimento.AVencer => "A vencer",
        FaixaDeVencimento.De1a30 => "1–30 dias",
        FaixaDeVencimento.De31a60 => "31–60 dias",
        FaixaDeVencimento.De61Mais => "61+ dias",
        // D68: a faixa Quitada é só o que o convênio pagou além do previsto; não é "recebida por inteiro".
        _ => "Pago além do previsto"
    };

    /// <summary>
    /// O vazio da tabela (D113): com "Todas" marcada, o mês não teve atendimento de convênio e não adianta trocar de
    /// faixa; com uma faixa marcada, a faixa é que está vazia.
    /// </summary>
    public static (string Titulo, string Descricao) Vazio(FaixaDeVencimento? faixa) => faixa is null
        ? ("Nenhum atendimento de convênio neste mês", "Escolha outro mês para ver os atendimentos dos convênios.")
        : ("Nenhum atendimento nesta faixa", "Escolha outra faixa ou outro mês para ver os atendimentos dos convênios.");

    /// <summary>
    /// Os números da tela (D68): a faixa marcada filtra só a TABELA; os cartões são sempre do mês inteiro, para o
    /// filtro não tirar do Recebido um pagamento que entrou noutra faixa.
    /// </summary>
    public static ResumoDaPrevisao Resumir(IReadOnlyList<LinhaDaFaixa> linhas, FaixaDeVencimento? faixa)
    {
        var tabela = linhas.Where(l => faixa is null || l.Faixa == faixa).ToList();
        return new ResumoDaPrevisao(tabela, Somar(tabela), Somar(linhas));
    }

    private static TotaisDaPrevisao Somar(IReadOnlyList<LinhaDaFaixa> linhas)
    {
        var (falta, alem) = DemonstrativosDoMes.FaltaNaPrevisao(linhas);
        return new TotaisDaPrevisao(linhas.Sum(l => l.Atendimentos), linhas.Sum(l => l.Previsto), linhas.Sum(l => l.Recebido),
            linhas.Sum(l => l.SemPreco), falta, alem);
    }

    /// <summary>A faixa de um atendimento: pela data prevista de recebimento; sem data, "Sem prazo".</summary>
    public static FaixaDeVencimento Faixa(AtendimentoNaPrevisao a, DateOnly hoje)
    {
        if (a.RecebimentoPrevisto is not { } venc) return FaixaDeVencimento.SemPrazo;
        if (venc >= hoje) return FaixaDeVencimento.AVencer;
        var dias = hoje.DayNumber - venc.DayNumber;
        return dias <= 30 ? FaixaDeVencimento.De1a30 : dias <= 60 ? FaixaDeVencimento.De31a60 : FaixaDeVencimento.De61Mais;
    }

    /// <summary>Uma linha por convênio e faixa; a soma de todas é a produção pela tabela do mês.</summary>
    public static IReadOnlyList<LinhaDaFaixa> Montar(IReadOnlyList<AtendimentoNaPrevisao> atendimentos, DateOnly hoje)
        => atendimentos
            .GroupBy(a => (a.Convenio, Faixa: Faixa(a, hoje)))
            .Select(g => new LinhaDaFaixa(g.Key.Convenio, g.Key.Faixa, g.Count(),
                g.Sum(a => a.Valor), 0m, g.Count(a => a.SemPreco)))
            .OrderBy(l => l.Convenio, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.Faixa)
            .ToList();
}

/// <summary>
/// Uma etapa do circuito (atendido → com preço → convênio pagou). <paramref name="Valor"/> é o que os
/// atendimentos que CHEGARAM à etapa valem pelo atendimento × tabela (<see cref="AtendimentoNaPrevisao.Valor"/>);
/// <paramref name="ValorParaTras"/> é o que os que ficaram para trás valem — nulo quando eles não têm valor
/// honesto para somar (sem preço na tabela).
/// </summary>
public sealed record EtapaDoCircuito(string Rotulo, int Atendimentos, int FicaramParaTras, string? ChaveDaTela, string? Acao,
    decimal Valor = 0m, decimal? ValorParaTras = null)
{
    /// <summary>A etapa deixou atendimento para trás, ou dinheiro parado (o pagamento menor que a tabela).</summary>
    public bool Parou => FicaramParaTras > 0 || ValorParaTras > 0m;
}

/// <summary>O circuito do mês, em três etapas: atendido, com preço e pago pelo convênio. Nenhuma depende de guia.</summary>
public sealed record CircuitoDoMes(IReadOnlyList<EtapaDoCircuito> Etapas, int SemPreco)
{
    public EtapaDoCircuito Atendidos => Etapas[0];
    public EtapaDoCircuito ComPreco => Etapas[1];
    public EtapaDoCircuito Pagos => Etapas[2];

    /// <summary>O invariante que o teste exige: cada etapa tem no máximo os atendimentos da anterior.</summary>
    public bool Fecha => Etapas.Zip(Etapas.Skip(1), (a, b) => b.Atendimentos <= a.Atendimentos).All(x => x);

    /// <summary>D113: o mês sem atendimento de convênio não afirma "todos com preço" sobre zero atendimentos.</summary>
    public bool SemAtendimento => Atendidos.Atendimentos == 0;

    /// <summary>A nota do cartão "Com preço na tabela" (D113: nada a dizer sobre zero atendimentos).</summary>
    public string NotaDoComPreco => SemAtendimento ? "nenhum atendimento no mês"
        : ComPreco.FicaramParaTras == 0 ? "todos com preço"
        : $"{ComPreco.FicaramParaTras} sem preço, fora dos valores";

    /// <summary>O tom do cartão "Com preço na tabela": neutro sem atendimento, aviso com sem preço.</summary>
    public string TomDoComPreco => SemAtendimento ? "neutro" : ComPreco.FicaramParaTras > 0 ? "aviso" : "sucesso";

    /// <summary>A nota do cartão "Falta receber": quem ficou sem pagamento, ou o pagamento menor que a tabela.</summary>
    public string NotaDoFaltaReceber => Pagos.FicaramParaTras > 0 ? $"{Pagos.FicaramParaTras} atendimentos sem pagamento do convênio"
        : (Pagos.ValorParaTras ?? 0m) > 0m ? "o convênio pagou menos que a tabela"
        : "nada em aberto";

    /// <summary>A frase de "Etapa por etapa" (D113: no mês vazio, nenhuma; o vazio da lista já diz o que houve).</summary>
    public string? FraseDasEtapas => SemAtendimento ? null
        : SemPreco == 0 ? "Todos os atendimentos têm preço na tabela."
        : $"{SemPreco} atendimentos sem preço: contados aqui, fora dos valores.";
}

/// <summary>
/// A conferência do circuito pelo ATENDIMENTO (decisão da direção, dez/2026: nada se baseia por guia).
/// Atendido → preço inteiro na tabela → o convênio já pagou o mês (pagamento registrado em
/// Demonstrativos). O valor dos atendidos é a produção pela tabela (o atendimento com parte sem preço
/// entra com o que tem preço, como na aba Produção). Cada etapa que deixou alguém para trás leva à
/// tela que resolve.
/// </summary>
public static class ConferenciaDoCircuito
{
    public static CircuitoDoMes Montar(IReadOnlyList<AtendimentoNaPrevisao> atendimentos, IEnumerable<PagamentoDoConvenio>? pagamentos = null)
    {
        var pagaram = (pagamentos ?? []).Where(p => p.Valor > 0m).Select(p => p.ConvenioCodigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lista = atendimentos.ToList();
        var comPreco = lista.Where(a => !a.SemPreco).ToList();
        var pagos = comPreco.Where(a => pagaram.Contains(a.ConvenioCodigo)).ToList();
        static decimal Soma(IEnumerable<AtendimentoNaPrevisao> l) => l.Sum(a => a.Valor);
        var valorComPreco = Soma(comPreco);
        var valorPago = Soma(pagos);
        // Homologação da 108: o que falta receber é dinheiro, a mesma conta da Previsão (previsto pela
        // tabela menos o que o convênio pagou, por convênio, sem o que pagou além). Um pagamento
        // parcial não zera o "Falta receber" só porque o convênio registrou algum pagamento.
        var pagoPorConvenio = (pagamentos ?? []).Where(p => p.Valor > 0m)
            .GroupBy(p => p.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Valor), StringComparer.OrdinalIgnoreCase);
        var faltaReceber = comPreco.GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .Sum(g => Math.Max(0m, Soma(g) - pagoPorConvenio.GetValueOrDefault(g.Key)));
        var etapas = new List<EtapaDoCircuito>
        {
            new("Atendidos de convênio", lista.Count, 0, null, null, Soma(lista), 0m),
            new("Com preço na tabela", comPreco.Count, lista.Count - comPreco.Count, "precos-convenio", "Cadastrar o preço",
                valorComPreco, null),
            new("Convênio já pagou o mês", pagos.Count, comPreco.Count - pagos.Count, "demonstrativos-convenio", "Registrar pagamento",
                valorPago, faltaReceber)
        };
        return new CircuitoDoMes(etapas, lista.Count - comPreco.Count);
    }
}

public enum JanelaDaPendencia { Hoje, Semana, Mes }

public enum SituacaoDoPrazo { Vencida, Hoje, NoPrazo }

public sealed record PendenciaDeBaixa(GuiaDetalhada Guia, SituacaoDoPrazo Prazo, int DiasDeAtraso)
{
    /// <summary>O convênio já pagou e a guia continua sem baixa (D152: "Paga · falta a baixa").</summary>
    public bool Paga => Guia.Guia.Recebido > 0m;
}

/// <summary>
/// As pendências do mês: guias atendidas e ainda sem baixa, com o prazo de faturamento. A janela
/// (hoje, semana, mês) diz até quando o prazo vence — "hoje" inclui o que já venceu.
/// </summary>
public static class PendenciasDoMes
{
    /// <summary>
    /// D46: o cartão conta GUIAS a pedir sem preço. A Previsão tem um cartão parecido que conta
    /// ATENDIMENTOS (<see cref="DemonstrativosDoMes.RotuloSemPreco"/>): com o mesmo nome, quem
    /// compara as duas telas achava que uma delas errou.
    /// </summary>
    public const string RotuloSemPreco = "Guias sem preço";

    public static string Rotulo(JanelaDaPendencia j) => j switch
    {
        JanelaDaPendencia.Hoje => "Hoje",
        JanelaDaPendencia.Semana => "Semana",
        _ => "Mês"
    };

    public static DateOnly Limite(JanelaDaPendencia j, DateOnly hoje) => j switch
    {
        JanelaDaPendencia.Hoje => hoje,
        JanelaDaPendencia.Semana => hoje.AddDays(7),
        _ => new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(1).AddDays(-1)
    };

    /// <summary>Até onde a leitura das guias a pedir vai: o maior limite das três janelas (a semana pode passar do mês).</summary>
    public static DateOnly LimiteDaLeitura(DateOnly hoje)
    {
        var semana = Limite(JanelaDaPendencia.Semana, hoje);
        var mes = Limite(JanelaDaPendencia.Mes, hoje);
        return semana > mes ? semana : mes;
    }

    /// <summary>
    /// A lista da janela, sobre as guias de <c>PrevisaoDeRecebimentoService.GuiasAPedirAsync</c> (D152): Hoje é
    /// exatamente Faturamento › Pendências e baixas (vencidas e as que vencem hoje, de todos os meses); Semana e
    /// Mês só acrescentam as de prazo futuro, marcadas No prazo. A guia paga sem baixa continua, como "Paga ·
    /// falta a baixa" — ela também está em Pendências e baixas.
    /// </summary>
    public static IReadOnlyList<PendenciaDeBaixa> Montar(IReadOnlyList<GuiaDetalhada> guias, JanelaDaPendencia janela, DateOnly hoje)
    {
        var ate = Limite(janela, hoje);
        return guias.Where(d => !d.Guia.Baixada && d.PrazoDeFaturamento <= ate)
            .Select(d => new PendenciaDeBaixa(d,
                d.PrazoDeFaturamento < hoje ? SituacaoDoPrazo.Vencida : AindaNoPrazo(d.PrazoDeFaturamento, hoje) ? SituacaoDoPrazo.NoPrazo : SituacaoDoPrazo.Hoje,
                Math.Max(0, hoje.DayNumber - d.PrazoDeFaturamento.DayNumber)))
            .OrderBy(p => p.Guia.PrazoDeFaturamento).ThenBy(p => p.Guia.Paciente, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// A guia cujo prazo de faturamento ainda não chegou. A Mesa, a Visão geral (Semana e Mês) e o
    /// "Pendentes" dos Relatórios de guias contam essa guia; Guias › Pendências e baixas e o envelhecimento
    /// só contam a que já chegou à data (<c>CodigoFaturamento.EstaPendente</c>). Cada tela que conta mais
    /// diz quantas ainda estão no prazo (homologação do PR 108, D44: Mesa 164, Pendências e baixas 163).
    /// </summary>
    public static bool AindaNoPrazo(DateOnly prazoDeFaturamento, DateOnly hoje) => prazoDeFaturamento > hoje;

    /// <summary>Quantas guias da lista ainda estão no prazo (<see cref="AindaNoPrazo(DateOnly, DateOnly)"/>).</summary>
    public static int AindaNoPrazo(IEnumerable<PendenciaDeBaixa> lista, DateOnly hoje)
        => lista.Count(p => AindaNoPrazo(p.Guia.PrazoDeFaturamento, hoje));

    /// <summary>"1 ainda no prazo", "3 ainda no prazo"; nula quando nenhuma.</summary>
    public static string? FraseAindaNoPrazo(int n) => n <= 0 ? null : $"{n} ainda no prazo";

    /// <summary>O selo do prazo na lista (D152): a paga sem baixa diz isso antes do prazo.</summary>
    public static string FraseDoPrazo(PendenciaDeBaixa p) => p.Paga ? FrasePagaSemBaixa : p.Prazo switch
    {
        SituacaoDoPrazo.Vencida => p.DiasDeAtraso == 1 ? "1 dia de atraso" : $"{p.DiasDeAtraso} dias de atraso",
        SituacaoDoPrazo.Hoje => "Vence hoje",
        _ => $"No prazo · até {p.Guia.PrazoDeFaturamento:dd/MM}"
    };

    public const string FrasePagaSemBaixa = "Paga · falta a baixa";

    /// <summary>O chip amarelo de Faturamento › Pendências e baixas (D152): a lista só traz prazo até hoje.</summary>
    public const string ChipVenceHoje = "Vence hoje";

    public const string DicaDoChipVenceHoje =
        "A data prevista é hoje (semáforo amarelo): a guia ainda está no prazo. As de prazo futuro aparecem em Gestão › Pendências, na Semana e no Mês.";
}

public enum VisaoDaApuracao { Fila, Todos, SemPreco }

/// <summary>O rodapé de "A receber" (D95): o total pela tabela, o que entrou, o pago além do previsto e o que falta.</summary>
public sealed record RodapeDaFila(decimal Total, decimal Recebido, decimal PagoAlemDoPrevisto, decimal FaltaReceber);

/// <summary>
/// Atendimentos e apuração, uma linha por ATENDIMENTO de convênio realizado (os mesmos da Previsão e da
/// Produção pela tabela; nunca a guia). "A receber" é o atendimento cujo convênio ainda não recebeu no mês
/// o previsto pela tabela (pagamentos registrados em Demonstrativos); "Sem preço", o que tem alguma parte
/// sem preço na tabela.
/// </summary>
public static class ApuracaoDosAtendimentos
{
    public static string Rotulo(VisaoDaApuracao v) => v switch
    {
        VisaoDaApuracao.Fila => "A receber",
        VisaoDaApuracao.Todos => "Todos os atendimentos",
        _ => "Sem preço"
    };

    public static IReadOnlyList<AtendimentoNaPrevisao> Filtrar(IReadOnlyList<AtendimentoNaPrevisao> atendimentos, VisaoDaApuracao visao,
        IEnumerable<PagamentoDoConvenio>? pagamentos = null)
    {
        var quitados = visao == VisaoDaApuracao.Fila ? ConveniosQuitados(atendimentos, pagamentos) : [];
        return atendimentos.Where(a => visao switch
            {
                VisaoDaApuracao.Fila => !quitados.Contains(a.ConvenioCodigo),
                VisaoDaApuracao.SemPreco => a.SemPreco,
                _ => true
            })
            .OrderByDescending(a => a.Data).ThenBy(a => a.Paciente, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Os convênios que já receberam no mês o previsto pela tabela, com a tolerância do Demonstrativos (o
    /// Pago e o Acima do previsto de lá). O pagamento parcial não tira o convênio da fila, e quem não pagou
    /// nada fica nela, mesmo sem preço nenhum (homologação do PR 108, D95). O convênio com algum atendimento
    /// sem preço no mês também fica, pague o que pagar: sem o preço não há previsto para o pagamento cobrir,
    /// e o sem preço somava R$ 0,00 e saía da fila com qualquer pagamento (D95, como o D112).
    /// </summary>
    public static HashSet<string> ConveniosQuitados(IReadOnlyList<AtendimentoNaPrevisao> atendimentos,
        IEnumerable<PagamentoDoConvenio>? pagamentos)
    {
        var pago = PagoPorConvenio(pagamentos);
        return atendimentos.GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .Where(g => !g.Any(a => a.SemPreco)
                        && pago.TryGetValue(g.Key, out var p) && p >= g.Sum(a => a.Valor) - DemonstrativosDoMes.Tolerancia)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>O que já entrou no mês dos convênios que continuam em "A receber".</summary>
    public static decimal RecebidoNaFila(IReadOnlyList<AtendimentoNaPrevisao> fila, IEnumerable<PagamentoDoConvenio>? pagamentos)
        => Rodape(fila, pagamentos).Recebido;

    /// <summary>
    /// O rodapé de "A receber", com a conta feita convênio a convênio (homologação do PR 108, D95): o que um
    /// convênio pagou além do previsto não abate o que falta dos outros, e o que falta nunca fica negativo.
    /// Total menos Recebido mais Pago além do previsto dá o Falta receber.
    /// </summary>
    public static RodapeDaFila Rodape(IReadOnlyList<AtendimentoNaPrevisao> fila, IEnumerable<PagamentoDoConvenio>? pagamentos)
    {
        var pago = PagoPorConvenio(pagamentos);
        decimal recebido = 0m, alem = 0m, falta = 0m;
        foreach (var g in fila.GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase))
        {
            var previsto = g.Sum(a => a.Valor);
            var entrou = pago.GetValueOrDefault(g.Key);
            recebido += entrou;
            alem += Math.Max(0m, entrou - previsto);
            falta += Math.Max(0m, previsto - entrou);
        }
        return new RodapeDaFila(fila.Sum(a => a.Valor), recebido, alem, falta);
    }

    private static Dictionary<string, decimal> PagoPorConvenio(IEnumerable<PagamentoDoConvenio>? pagamentos)
        => (pagamentos ?? []).Where(p => p.Valor > 0m)
            .GroupBy(p => p.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Valor), StringComparer.OrdinalIgnoreCase);

    /// <summary>O valor da linha: o que tem preço; sem preço nenhum, nulo ("sem preço", nunca R$ 0,00).</summary>
    public static decimal? Valor(AtendimentoNaPrevisao a) => a.SemPreco && a.Valor <= 0m ? null : a.Valor;
}
