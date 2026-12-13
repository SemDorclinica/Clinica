using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

/// <summary>Uma vaga perdida (cancelamento ou falta) e, se houve, o encaixe que a recuperou.</summary>
public sealed record PerdaDaAgenda(
    int AgendamentoId,
    DateOnly Data,
    StatusAgendamento Motivo,
    int? ProfissionalId,
    string Pagador,
    ValorDaSessao Valor,
    int? RecuperadaPorEncaixeId);

/// <summary>
/// Perdas do mês pela agenda. Remarcação NÃO é perda: o fluxo normal move o mesmo horário (o
/// status continua Agendado) e, quando um fluxo cancela e cria outro horário, o cancelado
/// aponta para o destino em <see cref="HorarioDaAgenda.RemarcadoParaId"/>.
/// </summary>
public sealed record IndicadorDePerdas(
    int Ano,
    int Mes,
    IReadOnlyList<PerdaDaAgenda> Perdas,
    int Remarcacoes)
{
    public int Cancelados => Perdas.Count(p => p.Motivo == StatusAgendamento.Cancelado);
    public int Faltas => Perdas.Count(p => p.Motivo == StatusAgendamento.Faltou);
    public int RecuperadasComEncaixe => Perdas.Count(p => p.RecuperadaPorEncaixeId is not null);
    public int NaoRecuperadas => Perdas.Count(p => p.RecuperadaPorEncaixeId is null);

    /// <summary>Valor firme perdido (só sessões com preço completo; o resto em <see cref="PerdasSemValorCompleto"/>).</summary>
    public decimal ValorPerdidoFirme => Perdas.Where(p => p.Valor.Total is not null).Sum(p => p.Valor.Total!.Value);

    /// <summary>Oportunidade não recuperada: valor firme das vagas perdidas que nenhum encaixe ocupou.</summary>
    public decimal OportunidadeNaoRecuperadaFirme =>
        Perdas.Where(p => p.RecuperadaPorEncaixeId is null && p.Valor.Total is not null).Sum(p => p.Valor.Total!.Value);

    public int PerdasSemValorCompleto => Perdas.Count(p => p.Valor.Total is null);

    public IReadOnlyList<AgregadoDePerda> PorConvenio => Agrupar(p => p.Pagador);
    public IReadOnlyList<AgregadoDePerda> PorProfissional => Agrupar(p => p.ProfissionalId?.ToString() ?? PrevisaoPelaAgendaService.SemProfissional);

    private IReadOnlyList<AgregadoDePerda> Agrupar(Func<PerdaDaAgenda, string> chave) =>
        Perdas.GroupBy(chave).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new AgregadoDePerda(
            g.Key,
            g.Count(p => p.Motivo == StatusAgendamento.Cancelado),
            g.Count(p => p.Motivo == StatusAgendamento.Faltou),
            g.Count(p => p.RecuperadaPorEncaixeId is not null),
            g.Where(p => p.RecuperadaPorEncaixeId is null && p.Valor.Total is not null).Sum(p => p.Valor.Total!.Value),
            g.Count(p => p.Valor.Total is null))).ToList();
}

public sealed record AgregadoDePerda(string Chave, int Cancelados, int Faltas, int Recuperadas, decimal OportunidadeNaoRecuperadaFirme, int SemValorCompleto);

/// <summary>
/// Cancelados, faltas, vagas recuperadas com encaixe e oportunidade não recuperada. Encaixe
/// recupera uma vaga do MESMO profissional no MESMO dia (um encaixe por vaga, na ordem do
/// horário). Vaga sem profissional não tem como ser casada e fica como não recuperada.
/// Somente leitura.
/// </summary>
public sealed class IndicadorDePerdasService
{
    public IndicadorDePerdas Calcular(LeituraDaAgenda leitura, int ano, int mes)
    {
        ArgumentNullException.ThrowIfNull(leitura);
        var inicio = new DateOnly(ano, mes, 1);
        var fim = inicio.AddMonths(1);
        bool NoMes(DateTime d) { var x = DateOnly.FromDateTime(d); return x >= inicio && x < fim; }

        var porId = leitura.Horarios.GroupBy(h => h.Id).ToDictionary(g => g.Key, g => g.First());
        bool Ativo(HorarioDaAgenda h) => h.Status is StatusAgendamento.Agendado or StatusAgendamento.Realizado;

        var remarcacoes = 0;
        var perdidos = new List<HorarioDaAgenda>();
        foreach (var h in leitura.Horarios.Where(h => NoMes(h.DataHora)))
        {
            if (h.Status is not (StatusAgendamento.Cancelado or StatusAgendamento.Faltou)) continue;
            if (h.Status == StatusAgendamento.Cancelado && h.RemarcadoParaId is int destino && porId.TryGetValue(destino, out var novo) && Ativo(novo))
            {
                remarcacoes++;
                continue;
            }
            perdidos.Add(h);
        }

        var encaixesLivres = leitura.Horarios
            .Where(h => h.Encaixe && Ativo(h) && NoMes(h.DataHora) && h.ProfissionalId is not null)
            .OrderBy(h => h.DataHora).ThenBy(h => h.Id)
            .ToList();

        var perdas = new List<PerdaDaAgenda>();
        foreach (var h in perdidos.OrderBy(h => h.DataHora).ThenBy(h => h.Id))
        {
            int? recuperada = null;
            if (h.ProfissionalId is not null)
            {
                var encaixe = encaixesLivres.FirstOrDefault(e => e.ProfissionalId == h.ProfissionalId && e.DataHora.Date == h.DataHora.Date);
                if (encaixe is not null) { recuperada = encaixe.Id; encaixesLivres.Remove(encaixe); }
            }
            perdas.Add(new PerdaDaAgenda(h.Id, DateOnly.FromDateTime(h.DataHora), h.Status, h.ProfissionalId,
                ValorizacaoDaSessao.GrupoDoPagador(h.Pagador), PrevisaoPelaAgendaService.ValorDoHorario(h, leitura), recuperada));
        }
        return new IndicadorDePerdas(ano, mes, perdas, remarcacoes);
    }
}
