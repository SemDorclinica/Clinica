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
/// A PREVISÃO DE RECEBIMENTO do mês, o destaque da Mesa da direção ao entrar (Lucas, 21/12/2026: "a gente quer
/// ter já um bom de previsão de recebimento"; antes a Mesa abria no "Recebido"). Quanto deve entrar no mês, em
/// duas partes — particular e convênio —, com o que JÁ entrou dentro de cada uma. Nada aqui vem de guia:
/// <list type="bullet">
/// <item><b>Particular</b>: o que entrou no mês (entrada realizada, pelo dia do pagamento, sem convênio) mais o
/// que ainda vence até o fim do mês (conta a receber prevista, de hoje ao último dia). A conta que venceu antes de
/// hoje não entra: ela está em Quem me deve, e contar com ela seria prometer dinheiro atrasado.</item>
/// <item><b>Convênio</b>: os atendimentos de convênio realizados × preço da tabela cujo pagamento cai NESTE mês
/// pelo prazo do convênio (<see cref="AtendimentoNaPrevisao.RecebimentoPrevisto"/>), e o que o convênio já
/// pagou no mês (entrada realizada com convênio). Por convênio, a parte a receber é o previsto menos o que já
/// entrou, nunca abaixo de zero.</item>
/// <item><b>Convênio sem prazo</b> (ou com prazo do envio do lote, que também não tem data): os atendimentos
/// DESTE mês × tabela — o mesmo número do cartão "Convênios no mês" — menos o que o convênio já pagou pela
/// competência do mês, nunca abaixo de zero (homologação 21/12/2026: a previsão deixava R$ 31 mil de convênio
/// de fora porque nenhuma operadora tinha prazo). Sem prazo não há data honesta, então a conta supõe o mês
/// do atendimento, e a Mesa diz quanto da previsão é essa suposição (<see cref="ConvenioSemPrazoAReceber"/>).</item>
/// </list>
/// A conta a receber de convênio lançada em Contas (prevista, com convênio ou forma Convênio) não entra: o que o
/// convênio deve já vem dos atendimentos, e somar os dois contaria a mesma sessão duas vezes.
/// </summary>
public sealed record EntradaPrevistaNoMes(
    decimal ParticularRecebido,
    decimal ParticularAReceber,
    decimal ConvenioRecebido,
    decimal ConvenioAReceber,
    int AtendimentosDoConvenio,
    int AtendimentosSemPreco,
    /// <summary>
    /// Dentro de <see cref="ConvenioAReceber"/>, a parte dos convênios sem prazo de pagamento cadastrado (contada
    /// no mês do atendimento por suposição). Zero quando todos os convênios atendidos têm prazo com data.
    /// </summary>
    decimal ConvenioSemPrazoAReceber = 0m)
{
    public decimal Particular => ParticularRecebido + ParticularAReceber;
    public decimal Convenio => ConvenioRecebido + ConvenioAReceber;
    public decimal Recebido => ParticularRecebido + ConvenioRecebido;
    public decimal AReceber => ParticularAReceber + ConvenioAReceber;

    /// <summary>O número grande da Mesa: quanto deve entrar no mês (já entrou + ainda a receber).</summary>
    public decimal Total => Recebido + AReceber;

    /// <summary>Quanto do previsto já entrou, de 0 a 1 (0 sem previsão).</summary>
    public double FracaoRecebida => Total > 0m ? Math.Clamp((double)(Recebido / Total), 0, 1) : 0;
}

/// <summary>A regra de <see cref="EntradaPrevistaNoMes"/>, pura (sem banco, sem tela).</summary>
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

    /// <param name="hoje">O dia da leitura: o mês é o dele, e o particular a receber conta de hoje ao fim do mês.</param>
    /// <param name="lancamentos">As entradas e saídas do mês pela data do fluxo (as outras são ignoradas aqui).</param>
    /// <param name="atendimentos">Os atendimentos de convênio realizados, com valor de tabela e data prevista.</param>
    public static EntradaPrevistaNoMes Montar(
        DateOnly hoje,
        IEnumerable<Clinica.Domain.Entities.LancamentoFinanceiro> lancamentos,
        IEnumerable<AtendimentoNaPrevisao> atendimentos)
    {
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        bool NoMes(DateOnly? d) => d is { } x && x >= inicio && x <= fim;

        var entradas = lancamentos.Where(l => l.Tipo == Clinica.Domain.Entities.TipoLancamento.Entrada).ToList();
        var realizadas = entradas
            .Where(l => l.Status == Clinica.Domain.Entities.StatusLancamento.Realizado && NoMes(l.DataPagamento ?? l.Data))
            .ToList();
        var particularRecebido = realizadas.Where(l => !EhDeConvenio(l)).Sum(l => l.Valor);
        // Só o particular a receber: o que o convênio deve vem do atendimento × tabela, nunca do lançamento da guia.
        var particularAReceber = entradas
            .Where(l => l.Status == Clinica.Domain.Entities.StatusLancamento.Previsto && !EhDeConvenio(l)
                        && l.CodigoFaturamentoId is null
                        && (l.DataVencimento ?? l.Data) is var v && v >= hoje && v <= fim)
            .Sum(l => l.Valor);

        var doConvenio = realizadas.Where(EhDeConvenio).ToList();
        var pagoPorConvenio = PorConvenio(doConvenio);
        // O que o convênio pagou PELA COMPETÊNCIA do mês (a data do lançamento no mês, pago no mês): é o que se
        // desconta dos atendimentos do mês sem prazo. O pagamento de novembro que caiu em dezembro entrou, mas não
        // paga a sessão de dezembro.
        var pagoPeloMes = PorConvenio(doConvenio.Where(l => NoMes(l.Data)));

        // Com prazo: o atendimento (de qualquer mês da janela) cujo pagamento cai neste mês.
        var previstos = atendimentos.Where(a => NoMes(a.RecebimentoPrevisto)).ToList();
        var previstoPorConvenio = previstos
            .GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Valor), StringComparer.OrdinalIgnoreCase);
        var comPrazoAReceber = previstoPorConvenio
            .Sum(c => Math.Max(0m, c.Value - pagoPorConvenio.GetValueOrDefault(c.Key)));

        // Sem prazo (ou prazo do envio do lote): sem data, conta o atendimento deste mês no próprio mês. O prazo é
        // do convênio, então um convênio cai inteiro num lado ou no outro, e nenhum pagamento é descontado duas vezes.
        var semData = atendimentos.Where(a => a.RecebimentoPrevisto is null && a.Data >= inicio && a.Data <= fim).ToList();
        var semPrazoAReceber = semData
            .GroupBy(a => a.ConvenioCodigo, StringComparer.OrdinalIgnoreCase)
            .Sum(g => Math.Max(0m, g.Sum(a => a.Valor) - pagoPeloMes.GetValueOrDefault(g.Key)));

        var contados = previstos.Concat(semData).ToList();
        return new EntradaPrevistaNoMes(
            particularRecebido,
            particularAReceber,
            doConvenio.Sum(l => l.Valor),
            comPrazoAReceber + semPrazoAReceber,
            contados.Count,
            contados.Count(a => a.SemPreco),
            semPrazoAReceber);
    }

    /// <summary>O valor por código de convênio (o pagamento de forma Convênio sem código entra no total, não aqui).</summary>
    private static Dictionary<string, decimal> PorConvenio(IEnumerable<Clinica.Domain.Entities.LancamentoFinanceiro> lancamentos)
        => lancamentos
            .Select(l => (Codigo: CodigoDoConvenio(l), l.Valor))
            .Where(x => x.Codigo is not null)
            .GroupBy(x => x.Codigo!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Valor), StringComparer.OrdinalIgnoreCase);
}
