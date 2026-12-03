using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Uma entrada REALIZADA de convênio no caixa: depósito da operadora ou receita de uma guia.</summary>
public sealed record EntradaDeConvenio(
    int Id,
    string? ConvenioCodigo,
    Convenio? Convenio,
    DateOnly Recebido,
    decimal Valor,
    int? CodigoFaturamentoId,
    string? Referencia,
    string Descricao,
    string? CriadoPor);

/// <summary>Um mês de competência de uma operadora: o que se produziu, o que se espera e o que falta.</summary>
public sealed record CompetenciaDaProvisao(DateOnly Mes, decimal Produzido, decimal Esperado, decimal Recebido, int GuiasSemPreco)
{
    public decimal AReceber => Esperado - Recebido;
}

/// <summary>
/// Uma operadora na provisão (ou o total).
/// </summary>
/// <param name="PerdaPercentual">A perda esperada cadastrada; NULO quando ninguém cadastrou (a conta usa zero e a tela avisa).</param>
/// <param name="Esperado">Produzido menos a perda esperada: o que a clínica conta receber.</param>
/// <param name="Recebido">Tudo o que entrou da operadora desde o início da conta.</param>
/// <param name="AReceber">Esperado ainda não coberto pelo que entrou.</param>
/// <param name="Faixas">O a receber pela idade da competência, na ordem de <see cref="LeituraDaProvisao.Faixas"/>.</param>
/// <param name="Excedente">Entrou mais do que o esperado: perda menor que a cadastrada, preço defasado ou produção de antes do início.</param>
public sealed record LinhaDaProvisao(
    string Codigo,
    string Operadora,
    decimal? PerdaPercentual,
    decimal Produzido,
    decimal PerdaEsperada,
    decimal Esperado,
    decimal Recebido,
    decimal AReceber,
    IReadOnlyList<decimal> Faixas,
    decimal Excedente,
    int GuiasSemPreco,
    IReadOnlyList<CompetenciaDaProvisao> Competencias);

/// <summary>O a receber das operadoras em três cenários; ver <see cref="ProvisaoPorOperadora.Faixa"/>.</summary>
public sealed record FaixaDoAReceber(decimal Pessimista, decimal Provavel, decimal Otimista);

/// <summary>A provisão da clínica: uma linha por operadora (maior a receber primeiro), o total e os depósitos lidos.</summary>
public sealed record ProvisaoPorOperadora(
    DateOnly Inicio,
    DateOnly Hoje,
    IReadOnlyList<LinhaDaProvisao> Linhas,
    LinhaDaProvisao Total,
    IReadOnlyList<EntradaDeConvenio> Entradas)
{
    public bool Vazia => Linhas.Count == 0;

    /// <summary>
    /// A PREVISÃO EM FAIXA do que as operadoras ainda devem. Três contas DECLARADAS, sem percentual inventado:
    /// pessimista = o provável sem as competências com mais de 90 dias (dinheiro velho pode não vir);
    /// provável = o a receber com a perda cadastrada; otimista = as mesmas competências a tabela cheia.
    /// </summary>
    public FaixaDoAReceber Faixa()
    {
        var abertas = Linhas.SelectMany(l => l.Competencias).Where(c => c.AReceber > 0m).ToList();
        return new FaixaDoAReceber(
            Total.AReceber - Total.Faixas[^1],
            Total.AReceber,
            abertas.Sum(c => c.Produzido - c.Recebido));
    }
    public int SemPerdaCadastrada => Linhas.Count(l => l.PerdaPercentual is null && l.Produzido > 0m);
}

/// <summary>
/// PROVISÃO POR OPERADORA (dez/2026, decisão da direção: a receita de convênio nasce no ATENDIMENTO,
/// a preço de tabela, e a operadora paga um depósito só, semanas depois, sem dizer de qual guia).
///
/// Responde "quanto cada operadora ainda deve, e há quanto tempo". Cinco decisões:
///
/// 1. <b>O produzido é o MESMO do Demonstrativo do mês</b>: as mesmas sessões, a mesma tabela de
///    preços, o mesmo <see cref="PrecoConvenioService.Escolher"/>. Guia sem preço fica FORA e é contada.
/// 2. <b>A perda esperada é um percentual que a GESTORA cadastra por operadora</b> (glosa, tabela
///    defasada). Sem cadastro a conta usa zero e a tela DIZ que usou — não inventamos percentual.
/// 3. <b>O que entrou é o CAIXA</b>: toda entrada realizada com forma "Convênio" e operadora — o
///    depósito lançado aqui e a receita de guia lançada na Conciliação. Uma verdade só; lançar o
///    mesmo dinheiro pelas duas portas contaria duas vezes, e o formulário avisa.
/// 4. <b>O depósito abate a competência MAIS ANTIGA em aberto</b> daquela operadora. A clínica não
///    sabe de qual guia veio o dinheiro; afirmar uma competência seria garantia aparente.
/// 5. <b>A conta começa num mês</b> (<see cref="ParametrosService.InicioDaProvisaoAsync"/>): produção
///    e depósitos anteriores não entram, senão o primeiro depósito abateria um passado que ninguém provisionou.
///
/// Só leitura (fora o registro do depósito), SEQUENCIAL no mesmo repositório.
/// </summary>
public sealed class ProvisaoPorOperadoraService(
    IClinicaRepositorio repo, PrecoConvenioService precos, ParametrosService parametros, FinanceiroService financeiro)
{
    public async Task<ProvisaoPorOperadora> GerarAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = await parametros.InicioDaProvisaoAsync(hoje, ct);
        var sessoes = await repo.SessoesDoDemonstrativoAsync(inicio, hoje, ct);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var perdas = await parametros.PerdaEsperadaPorConvenioAsync(ct);
        var entradas = await repo.EntradasDeConvenioAsync(inicio, ct);
        return Montar(inicio, hoje, sessoes, tabela, perdas, entradas);
    }

    /// <summary>A conta inteira, pura.</summary>
    public static ProvisaoPorOperadora Montar(
        DateOnly inicio,
        DateOnly hoje,
        IReadOnlyList<SessaoDoDemonstrativo> sessoes,
        IReadOnlyList<PrecoConvenio> tabela,
        IReadOnlyDictionary<string, decimal> perdas,
        IReadOnlyList<EntradaDeConvenio> entradas)
    {
        var produzido = new Dictionary<string, SortedDictionary<DateOnly, (decimal Valor, int SemPreco)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sessoes)
        {
            var codigo = string.IsNullOrWhiteSpace(s.ConvenioCodigo) ? s.Convenio.ToString() : s.ConvenioCodigo;
            if (s.Particular || !CatalogoConvenios.GeraGuia(codigo)) continue;
            if (!produzido.TryGetValue(codigo, out var meses)) produzido[codigo] = meses = [];
            var mes = new DateOnly(s.Data.Year, s.Data.Month, 1);
            var (valor, semPreco) = meses.GetValueOrDefault(mes);
            foreach (var guia in s.Guias.Where(c => c.Status is StatusCodigo.Aberto or StatusCodigo.Baixado))
            {
                var preco = PrecoConvenioService.Escolher(tabela, codigo, guia.Tipo, s.Data, guia.Especialidade ?? s.EspecialidadeConsulta);
                if (preco is null) semPreco++;
                else valor += preco.Valor;
            }
            meses[mes] = (valor, semPreco);
        }

        // Entrada de "convênio" que não é de operadora (particular, a definir) não é dívida de ninguém: fica de fora.
        entradas = entradas.Where(e => CatalogoConvenios.GeraGuia(CodigoDaEntrada(e))).ToList();
        var recebido = entradas
            .GroupBy(CodigoDaEntrada, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Valor), StringComparer.OrdinalIgnoreCase);

        var linhas = new List<LinhaDaProvisao>();
        foreach (var codigo in produzido.Keys.Union(recebido.Keys, StringComparer.OrdinalIgnoreCase))
        {
            decimal? perda = perdas.TryGetValue(codigo, out var p) ? p : null;
            var fator = 1m - (perda ?? 0m) / 100m;
            var saldo = recebido.GetValueOrDefault(codigo);
            var total = saldo;
            var competencias = new List<CompetenciaDaProvisao>();
            var faixas = new decimal[LeituraDaProvisao.Faixas.Count];
            if (produzido.TryGetValue(codigo, out var meses))
            {
                foreach (var (mes, m) in meses) // do mais antigo para o mais novo: é a ordem do abatimento
                {
                    var esperado = Math.Round(m.Valor * fator, 2, MidpointRounding.AwayFromZero);
                    var abatido = Math.Min(saldo, esperado);
                    saldo -= abatido;
                    var c = new CompetenciaDaProvisao(mes, m.Valor, esperado, abatido, m.SemPreco);
                    competencias.Add(c);
                    faixas[LeituraDaProvisao.FaixaDe(mes, hoje)] += c.AReceber;
                }
            }
            var prod = competencias.Sum(c => c.Produzido);
            var esp = competencias.Sum(c => c.Esperado);
            // Operadora só com sessões sem guia que valha (nada produzido, nada sem preço, nada recebido) não tem linha.
            if (prod == 0m && total == 0m && competencias.All(c => c.GuiasSemPreco == 0)) continue;
            linhas.Add(new LinhaDaProvisao(codigo, CatalogoConvenios.NomeOuCodigo(codigo), perda, prod, prod - esp, esp, total,
                competencias.Sum(c => c.AReceber), faixas, saldo, competencias.Sum(c => c.GuiasSemPreco), competencias));
        }

        var ordenadas = linhas
            .OrderByDescending(l => l.AReceber)
            .ThenBy(l => l.Operadora, StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), true))
            .ToList();
        var soma = new LinhaDaProvisao("", "Total", null,
            ordenadas.Sum(l => l.Produzido), ordenadas.Sum(l => l.PerdaEsperada), ordenadas.Sum(l => l.Esperado),
            ordenadas.Sum(l => l.Recebido), ordenadas.Sum(l => l.AReceber),
            Enumerable.Range(0, LeituraDaProvisao.Faixas.Count).Select(i => ordenadas.Sum(l => l.Faixas[i])).ToList(),
            ordenadas.Sum(l => l.Excedente), ordenadas.Sum(l => l.GuiasSemPreco), []);
        return new ProvisaoPorOperadora(inicio, hoje, ordenadas, soma,
            entradas.OrderByDescending(e => e.Recebido).ThenByDescending(e => e.Id).ToList());
    }

    private static string CodigoDaEntrada(EntradaDeConvenio e)
        => string.IsNullOrWhiteSpace(e.ConvenioCodigo) ? (e.Convenio?.ToString() ?? string.Empty) : e.ConvenioCodigo;

    /// <summary>
    /// Registra o DEPÓSITO de uma operadora: uma entrada realizada no caixa, forma "Convênio", sem guia.
    /// É o <see cref="FinanceiroService.LancarAsync"/> de sempre (caixa do dia aberto, auditoria no mesmo commit).
    /// </summary>
    public Task<LancamentoFinanceiro> RegistrarDepositoAsync(
        string convenioCodigo, DateOnly recebidoEm, decimal valor, string? referencia, string? observacao,
        string? operador, DateOnly hoje, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(convenioCodigo)) throw new InvalidOperationException("Escolha a operadora que pagou.");
        if (recebidoEm > hoje) throw new InvalidOperationException("O depósito não pode ter data futura: lance quando o dinheiro cair.");
        if (valor <= 0m) throw new InvalidOperationException("Informe o valor que caiu na conta.");
        if (!CatalogoConvenios.GeraGuia(convenioCodigo)) throw new InvalidOperationException("Este convênio não fatura guia: não há depósito de operadora para ele.");
        var familia = CatalogoConvenios.Familia(convenioCodigo);
        return financeiro.LancarAsync(
            recebidoEm, TipoLancamento.Entrada, LeituraDaProvisao.DescricaoDoDeposito(convenioCodigo), valor,
            StatusLancamento.Realizado, FormaPagamento.Convenio,
            convenio: familia, convenioCodigo: convenioCodigo.Trim(),
            observacoes: string.IsNullOrWhiteSpace(observacao) ? null : observacao.Trim(),
            dataPagamento: recebidoEm, operador: operador, ct: ct, documentoReferencia: referencia);
    }
}

/// <summary>
/// O resultado GERENCIAL do mês (dez/2026): a competência, com os convênios pelo que o mês PRODUZIU
/// (tabela menos a perda esperada) no lugar do que as operadoras pagaram nele.
/// </summary>
/// <param name="ProvisaoDosConvenios">Produzido do mês a preço de tabela, menos a perda esperada.</param>
/// <param name="ConveniosNaCompetencia">Entradas de operadora com data no mês — saem, para não contar duas vezes.</param>
public sealed record ResultadoGerencial(
    decimal ReceitaDaCompetencia,
    decimal ConveniosNaCompetencia,
    decimal ProvisaoDosConvenios,
    decimal Deducoes,
    decimal Despesas,
    int GuiasSemPreco,
    int OperadorasSemPerda)
{
    public decimal Receita => ReceitaDaCompetencia - ConveniosNaCompetencia + ProvisaoDosConvenios;
    public decimal Resultado => Receita - Deducoes - Despesas;
    public bool Prejuizo => Resultado < 0m;
    public double? Margem => Receita > 0m ? Math.Round((double)(Resultado / Receita) * 100.0, 1) : null;
}

/// <summary>
/// Monta o resultado gerencial de um mês: a MESMA competência do <see cref="ResultadoMensalService"/> e a
/// MESMA provisão da aba "A receber das operadoras" (só o mês pedido, sem abater depósito: aqui a pergunta
/// é quanto o mês valeu, não quanto falta entrar). Só leitura, sequencial.
/// </summary>
public sealed class ResultadoGerencialService(IClinicaRepositorio repo, PrecoConvenioService precos, ParametrosService parametros)
{
    public async Task<ResultadoGerencial> DoMesAsync(int ano, int mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(ano, mes, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var lancamentos = await repo.LancamentosDatadosNoPeriodoAsync(inicio, fim, ct);
        var sessoes = await repo.SessoesDoDemonstrativoAsync(inicio, fim, ct);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var perdas = await parametros.PerdaEsperadaPorConvenioAsync(ct);
        var provisao = ProvisaoPorOperadoraService.Montar(inicio, fim, sessoes, tabela, perdas, []);
        return Apurar(ano, mes, lancamentos, provisao);
    }

    /// <summary>A conta, pura.</summary>
    public static ResultadoGerencial Apurar(int ano, int mes, IReadOnlyList<Modelos.LancamentoDatado> lancamentos, ProvisaoPorOperadora provisao)
    {
        var c = ResultadoMensalService.ApurarCompetencia(ano, mes, lancamentos, null, null);
        var convenios = lancamentos
            .Where(l => l.Status != StatusLancamento.Cancelado && l.Tipo == TipoLancamento.Entrada && l.DeOperadora)
            .Where(l => l.Data.Year == ano && l.Data.Month == mes)
            .Sum(l => l.Valor);
        return new ResultadoGerencial(c.Receita, convenios, provisao.Total.Esperado, c.Deducoes, c.Despesas,
            provisao.Total.GuiasSemPreco, provisao.SemPerdaCadastrada);
    }
}

/// <summary>O que a aba "A receber das operadoras" AFIRMA: frases e faixas aqui, com teste; a tela só desenha.</summary>
public static class LeituraDaProvisao
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>As faixas do a receber, pela idade da competência (dias desde o FIM do mês dela).</summary>
    public static readonly IReadOnlyList<string> Faixas = ["Mês corrente", "Até 30 dias", "31 a 60 dias", "61 a 90 dias", "Mais de 90 dias"];

    public const string Subtitulo =
        "Quanto cada operadora ainda deve: o produzido a preço de tabela, menos a perda esperada, menos o que já entrou no caixa.";

    public static int FaixaDe(DateOnly mes, DateOnly hoje)
    {
        var fim = new DateOnly(mes.Year, mes.Month, 1).AddMonths(1).AddDays(-1);
        var dias = hoje.DayNumber - fim.DayNumber;
        return dias switch { <= 0 => 0, <= 30 => 1, <= 60 => 2, <= 90 => 3, _ => 4 };
    }

    public static string TomDaFaixa(int faixa) => faixa switch { 0 or 1 => "neutro", 2 => "aviso", _ => "perigo" };

    public static string Perda(decimal? percentual)
        => percentual is { } p ? p.ToString("0.##", PtBr) + "%" : "não cadastrada";

    public static string Mes(DateOnly mes) => PtBr.TextInfo.ToTitleCase(mes.ToString("MMM/yyyy", PtBr).Replace(".", ""));

    public static string Desde(DateOnly inicio) => $"A conta começa em {inicio.ToString("MMMM 'de' yyyy", PtBr)}: produção e depósitos anteriores não entram.";

    /// <summary>O aviso de operadoras sem perda cadastrada; nulo quando todas têm.</summary>
    public static string? AvisoSemPerda(int operadoras) => operadoras switch
    {
        0 => null,
        1 => "1 operadora está sem perda esperada cadastrada: a conta dela usa 0% e o a receber pode estar maior que o real.",
        _ => $"{operadoras} operadoras estão sem perda esperada cadastrada: a conta delas usa 0% e o a receber pode estar maior que o real."
    };

    /// <summary>O aviso de guias sem preço; nulo quando todas têm.</summary>
    public static string? AvisoSemPreco(int guias) => guias switch
    {
        0 => null,
        1 => "1 guia sem preço na tabela ficou fora do produzido. Cadastre o preço em Administração › Preços de convênio.",
        _ => $"{guias} guias sem preço na tabela ficaram fora do produzido. Cadastre os preços em Administração › Preços de convênio."
    };

    public static string NotaDoExcedente(decimal valor)
        => $"Entrou {valor.ToString("C", PtBr)} além do esperado: perda menor que a cadastrada, preço defasado ou pagamento de produção anterior ao início da conta.";

    public const string NotaDoPessimista = "Sem as competências encerradas há mais de 90 dias";
    public const string NotaDoProvavel = "Com a perda esperada cadastrada";
    public const string NotaDoOtimista = "Se as operadoras pagarem a tabela cheia";
    public const string SemDataDeOperadora =
        "Não entra na linha do tempo: as operadoras não têm data de pagamento cadastrada. É quanto ainda deve entrar, não quando.";

    public const string RegimeGerencial =
        "Gerencial: a competência, com os convênios pelo que o mês PRODUZIU a preço de tabela menos a perda esperada, no lugar do que as operadoras pagaram no mês.";

    /// <summary>A frase sob a coluna gerencial: de onde vem a diferença para a competência.</summary>
    public static string ResumoGerencial(ResultadoGerencial g)
        => $"No gerencial entram {g.ProvisaoDosConvenios.ToString("C", PtBr)} de convênios produzidos no mês"
           + (g.ConveniosNaCompetencia > 0m ? $" e saem {g.ConveniosNaCompetencia.ToString("C", PtBr)} que as operadoras pagaram nele (produção de outros meses)." : ".");

    /// <summary>O que deixa o gerencial menos confiável; nulo quando nada.</summary>
    public static string? RessalvaDoGerencial(ResultadoGerencial g)
    {
        var partes = new[] { AvisoSemPreco(g.GuiasSemPreco), AvisoSemPerda(g.OperadorasSemPerda) }.Where(p => p is not null).ToList();
        return partes.Count == 0 ? null : string.Join(" ", partes);
    }

    public static string DescricaoDoDeposito(string convenioCodigo) => $"Depósito de {CatalogoConvenios.NomeOuCodigo(convenioCodigo)}";

    public static string OrigemDaEntrada(EntradaDeConvenio e) => e.CodigoFaturamentoId is null ? "Depósito" : "Receita de guia";

    /// <summary>Lê o percentual digitado ("12,5" ou "12.5"); nulo quando não é um número entre 0 e 100.</summary>
    public static decimal? LerPercentual(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpo = texto.Trim().TrimEnd('%').Trim().Replace(',', '.');
        return decimal.TryParse(limpo, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && p is >= 0m and <= 100m
            ? Math.Round(p, 2) : null;
    }
}
