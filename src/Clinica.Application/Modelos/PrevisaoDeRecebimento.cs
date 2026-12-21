using Clinica.Application.Servicos;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// Um ATENDIMENTO de convênio realizado no mês como a previsão o enxerga (dez/2026 — decisão da
/// direção: "nada, nada se baseia por guia"). <see cref="Valor"/> é o atendimento × preço da tabela,
/// a MESMA leitura da aba Produção pela tabela (<see cref="ProducaoPorAtendimentoService"/>): o que
/// tem preço entra, e <see cref="SemPreco"/> marca o atendimento que tem alguma parte sem preço
/// (contado, a parte sem preço fora da soma). <see cref="RecebimentoPrevisto"/> vem do prazo de
/// pagamento do convênio; nulo quando não há prazo informado ou quando ele conta do envio do lote.
/// A guia, a baixa e o lançamento ligado ao código não entram aqui.
/// </summary>
public sealed record AtendimentoNaPrevisao(
    int AtendimentoId,
    DateOnly Data,
    string Paciente,
    string? Profissional,
    string? LancadoPor,
    string ConvenioCodigo,
    decimal Valor,
    bool SemPreco,
    DateOnly? RecebimentoPrevisto)
{
    public string Convenio => CatalogoConvenios.NomeOuCodigo(ConvenioCodigo);
}

/// <summary>Os avisos curtos da Mesa, repetidos na Previsão: prazo não informado e preço faltando.</summary>
public sealed record AvisosDaPrevisao(IReadOnlyList<string> ConveniosSemPrazo, IReadOnlyList<string> AvisosDePreco)
{
    /// <summary>
    /// As pendências de cadastro que mudam a previsão: cada operadora sem prazo e cada par convênio × tipo
    /// sem preço. É o número do setor Convênios (<see cref="ContadoresDosSetoresService.ContarConvenios"/>) e
    /// o da frase da Previsão por convênio e faixa, que juntava as operadoras sem prazo numa linha e contava
    /// uma só (homologação do PR 108, D45: contador 6, tela 3).
    /// </summary>
    public int Pendencias => ConveniosSemPrazo.Count + AvisosDePreco.Count;

    /// <summary>A frase do aviso da Previsão, com o número do contador.</summary>
    public string Frase => Pendencias == 1
        ? "1 pendência de cadastro muda esta previsão"
        : $"{Pendencias} pendências de cadastro mudam esta previsão";

    /// <summary>
    /// A linha das operadoras sem prazo: uma só, porque a aba Prazos resolve todas, e com quantas são, para a
    /// lista fechar com a frase. Nula quando todas têm prazo.
    /// </summary>
    public string? LinhaDoPrazo => ConveniosSemPrazo.Count switch
    {
        0 => null,
        1 => $"Prazo de pagamento não informado: {ConveniosSemPrazo[0]}. A data de recebimento fica em aberto até a direção informar o prazo.",
        var n => $"Prazo de pagamento não informado em {n} operadoras: {string.Join(", ", ConveniosSemPrazo)}. A data de recebimento fica em aberto até a direção informar o prazo."
    };
}

/// <summary>Um horário ainda por vir, de paciente de convênio, até o fim do mês.</summary>
public sealed record AgendadoNaPrevisao(string ConvenioCodigo, decimal? PrecoDeTabela);

/// <summary>Um valor e quantos atendimentos o formam.</summary>
public sealed record FaixaDaPrevisao(decimal Valor, int Atendimentos);

/// <summary>
/// Um convênio na previsão: o que os atendimentos do mês valem pela tabela, quantos foram, quantos têm
/// parte sem preço, o que o convênio já pagou pelo mês (à parte: NUNCA somado ao produzido) e quando
/// o dinheiro deve chegar pelo prazo informado.
/// </summary>
public sealed record ConvenioNaPrevisao(
    string ConvenioCodigo,
    string Convenio,
    decimal Produzido,
    int Atendimentos,
    int SemPreco,
    decimal Recebido,
    string Prazo,
    DateOnly? RecebimentoPrevisto)
{
    /// <summary>A frase curta de quando recebe: "recebe até 17/01", "45 dias do envio do lote" ou "sem prazo".</summary>
    public string Quando => RecebimentoPrevisto is { } d
        ? $"recebe até {d:dd/MM}"
        : Prazo;
}

/// <summary>
/// A previsão do mês dos convênios: a produção pela tabela dos atendimentos realizados (o total), o que
/// já foi pago pelo mês (informação à parte) e o agendado até o fim do mês (fora do total).
/// <see cref="Fecha"/> é o invariante que o teste exige: o total é a soma dos convênios.
/// </summary>
public sealed record PrevisaoDeRecebimento(
    decimal Produzido,
    int Atendimentos,
    int SemPreco,
    decimal RecebidoDoMes,
    FaixaDaPrevisao SeTodosVierem,
    decimal? Meta,
    IReadOnlyList<ConvenioNaPrevisao> PorConvenio,
    IReadOnlyList<string>? ConveniosSemPrazo = null,
    IReadOnlyList<string>? AvisosDePreco = null)
{
    /// <summary>O número do cartão: a produção pela tabela dos convênios no mês.</summary>
    public decimal Total => Produzido;

    /// <summary>
    /// Quanto da meta de PRODUÇÃO a produção dos convênios cobre, de 0 a 1+ (nulo sem meta). Produção com
    /// produção: a meta é a da régua (atendimento × tabela), nunca comparada com dinheiro recebido.
    /// </summary>
    public double? FracaoDaMeta => Meta is > 0m ? (double)(Produzido / Meta.Value) : null;

    public bool Fecha =>
        Produzido == PorConvenio.Sum(c => c.Produzido)
        && Atendimentos == PorConvenio.Sum(c => c.Atendimentos)
        && SemPreco == PorConvenio.Sum(c => c.SemPreco)
        && RecebidoDoMes == PorConvenio.Sum(c => c.Recebido);
}

/// <summary>A regra da previsão, pura (sem banco, sem tela).</summary>
public static class PrevisaoDeRecebimentoDoMes
{
    /// <summary>"sem prazo", "30 dias do atendimento", "45 dias do fim do mês", "30 dias do envio do lote".</summary>
    public static string DescreverPrazo(PrazoDePagamento? prazo) => prazo switch
    {
        null => "sem prazo",
        { Referencia: "Competencia" } => $"{prazo.Dias} dias do fim do mês",
        { Referencia: "EnvioDoLote" } => $"{prazo.Dias} dias do envio do lote",
        _ => $"{prazo.Dias} dias do atendimento"
    };

    /// <summary>
    /// Quando o atendimento deve ser pago pelo prazo do convênio: da data do atendimento ou do fim do mês
    /// dele. Do envio do lote não há data honesta a afirmar aqui (o lote é do faturamento), e sem prazo
    /// também não: nos dois casos, nulo.
    /// </summary>
    public static DateOnly? RecebimentoPrevisto(DateOnly atendimento, PrazoDePagamento? prazo) => prazo switch
    {
        null => null,
        { Referencia: "EnvioDoLote" } => null,
        { Referencia: "Competencia" } => new DateOnly(atendimento.Year, atendimento.Month, 1).AddMonths(1).AddDays(-1).AddDays(prazo.Dias),
        _ => atendimento.AddDays(prazo.Dias)
    };

    public static PrevisaoDeRecebimento Montar(
        IReadOnlyList<AtendimentoNaPrevisao> atendimentos,
        IReadOnlyList<AgendadoNaPrevisao> agendados,
        decimal? meta,
        IReadOnlyDictionary<string, decimal>? pagamentosDoConvenio = null,
        IReadOnlyDictionary<string, PrazoDePagamento>? prazos = null)
    {
        var pagos = pagamentosDoConvenio ?? new Dictionary<string, decimal>();
        var codigos = atendimentos.Select(a => a.ConvenioCodigo)
            .Concat(pagos.Where(p => p.Value > 0m).Select(p => p.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var linhas = codigos.Select(codigo =>
            {
                var doConvenio = atendimentos.Where(a => string.Equals(a.ConvenioCodigo, codigo, StringComparison.OrdinalIgnoreCase)).ToList();
                var prazo = prazos?.GetValueOrDefault(codigo);
                return new ConvenioNaPrevisao(
                    codigo,
                    CatalogoConvenios.NomeOuCodigo(codigo),
                    doConvenio.Sum(a => a.Valor),
                    doConvenio.Count,
                    doConvenio.Count(a => a.SemPreco),
                    pagos.Where(p => string.Equals(p.Key, codigo, StringComparison.OrdinalIgnoreCase) && p.Value > 0m).Sum(p => p.Value),
                    DescreverPrazo(prazo),
                    doConvenio.Select(a => a.RecebimentoPrevisto).Where(d => d is not null).DefaultIfEmpty(null).Max());
            })
            .OrderByDescending(l => l.Produzido).ThenByDescending(l => l.SemPreco).ThenBy(l => l.Convenio)
            .ToList();

        var seVierem = agendados.Where(a => a.PrecoDeTabela is > 0m).ToList();
        return new PrevisaoDeRecebimento(
            linhas.Sum(l => l.Produzido),
            linhas.Sum(l => l.Atendimentos),
            linhas.Sum(l => l.SemPreco),
            linhas.Sum(l => l.Recebido),
            new FaixaDaPrevisao(seVierem.Sum(a => a.PrecoDeTabela!.Value), seVierem.Count),
            meta is > 0m ? meta : null,
            linhas);
    }
}

/// <summary>
/// O que é dinheiro de convênio e até onde ler os atendimentos: as peças que a previsão usa. A conta de quanto entra no
/// mês é de <see cref="RegraDaPrevisao"/>, a única (dez/2026: a Visão geral tinha uma conta própria, só com particular e
/// convênio, e o cartão contava pelo dia em que passou).
/// </summary>
public static class EntradaDoMes
{
    /// <summary>
    /// Quantos dias para trás os atendimentos podem estar e ainda cair neste mês pelo prazo: o maior prazo
    /// informado mais um mês (o prazo "do fim do mês" conta do último dia do mês do atendimento), no máximo 400.
    /// </summary>
    public static int JanelaDosAtendimentos(IEnumerable<PrazoDePagamento> prazos)
        => Math.Min(400, prazos.Select(p => p.Dias).DefaultIfEmpty(0).Max() + 31);

    /// <summary>
    /// O lançamento é de convênio (o pagador é um convênio, nem particular nem a definir)? A forma Convênio também
    /// conta, com ou sem código: a conta a receber de convênio lançada à mão em Contas não pode virar particular a
    /// receber, senão somaria com os atendimentos do mesmo convênio.
    /// </summary>
    public static bool EhDeConvenio(Clinica.Domain.Entities.LancamentoFinanceiro l)
        => CodigoDoConvenio(l) is not null || l.FormaPagamento == Clinica.Domain.Entities.FormaPagamento.Convenio;

    /// <summary>O código do convênio que pagou, ou nulo quando o lançamento não diz (particular, a definir, sem código).</summary>
    public static string? CodigoDoConvenio(Clinica.Domain.Entities.LancamentoFinanceiro l)
    {
        var codigo = l.ConvenioCodigo ?? l.Convenio?.ToString();
        return string.IsNullOrWhiteSpace(codigo)
               || string.Equals(codigo, Clinica.Domain.Entities.ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase)
               || string.Equals(codigo, Clinica.Domain.Entities.ConvenioCadastro.CodigoADefinir, StringComparison.OrdinalIgnoreCase)
            ? null
            : codigo;
    }
}
