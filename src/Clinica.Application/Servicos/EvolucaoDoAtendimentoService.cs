using Clinica.Domain;

namespace Clinica.Application.Servicos;

/// <summary>
/// Um mês da evolução do atendimento convênio: o que as sessões realizadas valem pela tabela,
/// quanto o repasse calculado paga por elas e quanto do convênio entrou (recebido realizado).
/// Tudo parte do ATENDIMENTO — a guia não entra nos números.
/// </summary>
public sealed record MesDaEvolucao(ProducaoDoMes Producao, decimal Repasse, decimal Recebido)
{
    public int Ano => Producao.Ano;
    public int Mes => Producao.Mes;
    public string Rotulo => Producao.Rotulo;
    public int Atendimentos => Producao.Atendimentos;
    public int SemPreco => Producao.SemPreco;
    public int ComPreco => Producao.ComPreco;
    public decimal Valor => Producao.Valor;
    public decimal? ValorMedio => Producao.ValorMedio;
}

/// <summary>
/// Evolução mês a mês da Gestão (Produção pela tabela). Lê a produção pela tabela, o repasse
/// calculado (<see cref="RepasseService.DoMesAsync"/>, só convênio) e o recebido realizado
/// (o pagamento do convênio pela competência, <see cref="RentabilidadeConvenioService.ResumoAsync"/>),
/// um mês de cada vez: são leituras SEQUENCIAIS sobre o mesmo repositório — nada de
/// <c>Task.WhenAll</c>. Cada mês custa uma ida ao banco por fonte; a janela de 12 meses são
/// 12 rodadas dessas leituras a cada troca de período.
/// </summary>
public sealed class EvolucaoDoAtendimentoService
{
    private readonly ProducaoPorAtendimentoService _producao;
    private readonly RepasseService _repasse;
    private readonly RentabilidadeConvenioService _rentabilidade;

    public EvolucaoDoAtendimentoService(
        ProducaoPorAtendimentoService producao,
        RepasseService repasse,
        RentabilidadeConvenioService rentabilidade)
    {
        _producao = producao;
        _repasse = repasse;
        _rentabilidade = rentabilidade;
    }

    public async Task<IReadOnlyList<MesDaEvolucao>> MontarAsync(
        DateOnly referencia, int meses = 6, CancellationToken ct = default)
    {
        var producao = await _producao.ComparativoMensalAsync(referencia, meses, ct);

        var repasse = new Dictionary<(int, int), decimal>();
        var recebido = new Dictionary<(int, int), decimal>();
        foreach (var m in producao)
        {
            var inicio = new DateOnly(m.Ano, m.Mes, 1);
            var fim = inicio.AddMonths(1).AddDays(-1);

            var linhas = await _repasse.DoMesAsync(inicio, ct);
            repasse[(m.Ano, m.Mes)] = Repasse(linhas.SelectMany(l => l.Itens));

            var resumo = await _rentabilidade.ResumoAsync(inicio, fim, ct);
            recebido[(m.Ano, m.Mes)] = resumo.Recebido;
        }

        return Compor(producao, repasse, recebido);
    }

    /// <summary>
    /// O repasse de convênio do mês: os itens do repasse que não são particulares. Particular
    /// tem o próprio circuito (pacote, caixa) e não entra na produção de convênio.
    /// </summary>
    public static decimal Repasse(IEnumerable<Modelos.ItemDoRepasseDoMes> itens)
        => itens.Where(i => !string.Equals(i.ConvenioCodigo, RegraDoRepasse.CodigoParticular, StringComparison.OrdinalIgnoreCase))
            .Sum(i => i.Valor);

    /// <summary>Junta as três fontes mês a mês. Mês sem repasse ou sem recebido vale zero.</summary>
    public static IReadOnlyList<MesDaEvolucao> Compor(
        IReadOnlyList<ProducaoDoMes> producao,
        IReadOnlyDictionary<(int, int), decimal> repasse,
        IReadOnlyDictionary<(int, int), decimal> recebido)
        => producao.Select(m => new MesDaEvolucao(
            m,
            repasse.GetValueOrDefault((m.Ano, m.Mes)),
            recebido.GetValueOrDefault((m.Ano, m.Mes)))).ToList();
}
