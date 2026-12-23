using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>De onde vem o dinheiro que entra: o paciente, o depósito da maquininha ou o convênio.</summary>
public enum OrigemDoRecebimento { Particular, Cartao, Convenio }

/// <summary>Uma linha do que ainda deve entrar ou sair. <see cref="Origem"/> é nula na saída.</summary>
public sealed record ItemDaPrevisao(
    TipoLancamento Tipo,
    OrigemDoRecebimento? Origem,
    DateOnly? Data,
    decimal Valor,
    string De,
    string Detalhe,
    int Quantidade = 1);

/// <summary>O que uma origem já trouxe no mês e o que ainda deve trazer até o último dia dele.</summary>
public sealed record ParteDaPrevisao(decimal Entrou, decimal AEntrar)
{
    public decimal Total => Entrou + AEntrar;
}

/// <summary>Um mês da previsão, por origem. Mês passado só tem o que entrou; mês futuro, só o que deve entrar.</summary>
public sealed record MesDaPrevisao(
    DateOnly Mes,
    ParteDaPrevisao Particular,
    ParteDaPrevisao Cartao,
    ParteDaPrevisao Convenio,
    decimal Saiu,
    decimal ASair,
    IReadOnlyList<ItemDaPrevisao> Itens)
{
    /// <summary>Dentro do convênio a entrar, a parte sem prazo de pagamento cadastrado (contada no mês do atendimento, por suposição).</summary>
    public decimal ConvenioSemPrazo { get; init; }

    /// <summary>Atendimentos de convênio deste mês da previsão com alguma parte sem preço, fora da soma.</summary>
    public int AtendimentosSemPreco { get; init; }

    public decimal Entrou => Particular.Entrou + Cartao.Entrou + Convenio.Entrou;
    public decimal AEntrar => Particular.AEntrar + Cartao.AEntrar + Convenio.AEntrar;
    public decimal Total => Entrou + AEntrar;
    public decimal Saidas => Saiu + ASair;
    public bool Vazio => Total == 0m && Saidas == 0m;

    /// <summary>Quanto do previsto já entrou, de 0 a 1 (0 sem previsão).</summary>
    public double FracaoRecebida => Total > 0m ? Math.Clamp((double)(Entrou / Total), 0, 1) : 0;

    public ParteDaPrevisao Parte(OrigemDoRecebimento origem) => origem switch
    {
        OrigemDoRecebimento.Particular => Particular,
        OrigemDoRecebimento.Cartao => Cartao,
        _ => Convenio
    };
}

/// <summary>Sete dias: o que deve entrar e o que deve sair. Sem saldo: aqui só há o que passa.</summary>
public sealed record SemanaDaPrevisao(DateOnly Inicio, DateOnly Fim, decimal Entra, decimal Sai);

/// <summary>
/// A previsão de recebimento por mês e por origem. O ATRASADO fica fora de todos os meses, dos dois lados, e aparece à
/// parte: contar com ele seria prometer dinheiro que já devia ter vindo.
/// </summary>
public sealed record PrevisaoPorOrigem(
    DateOnly Hoje,
    IReadOnlyList<MesDaPrevisao> Meses,
    IReadOnlyList<ItemDaPrevisao> Atrasados,
    decimal AtrasadoAPagar,
    IReadOnlyList<ItemDaPrevisao> ComData)
{
    public MesDaPrevisao MesAtual => Meses.First(m => m.Mes.Year == Hoje.Year && m.Mes.Month == Hoje.Month);

    public decimal AtrasadoAReceber => Atrasados.Sum(i => i.Valor);

    /// <summary>O que entrou no mesmo trecho do mês anterior (do dia 1 até o mesmo dia), pela mesma conta de <see cref="MesDaPrevisao.Entrou"/>.</summary>
    public decimal EntrouNoTrechoAnterior { get; init; }

    /// <summary>O que já entrou no mês contra o mesmo trecho do mês anterior, em fração. Nula sem base.</summary>
    public double? VariacaoDoQueEntrou => EntrouNoTrechoAnterior > 0m
        ? (double)((MesAtual.Entrou - EntrouNoTrechoAnterior) / EntrouNoTrechoAnterior)
        : null;

    /// <summary>
    /// As próximas semanas a partir de hoje, só com o que tem DATA. O convênio sem prazo cadastrado não tem, e fica de
    /// fora daqui (está no total do mês, com o aviso).
    /// </summary>
    public IReadOnlyList<SemanaDaPrevisao> Semanas(int quantas) => Enumerable.Range(0, Math.Max(0, quantas))
        .Select(i =>
        {
            var inicio = Hoje.AddDays(7 * i);
            var fim = inicio.AddDays(6);
            var daSemana = ComData.Where(x => x.Data >= inicio && x.Data <= fim).ToList();
            return new SemanaDaPrevisao(inicio, fim,
                daSemana.Where(x => x.Tipo == TipoLancamento.Entrada).Sum(x => x.Valor),
                daSemana.Where(x => x.Tipo == TipoLancamento.Saida).Sum(x => x.Valor));
        })
        .ToList();
}

/// <summary>O dinheiro que a previsão lê: lançamentos do período, depósitos de cartão e contas fixas ainda não lançadas.</summary>
public sealed record DinheiroDaPrevisao(
    IReadOnlyList<LancamentoFinanceiro> Lancamentos,
    IReadOnlyList<DepositoConfirmado> Depositados,
    IReadOnlyList<DepositoEsperado> ADepositar,
    IReadOnlyList<(LancamentoRecorrente Molde, DateOnly Vencimento)> ContasFixas)
{
    /// <summary>O que a clínica já marcou como "o convênio não vai pagar", por mês de atendimento: não entra mais.</summary>
    public IReadOnlyList<GlosaDoConvenioNoMes> Glosas { get; init; } = [];
}

/// <summary>
/// A regra ÚNICA de "quanto entra no mês, e de quem" (dez/2026), pura. A Visão geral mostra o mês de hoje e a Previsão de
/// recebimento mostra todos: é a mesma conta, então o número é o mesmo.
/// <list type="bullet">
/// <item><b>Particular</b>: o que os pacientes pagaram (dinheiro, Pix, transferência) e o que vence de hoje em diante.</item>
/// <item><b>Cartão</b>: pelo DEPÓSITO, líquido de taxa. Passar o cartão não é receber: entrou quando o depósito foi
/// confirmado, e deve entrar no dia previsto. Venda de cartão sem previsão de depósito conta no dia do pagamento.</item>
/// <item><b>Convênio</b>: os atendimentos realizados × preço da tabela, na data que o prazo do convênio dá, menos a glosa
/// e o que ele já pagou (primeiro no mês de atendimento do pagamento; o que sobra quita o mais antigo). Nada vem de guia. O convênio sem prazo cadastrado conta no
/// mês do atendimento, menos o que pagou pela competência do mês.</item>
/// </list>
/// O que venceu antes de hoje e não veio não entra em mês nenhum: vai para <see cref="PrevisaoPorOrigem.Atrasados"/>.
/// A conta a receber de convênio lançada em Contas não soma: o que o convênio deve já vem dos atendimentos.
/// </summary>
public static class RegraDaPrevisao
{
    /// <summary>Quantos meses para trás e para a frente a tela mostra, além do mês de hoje.</summary>
    public const int MesesAtras = 3, MesesAFrente = 3;

    public static DateOnly PrimeiroDia(DateOnly d) => new(d.Year, d.Month, 1);
    public static DateOnly UltimoDia(DateOnly d) => PrimeiroDia(d).AddMonths(1).AddDays(-1);

    /// <summary>O primeiro dia lido: o começo do mês mais antigo da janela.</summary>
    public static DateOnly InicioDaJanela(DateOnly hoje, int mesesAtras = MesesAtras) => PrimeiroDia(hoje).AddMonths(-mesesAtras);

    /// <summary>O último dia lido: o fim do mês mais distante da janela.</summary>
    public static DateOnly FimDaJanela(DateOnly hoje, int mesesAFrente = MesesAFrente) => UltimoDia(PrimeiroDia(hoje).AddMonths(mesesAFrente));

    /// <summary>A venda de cartão que se acompanha pelo depósito, e não pelo dia em que o cartão passou.</summary>
    private static bool TemDeposito(LancamentoFinanceiro l) => l.PrevisaoRecebimento is not null || l.RecebimentoConfirmadoEm is not null;

    private static bool EhCartao(LancamentoFinanceiro l) => l.FormaPagamento is FormaPagamento.CartaoCredito or FormaPagamento.CartaoDebito;

    /// <summary>
    /// Dinheiro que o CONVÊNIO paga ou deve, pela mesma regra de Contas (<see cref="DinheiroDaClinica.EhDeConvenio"/>). O
    /// que o paciente paga no balcão leva o convênio da ficha dele no lançamento e continua sendo do paciente: contá-lo
    /// aqui apagaria a dívida do convênio. O que passou no cartão é sempre cartão: já conta pelo depósito.
    /// </summary>
    private static bool DoConvenio(LancamentoFinanceiro l) => DinheiroDaClinica.EhDeConvenio(l) && !TemDeposito(l) && !EhCartao(l);

    public static PrevisaoPorOrigem Montar(
        DateOnly hoje,
        DinheiroDaPrevisao dinheiro,
        IReadOnlyList<AtendimentoNaPrevisao> atendimentos,
        int mesesAtras = MesesAtras,
        int mesesAFrente = MesesAFrente)
    {
        var inicio = InicioDaJanela(hoje, mesesAtras);
        var ate = FimDaJanela(hoje, mesesAFrente);
        var fimDoMes = UltimoDia(hoje);

        var realizados = dinheiro.Lancamentos.Where(l => l.Status == StatusLancamento.Realizado).ToList();
        var previstos = dinheiro.Lancamentos.Where(l => l.Status == StatusLancamento.Previsto).ToList();
        var recebidos = realizados.Where(l => l.Tipo == TipoLancamento.Entrada).ToList();
        var pagosPeloConvenio = recebidos.Where(DoConvenio).ToList();

        // O que ainda deve acontecer, com data (e o que já devia ter acontecido, separado no fim).
        var itens = new List<ItemDaPrevisao>();
        foreach (var l in previstos)
        {
            var data = l.DataVencimento ?? l.Data;
            if (data > ate) continue;
            if (l.Tipo == TipoLancamento.Saida)
            {
                itens.Add(new(TipoLancamento.Saida, null, data, l.Valor, ContasDaTela.Descricao(l), $"Conta a pagar, vence {Dia(data)}"));
                continue;
            }
            if (DoConvenio(l) || l.CodigoFaturamentoId is not null || TemDeposito(l)) continue;
            itens.Add(new(TipoLancamento.Entrada, OrigemDoRecebimento.Particular, data, l.Valor,
                l.Paciente?.Nome is { Length: > 0 } nome ? nome : ContasDaTela.Descricao(l),
                $"{(l.Paciente is null ? "Conta a receber" : ContasDaTela.Descricao(l))}, vence {Dia(data)}"));
        }
        foreach (var (molde, vencimento) in dinheiro.ContasFixas)
        {
            if (vencimento < hoje || vencimento > ate) continue;
            itens.Add(new(molde.Tipo, molde.Tipo == TipoLancamento.Entrada ? OrigemDoRecebimento.Particular : null, vencimento, molde.Valor,
                molde.Descricao, $"Conta fixa ainda não lançada, vence {Dia(vencimento)}"));
        }
        foreach (var d in dinheiro.ADepositar.Where(d => d.Previsao <= ate))
            itens.Add(new(TipoLancamento.Entrada, OrigemDoRecebimento.Cartao, d.Previsao, d.Liquido, d.Adquirente,
                $"{(d.Quantidade == 1 ? "1 venda" : $"{d.Quantidade} vendas")}, depósito previsto para {Dia(d.Previsao)}", d.Quantidade));
        itens.AddRange(ConvenioComPrazo(atendimentos, pagosPeloConvenio, dinheiro.Glosas, inicio, ate, fimDoMes));

        var semPrazo = ConvenioSemPrazo(atendimentos, pagosPeloConvenio, dinheiro.Glosas, PrimeiroDia(hoje), fimDoMes);
        var aVir = itens.Where(i => i.Data >= hoje).OrderBy(i => i.Data).ThenByDescending(i => i.Valor).ToList();
        var atrasados = itens.Where(i => i.Data < hoje).ToList();

        // O que já entrou num período, por origem: a mesma conta para o mês inteiro e para o trecho do mês anterior.
        (decimal Particular, decimal Cartao, decimal Convenio) EntrouEm(Func<DateOnly, bool> noPeriodo)
        {
            var entradas = recebidos.Where(l => noPeriodo(l.DataPagamento ?? l.Data)).ToList();
            return (
                entradas.Where(l => !DoConvenio(l) && !TemDeposito(l) && !EhCartao(l)).Sum(l => l.Valor),
                dinheiro.Depositados.Where(d => noPeriodo(d.Creditado)).Sum(d => d.Liquido)
                    + entradas.Where(l => !TemDeposito(l) && EhCartao(l)).Sum(l => l.Valor - (l.ValorTaxa ?? 0m)),
                entradas.Where(DoConvenio).Sum(l => l.Valor));
        }

        var meses = Enumerable.Range(-mesesAtras, mesesAtras + 1 + mesesAFrente).Select(i =>
        {
            var mes = PrimeiroDia(hoje).AddMonths(i);
            bool NoMes(DateOnly? d) => d is { } x && x.Year == mes.Year && x.Month == mes.Month;
            var atual = i == 0;
            var entrou = EntrouEm(d => NoMes(d));
            var doMes = aVir.Where(x => NoMes(x.Data)).Concat(atual ? semPrazo : []).ToList();
            decimal AEntrar(OrigemDoRecebimento o) => doMes.Where(x => x.Origem == o).Sum(x => x.Valor);
            return new MesDaPrevisao(
                mes,
                new ParteDaPrevisao(entrou.Particular, AEntrar(OrigemDoRecebimento.Particular)),
                new ParteDaPrevisao(entrou.Cartao, AEntrar(OrigemDoRecebimento.Cartao)),
                new ParteDaPrevisao(entrou.Convenio, AEntrar(OrigemDoRecebimento.Convenio)),
                realizados.Where(l => l.Tipo == TipoLancamento.Saida && NoMes(l.DataPagamento ?? l.Data)).Sum(l => l.Valor),
                doMes.Where(x => x.Tipo == TipoLancamento.Saida).Sum(x => x.Valor),
                doMes.Where(x => x.Tipo == TipoLancamento.Entrada).ToList())
            {
                ConvenioSemPrazo = atual ? semPrazo.Sum(x => x.Valor) : 0m,
                AtendimentosSemPreco = i < 0 ? 0 : atendimentos.Count(a => a.SemPreco && NoMes(a.RecebimentoPrevisto ?? a.Data))
            };
        }).ToList();

        // Mês mais curto: AddMonths já para no último dia dele.
        var (trechoDe, trechoAte) = (PrimeiroDia(hoje).AddMonths(-1), hoje.AddMonths(-1));
        var trecho = EntrouEm(d => d >= trechoDe && d <= trechoAte);

        return new PrevisaoPorOrigem(
            hoje,
            meses,
            atrasados.Where(i => i.Tipo == TipoLancamento.Entrada).OrderByDescending(i => i.Valor).ToList(),
            atrasados.Where(i => i.Tipo == TipoLancamento.Saida).Sum(i => i.Valor),
            aVir)
        {
            EntrouNoTrechoAnterior = trecho.Particular + trecho.Cartao + trecho.Convenio
        };
    }

    /// <summary>
    /// O convênio com prazo: cada atendimento na data dele, descontado o que já se resolveu. Primeiro a glosa e o pagamento
    /// do PRÓPRIO mês de atendimento, vença quando vencer: é a conta de Convênios e de Contas, e sem isso o pagamento
    /// adiantado contava duas vezes (no que entrou e no que falta). O que sobra do pagamento quita o mais antigo que vencia
    /// até o fim do mês de hoje, e nunca o mês que vem: descontar de lá esconderia dinheiro a receber. Uma linha por
    /// convênio e dia.
    /// </summary>
    private static IEnumerable<ItemDaPrevisao> ConvenioComPrazo(
        IEnumerable<AtendimentoNaPrevisao> atendimentos, IReadOnlyList<LancamentoFinanceiro> pagos,
        IReadOnlyList<GlosaDoConvenioNoMes> glosas, DateOnly inicio, DateOnly ate, DateOnly fimDoMes)
    {
        var porConvenio = atendimentos
            .Where(a => a.RecebimentoPrevisto is { } d && d >= inicio && d <= ate)
            .GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase);
        foreach (var convenio in porConvenio)
        {
            var linhas = convenio
                .GroupBy(a => (Vence: a.RecebimentoPrevisto!.Value, Mes: PrimeiroDia(a.Data)))
                .OrderBy(g => g.Key.Vence).ThenBy(g => g.Key.Mes)
                .Select(g => (g.Key.Vence, g.Key.Mes, Quantidade: g.Count(), Falta: g.Sum(a => a.Valor)))
                .ToArray();

            // Abate das linhas escolhidas, da mais antiga para a mais nova, e devolve o que sobrou.
            decimal Abater(decimal valor, Func<DateOnly, DateOnly, bool> qual)
            {
                for (var i = 0; i < linhas.Length && valor > 0m; i++)
                {
                    if (!qual(linhas[i].Vence, linhas[i].Mes)) continue;
                    var abatido = Math.Min(valor, linhas[i].Falta);
                    linhas[i].Falta -= abatido;
                    valor -= abatido;
                }
                return valor;
            }

            foreach (var g in glosas.Where(g => string.Equals(g.ConvenioCodigo, convenio.Key, StringComparison.OrdinalIgnoreCase)))
                Abater(g.Valor, (_, mes) => mes == PrimeiroDia(g.Mes));

            var sobra = pagos
                .Where(l => string.Equals(EntradaDoMes.CodigoDoConvenio(l), convenio.Key, StringComparison.OrdinalIgnoreCase)
                            && (l.DataPagamento ?? l.Data) >= inicio)
                .GroupBy(l => PrimeiroDia(l.Data))
                .Sum(g => Abater(g.Sum(l => l.Valor), (_, mes) => mes == g.Key));
            Abater(sobra, (vence, _) => vence <= fimDoMes);

            foreach (var l in linhas.Where(l => l.Falta > 0m))
                yield return new(TipoLancamento.Entrada, OrigemDoRecebimento.Convenio, l.Vence, l.Falta, CatalogoConvenios.NomeOuCodigo(convenio.Key),
                    $"{Atendimentos(l.Quantidade)}, prazo até {Dia(l.Vence)}", l.Quantidade);
        }
    }

    /// <summary>
    /// O convênio sem prazo cadastrado (ou com prazo do envio do lote): sem data a afirmar, conta o atendimento do mês no
    /// próprio mês, menos a glosa e o que ele já pagou PELA COMPETÊNCIA do mês. O pagamento de novembro que caiu em dezembro entrou,
    /// mas não paga a sessão de dezembro.
    /// </summary>
    private static IReadOnlyList<ItemDaPrevisao> ConvenioSemPrazo(
        IEnumerable<AtendimentoNaPrevisao> atendimentos, IReadOnlyList<LancamentoFinanceiro> pagos,
        IReadOnlyList<GlosaDoConvenioNoMes> glosas, DateOnly inicio, DateOnly fim)
        => atendimentos
            .Where(a => a.RecebimentoPrevisto is null && a.Data >= inicio && a.Data <= fim)
            .GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ItemDaPrevisao(TipoLancamento.Entrada, OrigemDoRecebimento.Convenio, null,
                g.Sum(a => a.Valor) - pagos
                    .Where(l => string.Equals(EntradaDoMes.CodigoDoConvenio(l), g.Key, StringComparison.OrdinalIgnoreCase)
                                && l.Data >= inicio && l.Data <= fim
                                && (l.DataPagamento ?? l.Data) >= inicio && (l.DataPagamento ?? l.Data) <= fim)
                    .Sum(l => l.Valor)
                - glosas
                    .Where(x => string.Equals(x.ConvenioCodigo, g.Key, StringComparison.OrdinalIgnoreCase) && x.Mes >= inicio && x.Mes <= fim)
                    .Sum(x => x.Valor),
                CatalogoConvenios.NomeOuCodigo(g.Key), $"{Atendimentos(g.Count())}, sem prazo cadastrado", g.Count()))
            .Where(i => i.Valor > 0m)
            .OrderByDescending(i => i.Valor)
            .ToList();

    private static string Atendimentos(int n) => n == 1 ? "1 atendimento" : $"{n} atendimentos";

    private static string Dia(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

/// <summary>As frases e as linhas da aba Previsão de recebimento e do cartão da Visão geral. Puro.</summary>
public static class PrevisaoPorOrigemNaTela
{
    public static readonly IReadOnlyList<OrigemDoRecebimento> Origens =
        [OrigemDoRecebimento.Particular, OrigemDoRecebimento.Cartao, OrigemDoRecebimento.Convenio];

    /// <summary>
    /// O nome da caixa de um mês: "Quanto entra em dezembro", "Quanto entrou em novembro". Quem manda a pessoa para lá
    /// (Próximos 90 dias) escreve o MESMO nome que ela vai ler na tela (D258).
    /// </summary>
    public static string TituloDaCaixa(DateOnly mes, DateOnly hoje)
        => $"{(mes < RegraDaPrevisao.PrimeiroDia(hoje) ? "Quanto entrou" : "Quanto entra")} em {NomeDoMes(mes, hoje)}";

    /// <summary>"dezembro" no ano de hoje; "janeiro de 2027" fora dele.</summary>
    public static string NomeDoMes(DateOnly mes, DateOnly hoje)
        => mes.ToString(mes.Year == hoje.Year ? "MMMM" : "MMMM 'de' yyyy", CultureInfo.GetCultureInfo("pt-BR"));

    public static string Nome(OrigemDoRecebimento? o) => o switch
    {
        OrigemDoRecebimento.Particular => "Particular",
        OrigemDoRecebimento.Cartao => "Cartão",
        OrigemDoRecebimento.Convenio => "Convênio",
        _ => "A pagar"
    };

    /// <summary>As linhas do mês, uma por quem paga: o convênio com três datas no mês é uma linha só, com a primeira data.</summary>
    public static IReadOnlyList<ItemDaPrevisao> PorQuemPaga(IEnumerable<ItemDaPrevisao> itens, OrigemDoRecebimento? origem = null)
        => itens
            .Where(i => i.Tipo == TipoLancamento.Entrada && (origem is null || i.Origem == origem))
            .GroupBy(i => (i.Origem, i.De))
            .Select(g => g.Count() == 1
                ? g.First()
                : new ItemDaPrevisao(TipoLancamento.Entrada, g.Key.Origem, g.Min(i => i.Data), g.Sum(i => i.Valor), g.Key.De, Junto(g.ToList()), g.Sum(i => i.Quantidade)))
            .OrderByDescending(i => i.Valor).ThenBy(i => i.De, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private static string Junto(IReadOnlyList<ItemDaPrevisao> itens)
    {
        var n = itens.Sum(i => i.Quantidade);
        var oque = itens[0].Origem switch
        {
            OrigemDoRecebimento.Convenio => $"{n} atendimentos",
            OrigemDoRecebimento.Cartao => $"{n} vendas",
            _ => $"{n} contas"
        };
        return $"{oque} em {itens.Count} datas";
    }

    public static IReadOnlyList<string> CabecalhoDoCsv { get; } =
        ["Mês", "Particular entrou", "Particular a entrar", "Cartão entrou", "Cartão a entrar", "Convênio entrou", "Convênio a entrar", "Total", "Saídas"];

    public static IReadOnlyList<IReadOnlyList<string>> Csv(PrevisaoPorOrigem p)
    {
        var ptBr = CultureInfo.GetCultureInfo("pt-BR");
        string V(decimal v) => v.ToString("N2", ptBr);
        return p.Meses.Select(m => (IReadOnlyList<string>)
        [
            m.Mes.ToString("MM/yyyy", CultureInfo.InvariantCulture),
            V(m.Particular.Entrou), V(m.Particular.AEntrar), V(m.Cartao.Entrou), V(m.Cartao.AEntrar),
            V(m.Convenio.Entrou), V(m.Convenio.AEntrar), V(m.Total), V(m.Saidas)
        ]).ToList();
    }
}
