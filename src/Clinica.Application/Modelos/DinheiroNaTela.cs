using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>De onde veio uma parcela da projeção — a tela escreve a procedência de cada uma.</summary>
public enum OrigemDaParcela
{
    /// <summary>Conta a pagar ou a receber já lançada, com vencimento.</summary>
    ContaLancada,

    /// <summary>Ocorrência de conta fixa que ainda não foi gerada (o molde diz que ela vem).</summary>
    ContaFixaNaoGerada,

    /// <summary>Depósito de maquininha esperado (o líquido, que é o que cai na conta).</summary>
    Cartao,

    /// <summary>O mês de um convênio, pelos atendimentos na tabela, no dia que o prazo de pagamento dele dá.</summary>
    ConvenioPeloPrazo,

    /// <summary>O mês de um convênio que não tem prazo de pagamento cadastrado: vale pela tabela, e ninguém sabe quando cai.</summary>
    ConvenioSemPrazo,

    /// <summary>Outra receita de convênio sem data: a conta lançada sem vencimento e a diferença de quem pagou a menos.</summary>
    ConvenioAReceber,

    /// <summary>Qualquer outro previsto sem vencimento.</summary>
    PrevistoSemData
}

/// <summary>
/// Uma parcela da projeção de caixa: quanto, quando, e DE ONDE o sistema tirou esse número.
/// <see cref="Data"/> nula é parcela sem data prometida — ela não entra na linha do tempo.
/// </summary>
public sealed record ParcelaProjetada(
    DateOnly? Data,
    TipoLancamento Tipo,
    decimal Valor,
    string Descricao,
    string Procedencia,
    OrigemDaParcela Origem)
{
    /// <summary>O valor com o sinal do caixa: entrada soma, saída subtrai.</summary>
    public decimal ComSinal => Tipo == TipoLancamento.Entrada ? Valor : -Valor;
}

/// <summary>Uma semana da projeção, com o acumulado desde hoje.</summary>
public sealed record SemanaProjetada(
    DateOnly Inicio,
    DateOnly Fim,
    decimal Entradas,
    decimal Saidas,
    decimal Acumulado,
    IReadOnlyList<ParcelaProjetada> Parcelas)
{
    public decimal Variacao => Entradas - Saidas;

    public bool Vazia => Parcelas.Count == 0;
}

/// <summary>
/// A projeção de caixa dos próximos dias (out/2026, etapa "Dinheiro" do Gerente).
///
/// Três blocos que NUNCA se somam num número só, pela mesma honestidade do fluxo de caixa:
/// a linha do tempo (o que tem data dentro do horizonte), o ATRASADO (o que já devia ter
/// acontecido — pôr na semana de hoje seria apostar que acontece agora) e o SEM DATA (a receita
/// a receber que o convênio não prometeu quando paga — inventar o dia seria inventar o número).
/// </summary>
public sealed record ProjecaoDeCaixa(
    DateOnly Hoje,
    DateOnly Ate,
    IReadOnlyList<SemanaProjetada> Semanas,
    IReadOnlyList<ParcelaProjetada> Atrasadas,
    IReadOnlyList<ParcelaProjetada> SemData)
{
    public decimal Entradas => Semanas.Sum(s => s.Entradas);

    public decimal Saidas => Semanas.Sum(s => s.Saidas);

    /// <summary>Quanto o caixa sobe ou desce no horizonte. NÃO é saldo em conta.</summary>
    public decimal Variacao => Entradas - Saidas;

    /// <summary>A semana em que o acumulado chega ao ponto mais baixo, quando ele fica negativo.</summary>
    public SemanaProjetada? PiorSemana => Semanas
        .Where(s => s.Acumulado < 0m)
        .OrderBy(s => s.Acumulado).ThenBy(s => s.Inicio)
        .FirstOrDefault();

    public decimal AtrasadoAReceber => Atrasadas.Where(p => p.Tipo == TipoLancamento.Entrada).Sum(p => p.Valor);

    public decimal AtrasadoAPagar => Atrasadas.Where(p => p.Tipo == TipoLancamento.Saida).Sum(p => p.Valor);

    public decimal SemDataAReceber => SemData.Where(p => p.Tipo == TipoLancamento.Entrada).Sum(p => p.Valor);

    public decimal SemDataAPagar => SemData.Where(p => p.Tipo == TipoLancamento.Saida).Sum(p => p.Valor);

    /// <summary>O convênio sem prazo de pagamento, fora da soma: o mesmo valor de Contas › Hoje.</summary>
    public decimal ConvenioSemPrazo => SemData.Where(p => p.Origem == OrigemDaParcela.ConvenioSemPrazo).Sum(p => p.Valor);

    /// <summary>Quanto dele é de atendimentos do mês de hoje: é a parte que a Mesa conta no mês, por suposição.</summary>
    public decimal ConvenioSemPrazoDoMes { get; init; }

    /// <summary>Quanto da linha do tempo veio de cada origem, para os cartões do topo.</summary>
    public decimal Total(OrigemDaParcela origem, TipoLancamento tipo) => Semanas
        .SelectMany(s => s.Parcelas)
        .Where(p => p.Origem == origem && p.Tipo == tipo)
        .Sum(p => p.Valor);

    public bool Vazia => Semanas.All(s => s.Vazia) && Atrasadas.Count == 0 && SemData.Count == 0;
}

/// <summary>
/// O que a entrada DINHEIRO do Gerente afirma (out/2026): o resultado por competência ao lado
/// do de caixa e a projeção de caixa de 90 dias. Puro — a tela só desenha, e cada frase que a
/// direção lê tem teste (<c>DinheiroNaTelaTests</c>).
/// </summary>
public static class DinheiroNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>O horizonte da projeção, em dias.</summary>
    public const int HorizontePadrao = 90;

    /// <summary>A frase que a tela escreve sob a coluna da competência.</summary>
    public const string RegimeDeCompetencia =
        "Competência: o que pertence ao mês pela data do fato, recebido ou não, pago ou não. Só entra o que tem lançamento no financeiro.";

    /// <summary>A frase que a tela escreve sob a projeção: o que ela é, e o que ela não é.</summary>
    public const string NaoESaldo =
        "Não é saldo em conta: a clínica não cadastra saldo inicial. É quanto o caixa sobe ou desce a partir de hoje, com o que o sistema já sabe.";

    // ==================== Competência ====================

    /// <summary>A frase do mês por competência — a mesma forma da do caixa.</summary>
    public static string ResumoCompetencia(ResultadoPorCompetencia c) => c.Vazio
        ? "Nenhum lançamento com competência neste mês."
        : c.Prejuizo
            ? $"Pela competência, o mês fecha {Dinheiro(Math.Abs(c.Resultado))} no vermelho."
            : $"Pela competência, sobram {Dinheiro(c.Resultado)}"
              + (c.Margem is { } m ? $" — {LeituraDoResultado.Margem(m)} do faturado." : ".");

    /// <summary>
    /// O que ainda não tem valor no financeiro. Nula quando não há nada — e "não conferido"
    /// tem frase própria, porque não é o mesmo que "nada".
    /// </summary>
    public static string? ProducaoSemValor(ResultadoPorCompetencia c)
    {
        if (c.AtendimentosDeConvenioSemValor is not { } convenio || c.SessoesParticularesSemReceita is not { } sessoes)
            return "Não foi possível conferir se há produção do mês sem valor lançado.";
        if (convenio == 0 && sessoes == 0) return null;

        var partes = new List<string>(2);
        if (convenio > 0) partes.Add(convenio == 1 ? "1 atendimento de convênio" : $"{convenio} atendimentos de convênio");
        if (sessoes > 0) partes.Add(sessoes == 1 ? "1 atendimento particular" : $"{sessoes} atendimentos particulares");
        var total = convenio + sessoes;
        return $"{string.Join(" e ", partes)} do mês ainda sem valor lançado — {(total == 1 ? "fica" : "ficam")} fora deste número, que está abaixo do real.";
    }

    /// <summary>
    /// A diferença entre os dois regimes, explicada. Ela é o que pertence ao mês e ainda não
    /// se moveu, mais o que se moveu agora e é de outro mês — sem a frase, dois "resultados do
    /// mês" diferentes na mesma tela pareceriam erro.
    /// </summary>
    public static string DiferencaEntreRegimes(ResultadoMensal caixa, ResultadoPorCompetencia c)
    {
        var diferenca = c.Resultado - caixa.Resultado;
        var pendente = $"a receber {Dinheiro(c.ReceitaAReceber)}, a pagar {Dinheiro(c.DespesasAPagar)}";
        if (diferenca == 0m)
            return $"Os dois regimes dão o mesmo resultado ({pendente}).";
        var lado = diferenca > 0m ? "acima" : "abaixo";
        return $"São {Dinheiro(Math.Abs(diferenca))} {lado} do caixa: o que pertence ao mês e ainda não se moveu ({pendente}), "
               + "mais o que se moveu agora e é de outro mês.";
    }

    // ==================== Projeção de caixa ====================

    /// <summary>
    /// Monta a projeção a partir do que está em aberto na Gestão, sem ir ao banco. É a MESMA lista de Contas › Hoje (D258):
    /// o convênio vale pelos atendimentos na tabela, no dia que o prazo dele dá, e a conta lançada para o mesmo mês não
    /// soma de novo. O que venceu vai para o bloco ATRASADO; o que não tem dia, para o SEM DATA; o resto cai na semana do
    /// seu dia. As fixas não geradas chegam já filtradas (sem as ocorrências que viraram lançamento — inclusive as
    /// canceladas, que não vão acontecer).
    /// </summary>
    public static ProjecaoDeCaixa Projetar(DinheiroEmAberto aberto, int dias)
    {
        if (dias < 1) dias = 1;
        var hoje = aberto.Hoje;
        var ate = hoje.AddDays(dias - 1);

        var comData = new List<ParcelaProjetada>();
        var atrasadas = new List<ParcelaProjetada>();
        var semData = new List<ParcelaProjetada>();

        foreach (var c in aberto.Contas)
        {
            // O convênio que só tem atendimento sem preço continua na lista de Contas, mas não há valor a projetar.
            if (c.Falta <= 0m || c.Vence > ate) continue;
            var p = c.Convenio is { } x ? ParcelaDoConvenio(c, x, hoje)
                : c.Deposito is { } d ? ParcelaDoDeposito(d, hoje)
                : c.Lancamento is { } l ? ParcelaDaConta(l, c.Falta, hoje)
                : null;
            if (p is null) continue;
            (p.Data is null ? semData : p.Data < hoje ? atrasadas : comData).Add(p);
        }

        foreach (var f in aberto.FixasPorVir)
        {
            if (f.Vence < hoje || f.Vence > ate) continue;
            comData.Add(new ParcelaProjetada(f.Vence, f.Tipo, f.Valor, f.Descricao,
                $"Conta fixa{(f.Periodicidade is { } vezes ? $" ({vezes})" : null)} ainda não gerada · vence {Data(f.Vence)} · valor do molde",
                OrigemDaParcela.ContaFixaNaoGerada));
        }

        var semanas = new List<SemanaProjetada>();
        var acumulado = 0m;
        for (var inicio = hoje; inicio <= ate; inicio = inicio.AddDays(7))
        {
            var fim = inicio.AddDays(6) < ate ? inicio.AddDays(6) : ate;
            var daSemana = comData
                .Where(p => p.Data >= inicio && p.Data <= fim)
                .OrderBy(p => p.Data).ThenBy(p => p.Tipo).ThenByDescending(p => p.Valor)
                .ToList();
            var entradas = daSemana.Where(p => p.Tipo == TipoLancamento.Entrada).Sum(p => p.Valor);
            var saidas = daSemana.Where(p => p.Tipo == TipoLancamento.Saida).Sum(p => p.Valor);
            acumulado += entradas - saidas;
            semanas.Add(new SemanaProjetada(inicio, fim, entradas, saidas, acumulado, daSemana));
        }

        return new ProjecaoDeCaixa(hoje, ate, semanas,
            atrasadas.OrderBy(p => p.Data).ThenBy(p => p.Tipo).ToList(),
            semData.OrderBy(p => p.Tipo).ThenByDescending(p => p.Valor).ToList())
        {
            ConvenioSemPrazoDoMes = aberto.Contas
                .Where(c => c.Vence is null && c.Convenio is { } x && x.Mes.Year == hoje.Year && x.Mes.Month == hoje.Month)
                .Sum(c => c.Falta)
        };
    }

    /// <summary>
    /// O mês de um convênio. Sem prazo cadastrado, não há dia. E o que já pagou uma parte e venceu não está atrasado
    /// (<see cref="ContaDaClinica.PagouAMenos"/>): a diferença espera a clínica resolver, e ninguém sabe quando ela cai.
    /// </summary>
    private static ParcelaProjetada ParcelaDoConvenio(ContaDaClinica c, ConvenioNoMes x, DateOnly hoje)
    {
        var descricao = $"{c.Quem} · {c.OQue}";
        var pago = c.JaPago > 0m ? $" · já pagou {Dinheiro(c.JaPago)}" : null;
        if (c.Vence is not { } vence)
            return new(null, c.Tipo, c.Falta, descricao, $"Atendimentos pela tabela{pago} · convênio sem prazo de pagamento", OrigemDaParcela.ConvenioSemPrazo);
        if (vence < hoje && c.PagouAMenos)
            return new(null, c.Tipo, c.Falta, descricao, $"O convênio pagou {Dinheiro(c.JaPago)} de {Dinheiro(c.Valor)} · falta resolver a diferença", OrigemDaParcela.ConvenioAReceber);
        var prazo = vence < hoje ? $"devia ter pago até {Data(vence)}" : $"prazo do convênio até {Data(vence)}";
        return new(vence, c.Tipo, c.Falta, descricao, $"Atendimentos pela tabela{pago} · {prazo}", OrigemDaParcela.ConvenioPeloPrazo);
    }

    private static ParcelaProjetada ParcelaDoDeposito(DepositoEsperado d, DateOnly hoje)
    {
        var vendas = d.Quantidade == 1 ? "1 venda" : $"{d.Quantidade} vendas";
        return new(d.Previsao, TipoLancamento.Entrada, d.Liquido, $"Depósito {d.Adquirente}",
            $"Cartão · {d.Adquirente} · {vendas} · bruto {Dinheiro(d.Bruto)}, taxa {Dinheiro(d.Taxa)}"
                + (d.Previsao < hoje ? $" · devia ter caído em {Data(d.Previsao)}" : $" · previsto para {Data(d.Previsao)}"),
            OrigemDaParcela.Cartao);
    }

    private static ParcelaProjetada ParcelaDaConta(LancamentoFinanceiro l, decimal falta, DateOnly hoje)
    {
        if (l.DataVencimento is { } vence)
            return new(vence, l.Tipo, falta, ContasDaTela.Descricao(l), ProcedenciaDaConta(l, vence, hoje), OrigemDaParcela.ContaLancada);
        var convenio = DinheiroDaClinica.EhDeConvenio(l);
        return new(null, l.Tipo, falta, ContasDaTela.Descricao(l),
            convenio
                ? $"Receita de convênio a receber · lançada em {Data(l.Data)} · o convênio não prometeu data"
                : $"Previsto sem vencimento · competência {Data(l.Data)}",
            convenio ? OrigemDaParcela.ConvenioAReceber : OrigemDaParcela.PrevistoSemData);
    }

    /// <summary>A frase do topo da projeção.</summary>
    public static string ResumoDaProjecao(ProjecaoDeCaixa p)
    {
        if (p.Vazia)
            return "Nada previsto para os próximos dias: sem contas lançadas, contas fixas, depósitos de cartão ou convênios a esperar.";
        var direcao = p.Variacao >= 0m ? "sobe" : "desce";
        return $"Até {Data(p.Ate)} devem entrar {Dinheiro(p.Entradas)} e sair {Dinheiro(p.Saidas)}: o caixa {direcao} {Dinheiro(Math.Abs(p.Variacao))}.";
    }

    /// <summary>
    /// O que a projeção conta (D167): as duas respostas a "quanto vou receber" dizem o que cada uma soma. O nome da outra
    /// é o da caixa da Mesa, <see cref="PrevisaoPorOrigemNaTela.TituloDaCaixa"/>.
    /// </summary>
    public const string OQueAProjecaoConta =
        "Conta as contas, as contas fixas, os depósitos de cartão e os convênios no prazo de pagamento de cada um.";

    /// <summary>O que vem depois do valor sem prazo, com a parte que a Mesa conta no mês. Nula sem convênio sem prazo.</summary>
    public static string? OndeFicaOSemPrazo(ProjecaoDeCaixa p)
    {
        if (p.ConvenioSemPrazo <= 0m) return null;
        if (p.ConvenioSemPrazoDoMes <= 0m) return "de meses anteriores.";
        return p.ConvenioSemPrazoDoMes == p.ConvenioSemPrazo
            ? "contado por suposição em"
            : $"dos quais {Dinheiro(p.ConvenioSemPrazoDoMes)} são deste mês, contados por suposição em";
    }

    /// <summary>O pior momento, quando o acumulado fica negativo — é a semana que pede providência.</summary>
    public static string? PiorMomento(ProjecaoDeCaixa p) => p.PiorSemana is { } s
        ? $"O ponto mais baixo é a semana de {Data(s.Inicio)}: {Dinheiro(Math.Abs(s.Acumulado))} abaixo de hoje, se nada mais entrar."
        : null;

    /// <summary>O que ficou fora da linha do tempo, e por quê. Nula quando não ficou nada.</summary>
    public static string? ForaDaLinhaDoTempo(ProjecaoDeCaixa p)
    {
        var partes = new List<string>();
        if (p.Atrasadas.Count > 0)
            partes.Add($"já vencido: {Dinheiro(p.AtrasadoAReceber)} a receber e {Dinheiro(p.AtrasadoAPagar)} a pagar");
        if (p.SemData.Count > 0)
            partes.Add($"sem data: {Dinheiro(p.SemDataAReceber)} a receber e {Dinheiro(p.SemDataAPagar)} a pagar");
        return partes.Count == 0
            ? null
            : $"Fora da conta acima — {string.Join("; ", partes)}. Pôr isso numa semana seria adivinhar quando acontece.";
    }

    /// <summary>"03/11 a 09/11" — ou o dia só, quando a semana é de um dia.</summary>
    public static string Periodo(SemanaProjetada s) =>
        s.Inicio == s.Fim ? Data(s.Inicio) : $"{Data(s.Inicio)} a {Data(s.Fim)}";

    /// <summary>O nome da origem, para o filtro e a legenda.</summary>
    public static string Rotulo(OrigemDaParcela o) => o switch
    {
        OrigemDaParcela.ContaLancada => "Conta lançada",
        OrigemDaParcela.ContaFixaNaoGerada => "Conta fixa a gerar",
        OrigemDaParcela.Cartao => "Cartão",
        OrigemDaParcela.ConvenioPeloPrazo => "Convênio no prazo",
        OrigemDaParcela.ConvenioSemPrazo => "Convênio sem prazo",
        OrigemDaParcela.ConvenioAReceber => "Convênio a receber",
        _ => "Sem vencimento"
    };

    private static string ProcedenciaDaConta(LancamentoFinanceiro l, DateOnly vencimento, DateOnly hoje)
    {
        var de = ContasDaTela.DeContaFixa(l) ? "Conta fixa já gerada" : "Conta lançada";
        var quando = vencimento < hoje ? $"venceu em {Data(vencimento)}" : $"vence {Data(vencimento)}";
        var contexto = ContasDaTela.Contexto(l);
        return string.IsNullOrEmpty(contexto) ? $"{de} · {quando}" : $"{de} · {quando} · {contexto}";
    }

    private static string Data(DateOnly d) => d.ToString("dd/MM", PtBr);

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}
