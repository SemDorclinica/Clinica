using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Lê as sessões da tabela "O que vale mais" (Indicadores e metas, dez/2026). Não calcula regra nenhuma: a sessão e a
/// produção são as de <see cref="ProducaoPeloAtendimento"/> (o número do Resultado do mês), o grupo é o da tendência e da
/// meta com recorte (<see cref="TendenciaAtendimentosService.FatoDoAtendimento"/>), a margem é a do
/// <see cref="MargemService"/> e o convênio é o do Resultado (quem pagou particular conta em Particular). Só LÊ.
/// </summary>
public sealed class IndicadoresPorRecorteService(IClinicaRepositorio repo, ValorDoAtendimentoService valores, MargemService margem)
{
    /// <param name="comMargem">Falso para quem não vê o financeiro: a margem nem é lida.</param>
    public async Task<PainelPorRecorte> LerAsync(DateOnly mes, DateOnly hoje, bool comMargem, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);
        var (antesDe, antesAte) = TendenciaAtendimentos.PeriodoAnterior(inicio, fim, hoje);
        if (inicio > hoje) return new PainelPorRecorte(inicio, inicio, antesDe, antesAte, [], []) { NaoComecou = true };

        var produzidas = await ProducaoPeloAtendimento.LerAsync(repo, valores, antesDe, fim, ct: ct);
        var sobra = comMargem
            ? (await margem.SessoesAsync(inicio, fim, ct)).Where(s => s.TemReceita).ToDictionary(s => s.AtendimentoId, s => s.Margem)
            : new Dictionary<int, decimal>();

        var sessoes = produzidas.Select(s => Montar(s, sobra)).ToList();
        return new PainelPorRecorte(inicio, TendenciaAtendimentos.AtualAte(inicio, fim, hoje), antesDe, antesAte,
            sessoes.Where(s => s.Dia >= inicio).ToList(),
            sessoes.Where(s => s.Dia <= antesAte).ToList());
    }

    private static SessaoNoRecorte Montar(SessaoProduzida s, IReadOnlyDictionary<int, decimal> sobra)
    {
        var fato = TendenciaAtendimentosService.FatoDoAtendimento(s.Atendimento, s.Horario, s.Valor);
        var (tipo, nomeDoTipo) = TendenciaAtendimentos.Agrupar(fato, DimensaoTendencia.Modalidade);
        var (quem, nomeDeQuem) = TendenciaAtendimentos.Agrupar(fato, DimensaoTendencia.Profissional);
        var paciente = s.Atendimento.Paciente!;
        var codigo = SessaoParticular.Eh(paciente, s.Atendimento.Particular)
            ? ConvenioCadastro.CodigoParticular
            : ProducaoPorAtendimentoService.ChaveDoConvenio(paciente);
        var pagador = new GrupoDaSessao(codigo, codigo == ConvenioCadastro.CodigoParticular ? "Particular" : CatalogoConvenios.NomeOuCodigo(codigo));
        return new SessaoNoRecorte(s.Atendimento.Data, s.Valor, s.SemPreco,
            sobra.TryGetValue(s.Atendimento.Id, out var m) ? m : null,
            new GrupoDaSessao(tipo, nomeDoTipo), new GrupoDaSessao(quem, nomeDeQuem), pagador);
    }
}
