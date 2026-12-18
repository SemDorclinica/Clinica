using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Quanto um convênio rendeu no período, pela ótica da GESTÃO (dez/2026): tudo se conta pelo
/// ATENDIMENTO realizado e pelo preço da tabela; o dinheiro é só o que já entrou.
///
/// <paramref name="Atendimentos"/> são as sessões realizadas de convênio; <paramref name="Producao"/>
/// é o que elas valem pela tabela (o que deveria ter entrado); <paramref name="Bruto"/> é só o
/// recebimento REALIZADO; <paramref name="Retido"/> é o que a operadora tirou antes de depositar.
/// A distância entre a produção e o recebido é o que ainda não entrou — ou não será.
/// </summary>
public sealed record RentabilidadeConvenio(
    string Codigo,
    string Convenio,
    int Atendimentos,
    decimal Producao,
    int SemPreco,
    decimal Bruto,
    decimal Retido,
    int ComGlosa,
    int SemRecebimento)
{
    /// <summary>O que de fato sobrou depois da retenção da operadora.</summary>
    public decimal Liquido => Bruto - Retido;

    /// <summary>
    /// Quanto rende cada atendimento, em líquido. É o número que responde "vale a pena atender
    /// este convênio?" — o único comparável entre operadoras de volumes e valores diferentes.
    /// Null sem atendimento: média sobre zero é invenção.
    /// </summary>
    public decimal? LiquidoPorAtendimento =>
        Atendimentos > 0 ? Math.Round(Liquido / Atendimentos, 2) : null;

    /// <summary>
    /// Percentual do bruto que a operadora reteve. Null sem recebimento — e null não é zero:
    /// "não reteve nada" e "não recebeu nada" são diagnósticos diferentes.
    /// </summary>
    public decimal? PercentualRetido => Bruto > 0m ? Retido / Bruto * 100m : null;

    /// <summary>Fatia do líquido total, de 0 a 1 — o tamanho da barra na tela.</summary>
    public double Fracao { get; init; }
}

/// <summary>O retrato do período, somando todos os convênios.</summary>
public sealed record ResumoRentabilidade(
    int Atendimentos,
    decimal Producao,
    decimal Bruto,
    decimal Retido,
    int ComGlosa,
    RentabilidadeConvenio? MaisRentavel,
    RentabilidadeConvenio? MenosRentavel)
{
    public decimal Liquido => Bruto - Retido;

    public decimal? PercentualRetido => Bruto > 0m ? Retido / Bruto * 100m : null;

    /// <summary>Percentual dos atendimentos de convênio com alguma glosa.</summary>
    public double? TaxaGlosa => Atendimentos > 0 ? Math.Round(ComGlosa * 100.0 / Atendimentos, 1) : null;
}

/// <summary>
/// Rentabilidade por convênio (parcela 19, refeita para a Gestão em dez/2026).
///
/// Três leituras que só existem aqui:
///
/// 1. **Líquido por atendimento.** O único número comparável entre operadoras que pagam
///    valores e volumes diferentes.
/// 2. **Produção x recebido.** O que a tabela diz que o convênio deveria pagar contra o que
///    entrou de fato. Só entra no recebido o que está REALIZADO: promessa de pagamento não é
///    dinheiro, e a operadora que atrasa não pode aparecer melhor do que é.
/// 3. **Atendimento sem recebimento.** Trabalho feito e ainda sem dinheiro vinculado, por
///    convênio.
///
/// O período é o do ATENDIMENTO. O recebimento vinculado a uma guia entra pelo atendimento
/// dela; o pagamento em lote da operadora (sem guia) entra pela competência. Só lê.
/// </summary>
public sealed class RentabilidadeConvenioService
{
    private readonly IClinicaRepositorio _repo;
    private readonly ProducaoPorAtendimentoService _producao;

    public RentabilidadeConvenioService(IClinicaRepositorio repo, ProducaoPorAtendimentoService producao)
    {
        _repo = repo;
        _producao = producao;
    }

    /// <summary>
    /// Rentabilidade de cada convênio no período, do mais rentável para o menos.
    /// </summary>
    public async Task<IReadOnlyList<RentabilidadeConvenio>> PorConvenioAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var atendimentos = await _producao.LerAsync(inicio, fim, ct);

        var convenioDoCodigo = atendimentos
            .SelectMany(a => a.CodigoIds.Select(id => (Id: id, Chave: a.ConvenioChave)))
            .ToDictionary(x => x.Id, x => x.Chave);

        // Dinheiro ligado a uma guia: só o REALIZADO e só entrada. A guia é a ponte até o
        // atendimento — o número que aparece na tela é o do atendimento.
        var vinculados = (await _repo.LancamentosDeCodigosAsync(convenioDoCodigo.Keys.ToList(), ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado
                        && l.CodigoFaturamentoId is { } cid && convenioDoCodigo.ContainsKey(cid))
            .ToList();

        // Pagamento do convênio sem guia, pela competência: a MESMA regra da Previsão e do
        // Demonstrativo (PrevisaoDeRecebimentoService.EhPagamentoDoConvenio).
        var semGuia = (await _repo.PagamentosDeConvenioPorCompetenciaAsync(inicio, fim, ct))
            .Where(PrevisaoDeRecebimentoService.EhPagamentoDoConvenio)
            .ToList();

        var chavesDoRecebimento = vinculados
            .Select(l => convenioDoCodigo[l.CodigoFaturamentoId!.Value])
            .Concat(semGuia.Select(l => l.ConvenioCodigo!));

        var codigosComRecebimento = vinculados.Select(l => l.CodigoFaturamentoId!.Value).ToHashSet();

        var chaves = atendimentos.Select(a => a.ConvenioChave)
            .Concat(chavesDoRecebimento)
            .Distinct()
            .ToList();
        if (chaves.Count == 0) return [];

        var linhas = chaves.Select(chave =>
        {
            var ats = atendimentos.Where(a => a.ConvenioChave == chave).ToList();
            var recebidos = vinculados
                .Where(l => convenioDoCodigo[l.CodigoFaturamentoId!.Value] == chave)
                .Concat(semGuia.Where(l => l.ConvenioCodigo == chave))
                .ToList();

            return new RentabilidadeConvenio(
                chave,
                CatalogoConvenios.Nome(chave),
                ats.Count,
                ats.Sum(a => a.ValorTabela),
                ats.Count(a => a.SemPreco),
                recebidos.Sum(l => l.Valor),
                recebidos.Sum(l => l.ValorImposto ?? 0m),
                ats.Count(a => a.ComGlosa),
                ats.Count(a => !a.CodigoIds.Any(codigosComRecebimento.Contains)));
        }).ToList();

        var totalLiquido = linhas.Sum(l => l.Liquido);

        return linhas
            .Select(l => l with
            {
                Fracao = totalLiquido > 0m ? (double)(l.Liquido / totalLiquido) : 0d
            })
            .OrderByDescending(l => l.Liquido)
            .ThenBy(l => l.Convenio)
            .ToList();
    }

    /// <summary>
    /// Retrato do período: totais, a operadora mais rentável e a menos — esta última pelo
    /// LÍQUIDO POR ATENDIMENTO, não pelo total.
    /// </summary>
    public async Task<ResumoRentabilidade> ResumoAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => Resumir(await PorConvenioAsync(inicio, fim, ct));

    public static ResumoRentabilidade Resumir(IReadOnlyList<RentabilidadeConvenio> linhas)
    {
        var comMedia = linhas.Where(l => l.LiquidoPorAtendimento is not null).ToList();

        return new ResumoRentabilidade(
            linhas.Sum(l => l.Atendimentos),
            linhas.Sum(l => l.Producao),
            linhas.Sum(l => l.Bruto),
            linhas.Sum(l => l.Retido),
            linhas.Sum(l => l.ComGlosa),
            comMedia.OrderByDescending(l => l.LiquidoPorAtendimento).FirstOrDefault(),
            comMedia.Count > 1 ? comMedia.OrderBy(l => l.LiquidoPorAtendimento).First() : null);
    }
}
