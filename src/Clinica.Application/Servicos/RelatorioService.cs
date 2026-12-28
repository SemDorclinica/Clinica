using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Gera o relatório de faturamento: taxa de baixa (a métrica que comprova que a clínica parou de
/// perder faturas), quebra por convênio e envelhecimento das pendências em aberto.
/// </summary>
public sealed class RelatorioService
{
    private readonly IClinicaRepositorio _repo;

    public RelatorioService(IClinicaRepositorio repo) => _repo = repo;

    public async Task<RelatorioFaturamento> GerarAsync(DateOnly inicio, DateOnly fim, DateOnly referencia, CancellationToken ct = default)
    {
        var codigos = await _repo.CodigosNoPeriodoAsync(inicio, fim, ct);

        // As pendentes do período contam também a guia cujo prazo ainda não chegou; Guias ›
        // Pendências e baixas e o envelhecimento não. A tela diz quantas são (D44).
        var resumo = Resumir(codigos) with
        {
            AindaNoPrazo = codigos.Count(c => !c.Baixado && !c.EmNaoConformidade
                                              && PendenciasDoMes.AindaNoPrazo(c.DataPrevistaFaturamento, referencia))
        };

        // Agrupa por OPERADORA (código do catálogo), não pela família de regra. Com a
        // família, todas as operadoras que a clínica cadastrou caíam na mesma linha —
        // `Convenio.Personalizado` é a regra que elas compartilham — e o rótulo dessa
        // linha era o nome de uma delas. É a mesma resolução do lote TISS: o código vence,
        // a família é o caminho de baixo para o cadastro anterior ao catálogo.
        var porConvenio = codigos
            .GroupBy(c => c.Atendimento?.Paciente is { } p
                ? p.ConvenioCodigo ?? p.Convenio.ToString()
                : default(Convenio).ToString())
            .Select(g =>
            {
                var r = Resumir(g);
                var familia = g.Select(c => c.Atendimento?.Paciente?.Convenio).FirstOrDefault(f => f is not null)
                              ?? CatalogoConvenios.Familia(g.Key);
                return new FaturamentoPorConvenio(familia, r.TotalCodigos, r.Baixados, r.Pendentes, r.TaxaBaixa,
                    r.Glosadas, r.TaxaGlosa, r.TempoMedioBaixaDias, r.NaoConformidades)
                {
                    ConvenioCodigo = g.Key
                };
            })
            .OrderBy(c => c.ConvenioNome)
            .ToList();

        var envelhecimento = await EnvelhecimentoAsync(referencia, ct);

        // Não conformidades do período: guias justificadas numa rodada (documentam o que ficou por baixar).
        var naoConformidades = codigos
            .Where(c => c.EmNaoConformidade)
            .Select(c =>
            {
                var paciente = c.Atendimento?.Paciente;
                return new NaoConformidadeItem(
                    c.Id,
                    paciente?.Nome ?? "(desconhecido)",
                    paciente?.Convenio ?? default,
                    c.Tipo,
                    c.Ordem,
                    c.DataPrevistaFaturamento,
                    c.NaoConformidadeJustificativa ?? string.Empty,
                    c.NaoConformidadeEm)
                {
                    ConvenioCodigo = paciente?.ConvenioCodigo
                };
            })
            .OrderByDescending(n => n.Em)
            .ThenBy(n => n.PacienteNome)
            .ToList();

        // Consultas avulsas por especialidade — responde "quantas consultas de cada especialidade fizemos".
        // Agrupa pelo código (abrange especialidades criadas pela clínica) e resolve o nome pelo catálogo.
        var consultasEspecialidades = codigos
            .Where(c => c.Tipo == TipoCodigo.Consulta && c.Status != StatusCodigo.NaoAplicavel)
            .GroupBy(c => c.EspecialidadeCodigo ?? c.Especialidade?.ToString())
            .Select(g => new ConsultasPorEspecialidade(
                g.Key is { } cod ? CatalogoEspecialidades.Nome(cod) : "Sem especialidade",
                g.Count(),
                g.Count(c => c.Baixado)))
            .OrderByDescending(c => c.Quantidade)
            .ThenBy(c => c.Especialidade)
            .ToList();

        return new RelatorioFaturamento(inicio, fim, resumo, porConvenio, envelhecimento, consultasEspecialidades, naoConformidades);
    }

    /// <summary>
    /// Tempo médio atendimento → baixa (dias corridos), só das guias com baixa e atendimento
    /// carregado. R8-A12 (homologação 12/2026): o Resumo mostrou "-2839,7 dias" — uma baixa com a
    /// data digitada ANTES do atendimento (ano errado) puxava a média para o negativo. Intervalo
    /// negativo não é tempo, é data errada: fica fora da média (a guia continua contada como
    /// baixada); a data em si se corrige na guia.
    /// </summary>
    public static double? TempoMedioAteBaixa(IEnumerable<CodigoFaturamento> codigos)
    {
        // A regra de "data impossível" mora num lugar só (BaixaComDataImpossivel, que também conta as que saíram).
        var tempos = codigos
            .Where(c => c.DataBaixa is not null && c.Atendimento is not null && !BaixaComDataImpossivel(c))
            .Select(c => (double)(c.DataBaixa!.Value.DayNumber - c.Atendimento!.Data.DayNumber))
            .ToList();
        return tempos.Count == 0 ? null : Math.Round(tempos.Average(), 1);
    }

    private static ResumoFaturamento Resumir(IEnumerable<CodigoFaturamento> codigos)
    {
        var lista = codigos as IReadOnlyCollection<CodigoFaturamento> ?? codigos.ToList();
        var total = lista.Count;
        var baixados = lista.Count(c => c.Baixado);
        var naoConformidades = lista.Count(c => c.EmNaoConformidade);
        // Pendentes ativas = nem baixadas nem justificadas como não conformidade.
        var pendentes = total - baixados - naoConformidades;
        var taxa = total == 0 ? 0 : Math.Round(baixados * 100.0 / total, 1);

        // Taxa de glosa: % das guias baixadas que sofreram glosa (mesmo que depois recuperada).
        var glosadas = lista.Count(c => c.Glosa != StatusGlosa.SemGlosa);
        var taxaGlosa = baixados == 0 ? 0 : Math.Round(glosadas * 100.0 / baixados, 1);

        // Tempo médio atendimento → baixa (dias corridos), só das guias com baixa e atendimento carregado.
        // Homologação 11/12/2026: baixa com data impossível — antes do atendimento ou antes de 2000
        // (gravada antes da trava do B10, ex.: 01/01/0001) — puxava a média para "-2839,7 dias".
        // Ela sai da média e a tela diz quantas saíram.
        var comBaixa = lista.Where(c => c.DataBaixa is not null && c.Atendimento is not null).ToList();
        var validas = comBaixa.Where(c => !BaixaComDataImpossivel(c)).ToList();
        var tempoMedio = TempoMedioAteBaixa(validas);

        return new ResumoFaturamento(total, baixados, pendentes, taxa, glosadas, taxaGlosa, tempoMedio, naoConformidades,
            BaixasForaDaMedia: comBaixa.Count - validas.Count);
    }

    /// <summary>Baixa datada antes do atendimento ou antes de 2000: não entra no tempo médio.</summary>
    internal static bool BaixaComDataImpossivel(CodigoFaturamento c)
        => c.DataBaixa is { } baixa && c.Atendimento is { } a
           && (baixa.Year < Clinica.Domain.Regras.DatasDigitadas.AnoMinimo
               || a.Data.Year < Clinica.Domain.Regras.DatasDigitadas.AnoMinimo
               || baixa < a.Data);

    /// <summary>
    /// Comparativo mensal: taxa de baixa dos últimos <paramref name="meses"/> meses
    /// (terminando no mês de <paramref name="referencia"/>), do mais antigo ao mais recente.
    /// </summary>
    public async Task<IReadOnlyList<ResumoMensal>> ComparativoMensalAsync(
        DateOnly referencia, int meses = 6, CancellationToken ct = default)
    {
        var lista = new List<ResumoMensal>();
        var mesRef = new DateOnly(referencia.Year, referencia.Month, 1);

        for (var i = meses - 1; i >= 0; i--)
        {
            var inicio = mesRef.AddMonths(-i);
            var fim = inicio.AddMonths(1).AddDays(-1);
            var r = Resumir(await _repo.CodigosNoPeriodoAsync(inicio, fim, ct));
            lista.Add(new ResumoMensal(inicio.Year, inicio.Month,
                inicio.ToDateTime(TimeOnly.MinValue).ToString("MMM/yyyy", new System.Globalization.CultureInfo("pt-BR")),
                r.TotalCodigos, r.Baixados, r.Pendentes, r.TaxaBaixa));
        }

        return lista;
    }

    /// <summary>Agrupa as pendências em aberto por faixa de atraso.</summary>
    private async Task<IReadOnlyList<FaixaEnvelhecimento>> EnvelhecimentoAsync(DateOnly referencia, CancellationToken ct)
    {
        var abertos = await _repo.CodigosEmAbertoAsync(ct);
        var pendentes = abertos.Where(c => c.EstaPendente(referencia)).ToList();

        int Faixa(CodigoFaturamento c, int min, int max)
        {
            var atraso = referencia.DayNumber - c.DataPrevistaFaturamento.DayNumber;
            return atraso >= min && atraso <= max ? 1 : 0;
        }

        return new List<FaixaEnvelhecimento>
        {
            new("0–7 dias",   pendentes.Sum(c => Faixa(c, 0, 7))),
            new("8–30 dias",  pendentes.Sum(c => Faixa(c, 8, 30))),
            new("+30 dias",   pendentes.Sum(c => Faixa(c, 31, int.MaxValue)))
        };
    }
}
