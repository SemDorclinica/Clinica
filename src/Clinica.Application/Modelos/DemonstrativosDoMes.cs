using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>Um item faturável do atendimento (sessão, eletro, consulta…) e quantas vezes ele aparece.</summary>
public sealed record ItemDoAtendimento(string Rotulo, int Quantidade);

/// <summary>
/// UM ATENDIMENTO do mês como o demonstrativo o conta (decisão da direção, 18/12/2026: uma linha por
/// atendimento, com os itens dentro): o que a tabela do convênio previa por ele — a MESMA conta da
/// Produção pela tabela (<see cref="Clinica.Application.Servicos.ProducaoPorAtendimentoService.DeConvenioAsync"/>: a soma
/// dos itens com preço) — e o dinheiro que já entrou LIGADO a ele (o recebimento de antes, quando
/// houve). <paramref name="SemPreco"/> diz que algum item não achou preço: o valor dele fica fora da
/// soma. Não depende de baixa, número de guia nem lote: atendeu, conta.
/// </summary>
public sealed record AtendimentoNoDemonstrativo(
    int AtendimentoId, string ConvenioCodigo, string Paciente, DateOnly Data, IReadOnlyList<ItemDoAtendimento> Itens,
    decimal Previsto, bool SemPreco, decimal RecebidoVinculado)
{
    public int QuantidadeDeItens => Itens.Sum(i => i.Quantidade);

    /// <summary>"Acupuntura + Eletroacupuntura (2 itens)"; o item repetido vai como "Eletroacupuntura ×2".</summary>
    public string Descricao
    {
        get
        {
            var nomes = string.Join(" + ", Itens.Select(i => i.Quantidade > 1 ? $"{i.Rotulo} ×{i.Quantidade}" : i.Rotulo));
            return QuantidadeDeItens > 1 ? $"{nomes} ({QuantidadeDeItens} itens)" : nomes;
        }
    }

    /// <summary>Falta preço só em parte dele: o resto do valor está na soma.</summary>
    public bool ParteSemPreco => SemPreco && Previsto > 0m;

    /// <summary>O que a coluna do valor diz quando falta preço: tudo ("sem preço") ou parte ("parte sem preço").</summary>
    public string? NotaDePreco => !SemPreco ? null : ParteSemPreco ? "parte sem preço" : "sem preço";
}

/// <summary>
/// O que o convênio pagou pelo mês, registrado de uma vez (o crédito na conta), sem guia: o
/// lançamento de entrada realizado com o convênio e a competência do mês de atendimento.
/// </summary>
public sealed record PagamentoDoConvenio(int LancamentoId, string ConvenioCodigo, DateOnly Competencia, DateOnly? RecebidoEm,
    decimal Valor, string? Referencia, string? Operador);

public enum SituacaoDoDemonstrativo { Aguardando, AbaixoDoPrevisto, Pago, AcimaDoPrevisto, SemPrecoParaComparar }

/// <summary>Um convênio no mês: os atendimentos, o previsto pela tabela, o que entrou e a diferença.</summary>
public sealed record LinhaDoDemonstrativo(
    string ConvenioCodigo, IReadOnlyList<AtendimentoNoDemonstrativo> Atendimentos, IReadOnlyList<PagamentoDoConvenio> Pagamentos,
    SituacaoDoDemonstrativo Situacao)
{
    public string Convenio => CatalogoConvenios.NomeOuCodigo(ConvenioCodigo);
    public decimal Previsto => Atendimentos.Sum(a => a.Previsto);
    public decimal Recebido => Atendimentos.Sum(a => a.RecebidoVinculado) + Pagamentos.Sum(p => p.Valor);
    /// <summary>Atendimentos com algum item sem preço (o valor desse item fica fora do previsto).</summary>
    public int SemPreco => Atendimentos.Count(a => a.SemPreco);

    /// <summary>Recebido menos previsto; sem nada recebido não há diferença, há espera.</summary>
    public decimal? Diferenca => Recebido > 0m ? Recebido - Previsto : null;

    public IReadOnlyList<string> Referencias => Pagamentos.Select(p => p.Referencia?.Trim()).OfType<string>()
        .Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>Os números do topo da aba.</summary>
public sealed record ResumoDoDemonstrativo(decimal Previsto, decimal Recebido, decimal AbaixoDoPrevisto, decimal FaltaReceber, int SemPreco, int Atendimentos);

/// <summary>
/// Demonstrativos (Gerente v2, Convênios, #108 etapa B item 4), pelo ATENDIMENTO (decisão da direção,
/// 18/12/2026: "não iremos nos basear nas guias"). Por convênio e mês de atendimento: o PREVISTO é a
/// soma do preço da tabela de cada atendimento; o RECEBIDO é o pagamento do convênio registrado para o
/// mês mais o que já tinha entrado ligado a um atendimento. Ninguém precisa dar baixa em guia para o
/// número existir. Uma linha por ATENDIMENTO; o item sem preço é contado e fica fora do previsto. Pura, com teste.
/// </summary>
public static class DemonstrativosDoMes
{
    /// <summary>D46: o cartão da Previsão conta ATENDIMENTOS sem preço (as Pendências contam guias).</summary>
    public const string RotuloSemPreco = "Atendimentos sem preço";

    /// <summary>Tolerância de centavos: arredondamento da operadora não vira "abaixo do previsto".</summary>
    public const decimal Tolerancia = 0.05m;

    public static IReadOnlyList<LinhaDoDemonstrativo> Montar(
        IEnumerable<AtendimentoNoDemonstrativo> atendimentos, IEnumerable<PagamentoDoConvenio> pagamentos)
    {
        var porAtendimento = atendimentos.ToLookup(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase);
        var porPagamento = pagamentos.ToLookup(p => p.ConvenioCodigo, StringComparer.OrdinalIgnoreCase);
        return porAtendimento.Select(g => g.Key).Concat(porPagamento.Select(g => g.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(codigo =>
            {
                var lista = porAtendimento[codigo].OrderBy(a => a.Data)
                    .ThenBy(a => a.Paciente, StringComparer.CurrentCultureIgnoreCase).ToList();
                var pagos = porPagamento[codigo].OrderBy(p => p.RecebidoEm ?? p.Competencia).ToList();
                var linha = new LinhaDoDemonstrativo(codigo, lista, pagos, SituacaoDoDemonstrativo.Aguardando);
                return linha with { Situacao = Situacao(linha) };
            })
            .OrderBy(l => Ordem(l.Situacao))
            .ThenByDescending(l => l.Previsto)
            .ThenBy(l => l.Convenio, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static SituacaoDoDemonstrativo Situacao(LinhaDoDemonstrativo l) => l.Diferenca switch
    {
        null => SituacaoDoDemonstrativo.Aguardando,
        // D112: com atendimento sem preço, o que entrou a mais pode ser o preço que falta; não é "acima do previsto".
        > Tolerancia when l.SemPreco > 0 => SituacaoDoDemonstrativo.SemPrecoParaComparar,
        < -Tolerancia => SituacaoDoDemonstrativo.AbaixoDoPrevisto,
        > Tolerancia => SituacaoDoDemonstrativo.AcimaDoPrevisto,
        _ => SituacaoDoDemonstrativo.Pago
    };

    /// <summary>
    /// O "abaixo do previsto" soma só os convênios que pagaram menos (o que pagou a mais não compensa
    /// o outro); o "falta receber" é o previsto dos convênios que ainda não pagaram nada no mês.
    /// </summary>
    public static ResumoDoDemonstrativo Resumir(IReadOnlyList<LinhaDoDemonstrativo> linhas)
        => new(
            linhas.Sum(l => l.Previsto),
            linhas.Sum(l => l.Recebido),
            -linhas.Where(l => l.Diferenca is < -Tolerancia).Sum(l => l.Diferenca!.Value),
            linhas.Where(l => l.Recebido <= 0m).Sum(l => l.Previsto),
            linhas.Sum(l => l.SemPreco),
            linhas.Sum(l => l.Atendimentos.Count));

    /// <summary>O que pede ação vem primeiro: o que pagou abaixo, o que ainda não pagou; o pago por último.</summary>
    private static int Ordem(SituacaoDoDemonstrativo s) => s switch
    {
        SituacaoDoDemonstrativo.AbaixoDoPrevisto => 0,
        SituacaoDoDemonstrativo.Aguardando => 1,
        SituacaoDoDemonstrativo.SemPrecoParaComparar => 1,
        SituacaoDoDemonstrativo.AcimaDoPrevisto => 2,
        _ => 3
    };

    public static string Rotulo(SituacaoDoDemonstrativo s) => s switch
    {
        SituacaoDoDemonstrativo.Aguardando => "Aguardando pagamento",
        SituacaoDoDemonstrativo.AbaixoDoPrevisto => "Abaixo do previsto",
        SituacaoDoDemonstrativo.AcimaDoPrevisto => "Acima do previsto",
        SituacaoDoDemonstrativo.SemPrecoParaComparar => "Sem preço para comparar",
        _ => "Pago"
    };

    public static string Tom(SituacaoDoDemonstrativo s) => s switch
    {
        SituacaoDoDemonstrativo.AbaixoDoPrevisto => "perigo",
        SituacaoDoDemonstrativo.Aguardando => "aviso",
        SituacaoDoDemonstrativo.SemPrecoParaComparar => "aviso",
        SituacaoDoDemonstrativo.Pago => "sucesso",
        _ => "neutro"
    };

    /// <summary>
    /// Aplica os pagamentos do convênio às faixas da Previsão: o pagamento quita primeiro o que está em
    /// aberto há mais tempo (61+ dias … a vencer) e o que sobra entra como pago além do previsto. O
    /// PREVISTO não muda; só o RECEBIDO. É assim que o demonstrativo vira a fonte do "Recebido" da Previsão.
    /// </summary>
    public static IReadOnlyList<LinhaDaFaixa> AplicarNaPrevisao(
        IReadOnlyList<LinhaDaFaixa> linhas, IEnumerable<PagamentoDoConvenio> pagamentos)
    {
        var resultado = linhas.ToList();
        foreach (var porConvenio in pagamentos.GroupBy(p => CatalogoConvenios.NomeOuCodigo(p.ConvenioCodigo)))
        {
            var resta = porConvenio.Sum(p => p.Valor);
            var indices = resultado.Select((l, i) => (l, i))
                .Where(x => x.l.Convenio == porConvenio.Key && x.l.Faixa != FaixaDeVencimento.Quitada)
                .OrderByDescending(x => (int)x.l.Faixa).Select(x => x.i).ToList();
            foreach (var i in indices)
            {
                if (resta <= 0m) break;
                var l = resultado[i];
                var usa = Math.Min(Math.Max(0m, l.Previsto - l.Recebido), resta);
                if (usa <= 0m) continue;
                resultado[i] = l with { Recebido = l.Recebido + usa };
                resta -= usa;
            }
            // D112: o convênio com atendimento sem preço fica com o pagamento na linha dele — o que sobra pode ser o
            // preço que falta —, em vez de uma linha "Recebida por inteiro" com previsto R$ 0,00.
            var comSemPreco = resta > 0m
                ? resultado.FindIndex(l => l.Convenio == porConvenio.Key && l.Faixa != FaixaDeVencimento.Quitada && l.SemPreco > 0)
                : -1;
            if (comSemPreco >= 0)
            {
                resultado[comSemPreco] = resultado[comSemPreco] with { Recebido = resultado[comSemPreco].Recebido + resta };
                resta = 0m;
            }
            if (resta > 0m)
            {
                var q = resultado.FindIndex(l => l.Convenio == porConvenio.Key && l.Faixa == FaixaDeVencimento.Quitada);
                if (q >= 0) resultado[q] = resultado[q] with { Recebido = resultado[q].Recebido + resta };
                else resultado.Add(new LinhaDaFaixa(porConvenio.Key, FaixaDeVencimento.Quitada, 0, 0m, resta, 0));
            }
        }
        return resultado.OrderBy(l => l.Convenio, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.Faixa).ToList();
    }

    /// <summary>
    /// O que falta receber nas linhas da Previsão, com a regra do rodapé do D95 (D112): a conta é feita convênio a
    /// convênio e nunca fica negativa, e o que um convênio pagou além do previsto (o sem preço, por exemplo) fica à
    /// parte, sem abater o que falta dos outros.
    /// </summary>
    public static (decimal FaltaReceber, decimal PagoAlemDoPrevisto) FaltaNaPrevisao(IEnumerable<LinhaDaFaixa> linhas)
    {
        decimal falta = 0m, alem = 0m;
        foreach (var g in linhas.GroupBy(l => l.Convenio, StringComparer.CurrentCultureIgnoreCase))
        {
            var diferenca = g.Sum(l => l.Previsto) - g.Sum(l => l.Recebido);
            if (diferenca > 0m) falta += diferenca;
            else alem -= diferenca;
        }
        return (falta, alem);
    }

    /// <summary>A célula de previsto e de diferença da linha da Previsão: "sem preço" quando nada nela tem preço (D112).</summary>
    public static bool SoSemPreco(LinhaDaFaixa l) => l.Previsto <= 0m && l.SemPreco > 0;
}
