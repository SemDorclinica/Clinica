using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// Uma guia do mês como as telas do Gerente v2 a listam: a mesma <see cref="GuiaNaPrevisao"/> da
/// previsão da Mesa, mais o que o olho precisa para reconhecê-la (data, paciente, quem lançou, tipo)
/// e o prazo de faturamento. As contas moram aqui, puras e com teste; a tela só desenha.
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

/// <summary>A faixa de vencimento do que ainda falta receber. <see cref="Quitada"/>: nada em aberto.</summary>
public enum FaixaDeVencimento { AVencer, De1a30, De31a60, De61Mais, Quitada }

public sealed record LinhaDaFaixa(string Convenio, FaixaDeVencimento Faixa, int Guias, decimal Previsto, decimal Recebido, int SemPreco)
{
    public decimal Diferenca => Previsto - Recebido;
}

/// <summary>A previsão por convênio e faixa (Gerente v2, Financeiro › Convênios).</summary>
public static class PrevisaoPorFaixa
{
    public static string Rotulo(FaixaDeVencimento f) => f switch
    {
        FaixaDeVencimento.AVencer => "A vencer",
        FaixaDeVencimento.De1a30 => "1–30 dias",
        FaixaDeVencimento.De31a60 => "31–60 dias",
        FaixaDeVencimento.De61Mais => "61+ dias",
        _ => "Recebida por inteiro"
    };

    /// <summary>
    /// A faixa de uma guia: pelo vencimento lançado do que falta receber. Sem data de pagamento ela
    /// fica em "A vencer" (nada venceu que alguém tenha prometido); guia sem nada em aberto é
    /// "Recebida por inteiro" e só aparece na visão de todas as faixas.
    /// </summary>
    public static FaixaDeVencimento Faixa(GuiaDetalhada d, DateOnly hoje)
    {
        var g = d.Guia;
        var emAberto = d.Previsto is { } p && p - g.Recebido > 0m;
        if (g.Recebido > 0m && !emAberto) return FaixaDeVencimento.Quitada;
        if (g.VencimentoLancado is not { } venc || venc >= hoje) return FaixaDeVencimento.AVencer;
        var dias = hoje.DayNumber - venc.DayNumber;
        return dias <= 30 ? FaixaDeVencimento.De1a30 : dias <= 60 ? FaixaDeVencimento.De31a60 : FaixaDeVencimento.De61Mais;
    }

    /// <summary>Uma linha por convênio e faixa; a soma de todas é o previsto e o recebido do mês.</summary>
    public static IReadOnlyList<LinhaDaFaixa> Montar(IReadOnlyList<GuiaDetalhada> guias, DateOnly hoje)
        => guias
            .GroupBy(d => (d.Convenio, Faixa: Faixa(d, hoje)))
            .Select(g => new LinhaDaFaixa(g.Key.Convenio, g.Key.Faixa, g.Count(),
                g.Sum(d => d.Previsto ?? 0m), g.Sum(d => d.Guia.Recebido), g.Count(d => d.SemPreco)))
            .OrderBy(l => l.Convenio, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.Faixa)
            .ToList();
}

/// <summary>
/// Uma etapa do circuito (atendido → com preço → convênio pagou). <paramref name="Valor"/> é o que os
/// atendimentos que CHEGARAM à etapa valem pelo atendimento × tabela (<see cref="GuiaDetalhada.Previsto"/>);
/// <paramref name="ValorParaTras"/> é o que os que ficaram para trás valem — nulo quando eles não têm valor
/// honesto para somar (sem preço na tabela).
/// </summary>
public sealed record EtapaDoCircuito(string Rotulo, int Atendimentos, int FicaramParaTras, string? ChaveDaTela, string? Acao,
    decimal Valor = 0m, decimal? ValorParaTras = null);

/// <summary>O circuito do mês, em três etapas: atendido, com preço e pago pelo convênio. Nenhuma depende de guia.</summary>
public sealed record CircuitoDoMes(IReadOnlyList<EtapaDoCircuito> Etapas, int SemPreco)
{
    public EtapaDoCircuito Atendidos => Etapas[0];
    public EtapaDoCircuito ComPreco => Etapas[1];
    public EtapaDoCircuito Pagos => Etapas[2];

    /// <summary>O invariante que o teste exige: cada etapa tem no máximo os atendimentos da anterior.</summary>
    public bool Fecha => Etapas.Zip(Etapas.Skip(1), (a, b) => b.Atendimentos <= a.Atendimentos).All(x => x);
}

/// <summary>
/// A conferência do circuito pelo ATENDIMENTO (decisão da direção, 18/12/2026: a guia não decide nada na
/// Gestão; ela só serve para cobrar do paciente a guia que ele ficou devendo). Atendido → tem preço na
/// tabela → o convênio já pagou o mês (pagamento registrado em Demonstrativos, ou dinheiro ligado ao
/// atendimento). Cada etapa que deixou alguém para trás leva à tela que resolve.
/// </summary>
public static class ConferenciaDoCircuito
{
    public static CircuitoDoMes Montar(IReadOnlyList<GuiaDetalhada> atendimentos, IEnumerable<PagamentoDoConvenio>? pagamentos = null)
    {
        var pagaram = (pagamentos ?? []).Where(p => p.Valor > 0m).Select(p => p.ConvenioCodigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lista = atendimentos.ToList();
        var comPreco = lista.Where(d => !d.SemPreco).ToList();
        var pagos = comPreco.Where(d => d.Guia.Recebido > 0m || pagaram.Contains(d.Guia.ConvenioCodigo)).ToList();
        // O valor de cada etapa é o do ATENDIMENTO (tabela, ou o lançado): a tela promete "onde cada valor
        // parou", e contar só atendimentos deixava a pergunta sem o número que ela pede.
        static decimal Soma(IEnumerable<GuiaDetalhada> l) => l.Sum(d => d.Previsto ?? 0m);
        var valorComPreco = Soma(comPreco);
        var valorPago = Soma(pagos);
        var etapas = new List<EtapaDoCircuito>
        {
            new("Atendidos de convênio", lista.Count, 0, null, null, valorComPreco, 0m),
            new("Com preço na tabela", comPreco.Count, lista.Count - comPreco.Count, "precos-convenio", "Cadastrar o preço",
                valorComPreco, null),
            new("Convênio já pagou o mês", pagos.Count, comPreco.Count - pagos.Count, "demonstrativos-convenio", "Registrar pagamento",
                valorPago, valorComPreco - valorPago)
        };
        return new CircuitoDoMes(etapas, lista.Count - comPreco.Count);
    }
}

public enum JanelaDaPendencia { Hoje, Semana, Mes }

public enum SituacaoDoPrazo { Vencida, Hoje, NoPrazo }

public sealed record PendenciaDeBaixa(GuiaDetalhada Guia, SituacaoDoPrazo Prazo, int DiasDeAtraso);

/// <summary>
/// As pendências do mês: guias atendidas e ainda sem baixa, com o prazo de faturamento. A janela
/// (hoje, semana, mês) diz até quando o prazo vence — "hoje" inclui o que já venceu.
/// </summary>
public static class PendenciasDoMes
{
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

    public static IReadOnlyList<PendenciaDeBaixa> Montar(IReadOnlyList<GuiaDetalhada> guias, JanelaDaPendencia janela, DateOnly hoje)
    {
        var ate = Limite(janela, hoje);
        return guias.Where(d => !d.Guia.Baixada && d.Guia.Recebido <= 0m && d.PrazoDeFaturamento <= ate)
            .Select(d => new PendenciaDeBaixa(d,
                d.PrazoDeFaturamento < hoje ? SituacaoDoPrazo.Vencida : d.PrazoDeFaturamento == hoje ? SituacaoDoPrazo.Hoje : SituacaoDoPrazo.NoPrazo,
                Math.Max(0, hoje.DayNumber - d.PrazoDeFaturamento.DayNumber)))
            .OrderBy(p => p.Guia.PrazoDeFaturamento).ThenBy(p => p.Guia.Paciente, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}

public enum VisaoDaApuracao { Fila, Todos, SemPreco }

/// <summary>
/// Atendimentos e apuração: o que ainda espera pagamento, todos os horários e os sem preço. "A receber" é o
/// atendimento sem dinheiro ligado a ele e cujo convênio ainda não pagou o mês — nunca a baixa da guia.
/// </summary>
public static class ApuracaoDosAtendimentos
{
    public static string Rotulo(VisaoDaApuracao v) => v switch
    {
        VisaoDaApuracao.Fila => "A receber",
        VisaoDaApuracao.Todos => "Todos os horários",
        _ => "Sem preço"
    };

    public static IReadOnlyList<GuiaDetalhada> Filtrar(IReadOnlyList<GuiaDetalhada> guias, VisaoDaApuracao visao,
        IEnumerable<PagamentoDoConvenio>? pagamentos = null)
    {
        var pagaram = (pagamentos ?? []).Where(p => p.Valor > 0m).Select(p => p.ConvenioCodigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return guias.Where(d => visao switch
            {
                VisaoDaApuracao.Fila => d.Guia.Recebido <= 0m && !pagaram.Contains(d.Guia.ConvenioCodigo),
                VisaoDaApuracao.SemPreco => d.SemPreco,
                _ => true
            })
            .OrderByDescending(d => d.Data).ThenBy(d => d.Paciente, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
