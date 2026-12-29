using Clinica.Application.Abstracoes;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Quanto um convênio rendeu no período, pela ótica da GESTÃO (dez/2026 — decisão da direção: "nada,
/// nada se baseia por guia"): o VALOR é o atendimento realizado × preço da tabela, a mesma leitura da
/// aba Produção pela tabela (<see cref="ProducaoPorAtendimentoService"/>).
///
/// <paramref name="Producao"/> é o que os atendimentos valem pela tabela (o atendimento com parte sem
/// preço entra com o que tem preço, e é contado em <paramref name="SemPreco"/>). <paramref name="Recebido"/>
/// e <paramref name="Retido"/> são o pagamento do convênio registrado pela competência em Demonstrativos
/// (<see cref="PrevisaoDeRecebimentoService.EhPagamentoDoConvenio"/>) — informação À PARTE, nunca somada
/// à produção. Nada daqui olha guia, baixa, glosa ou dinheiro ligado ao código.
/// </summary>
public sealed record RentabilidadeConvenio(
    string Codigo,
    string Convenio,
    int Atendimentos,
    decimal Producao,
    int SemPreco,
    decimal Recebido,
    decimal Retido)
{
    /// <summary>Atendimentos com o valor inteiro na tabela.</summary>
    public int ComPreco => Atendimentos - SemPreco;

    /// <summary>
    /// Quanto vale cada atendimento pela tabela: o número comparável entre operadoras de volumes
    /// diferentes. A mesma média da aba Produção (sobre os atendimentos com preço inteiro). Null sem
    /// nenhum: média sobre zero é invenção.
    /// </summary>
    public decimal? ProducaoPorAtendimento => ComPreco > 0 ? Math.Round(Producao / ComPreco, 2) : null;

    /// <summary>O que entrou depois da retenção da operadora.</summary>
    public decimal RecebidoLiquido => Recebido - Retido;

    /// <summary>Percentual do recebido que a operadora reteve. Null sem recebimento (não é zero).</summary>
    public decimal? PercentualRetido => Recebido > 0m ? Retido / Recebido * 100m : null;

    /// <summary>Fatia da produção total, de 0 a 1 — o tamanho da barra na tela.</summary>
    public double Fracao { get; init; }
}

/// <summary>O retrato do período, somando todos os convênios.</summary>
public sealed record ResumoRentabilidade(
    int Atendimentos,
    decimal Producao,
    int SemPreco,
    decimal Recebido,
    decimal Retido,
    RentabilidadeConvenio? MaisRentavel,
    RentabilidadeConvenio? MenosRentavel)
{
    public decimal RecebidoLiquido => Recebido - Retido;

    public decimal? PercentualRetido => Recebido > 0m ? Retido / Recebido * 100m : null;

    /// <summary>A média do período pela tabela; null sem atendimento com preço.</summary>
    public decimal? ProducaoPorAtendimento => Atendimentos - SemPreco > 0 ? Math.Round(Producao / (Atendimentos - SemPreco), 2) : null;
}

/// <summary>
/// Rentabilidade por convênio (parcela 19, refeita para a Gestão em dez/2026). O valor de cada
/// convênio é a produção pela tabela dos atendimentos realizados no período (o mesmo número da aba
/// Produção, da Mesa e da meta); o que ele pagou pela competência aparece ao lado, sem se somar. A
/// operadora que rende mais é a de maior valor por atendimento pela tabela. Só lê.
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

    /// <summary>Cada convênio no período, da maior produção para a menor.</summary>
    public async Task<IReadOnlyList<RentabilidadeConvenio>> PorConvenioAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var atendimentos = await _producao.LerAsync(inicio, fim, ct);

        // O pagamento do convênio pela competência: a MESMA regra da Mesa e dos Demonstrativos.
        var pagamentos = (await _repo.PagamentosDeConvenioPorCompetenciaAsync(inicio, fim, ct))
            .Where(PrevisaoDeRecebimentoService.EhPagamentoDoConvenio)
            .ToList();

        var chaves = atendimentos.Select(a => a.ConvenioChave)
            .Concat(pagamentos.Select(l => l.ConvenioCodigo!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (chaves.Count == 0) return [];

        var linhas = chaves.Select(chave =>
        {
            var ats = atendimentos.Where(a => string.Equals(a.ConvenioChave, chave, StringComparison.OrdinalIgnoreCase)).ToList();
            var pagos = pagamentos.Where(l => string.Equals(l.ConvenioCodigo, chave, StringComparison.OrdinalIgnoreCase)).ToList();
            // O código que o cadastro não conhece aparece como está, como na Previsão e nos
            // Demonstrativos: o Nome() o chamaria pela família padrão e afirmaria a operadora errada
            // (homologação do PR 108, D111).
            return new RentabilidadeConvenio(
                chave,
                CatalogoConvenios.NomeOuCodigo(chave),
                ats.Count,
                ats.Sum(a => a.ValorTabela),
                ats.Count(a => a.SemPreco),
                pagos.Sum(l => l.Valor),
                pagos.Sum(l => l.ValorImposto ?? 0m));
        }).ToList();

        var total = linhas.Sum(l => l.Producao);
        return linhas
            .Select(l => l with { Fracao = total > 0m ? (double)(l.Producao / total) : 0d })
            .OrderByDescending(l => l.Producao)
            .ThenBy(l => l.Convenio)
            .ToList();
    }

    /// <summary>
    /// Retrato do período: totais, a operadora que rende mais e a que rende menos — pelo VALOR POR
    /// ATENDIMENTO pela tabela, não pelo total.
    /// </summary>
    public async Task<ResumoRentabilidade> ResumoAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => Resumir(await PorConvenioAsync(inicio, fim, ct));

    public static ResumoRentabilidade Resumir(IReadOnlyList<RentabilidadeConvenio> linhas)
    {
        var comMedia = linhas.Where(l => l.ProducaoPorAtendimento is not null).ToList();

        return new ResumoRentabilidade(
            linhas.Sum(l => l.Atendimentos),
            linhas.Sum(l => l.Producao),
            linhas.Sum(l => l.SemPreco),
            linhas.Sum(l => l.Recebido),
            linhas.Sum(l => l.Retido),
            comMedia.OrderByDescending(l => l.ProducaoPorAtendimento).FirstOrDefault(),
            comMedia.Count > 1 ? comMedia.OrderBy(l => l.ProducaoPorAtendimento).First() : null);
    }
}
