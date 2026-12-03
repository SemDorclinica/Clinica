using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

// =====================================================================================================
// EXCEÇÕES DA AGENDA (dez/2026, pedido da direção) — "o que saiu do padrão, com quem e em que semana".
//
// A pergunta que originou: a clínica não tem como saber, pelo sistema, se o paciente foi mesmo atendido,
// e a preocupação é a má-fé "principalmente de dentro". A resposta não é uma trava a mais no balcão —
// é LEITURA: tudo o que tira uma sessão da conta, ou a põe na conta sem o rastro de sempre, aparece aqui
// com o nome de quem assinou o ato. Nada é gravado e nada muda status: é o que a trilha e a agenda já
// dizem, cruzado.
//
// O que NÃO é: acusação. Cada tipo tem explicação inocente (a recepção esqueceu o "Chegou", o médico
// evolui no dia seguinte). O que o relatório mostra é a REPETIÇÃO — por pessoa e por semana.
// =====================================================================================================

/// <summary>Os tipos de exceção, na ordem em que a tela os mostra.</summary>
public enum TipoDeExcecao
{
    /// <summary>O paciente chegou (check-in feito) e o horário terminou como cancelado ou falta.</summary>
    ChegouENaoFoiAtendido,

    /// <summary>O horário foi dado como realizado sem que ninguém tivesse registrado a chegada.</summary>
    RealizadoSemChegada,

    /// <summary>Realizado, de dia anterior, sem evolução do paciente naquele dia.</summary>
    RealizadoSemEvolucao,

    /// <summary>O desfecho foi TROCADO (veio ↔ faltou ↔ cancelou) em dia posterior ao do horário.</summary>
    DesfechoMudadoDepois,

    /// <summary>Sessão particular realizada sem entrada no caixa nem sessão de pacote.</summary>
    ParticularSemEntrada
}

/// <summary>Um horário do período, com o que as exceções precisam — e mais nada.</summary>
public sealed record HorarioParaExcecoes(
    int Id, int PacienteId, string Paciente, DateTime DataHora, StatusAgendamento Status,
    DateTime? ChegadaEm, DateTime? InicioAtendimentoEm, string? Profissional,
    bool Particular, Convenio Convenio, string? ConvenioCodigo, int? AtendimentoId,
    // A chegada foi carimbada pelo SISTEMA (o profissional iniciou sem o "Chegou" do balcão — RegraDaChegada).
    // Para este relatório ela vale como chegada que a recepção NÃO registrou.
    bool ChegadaSemRecepcao = false);

/// <summary>Uma linha da trilha sobre um horário (o detalhe começa pela data e hora dele).</summary>
public sealed record EventoDaAgenda(string Acao, string Operador, DateTime DataHora, string? Detalhe, int? PacienteId);

/// <summary>Uma evolução viva: de quem, de que dia e (se houver) de que horário.</summary>
public sealed record EvolucaoDoDia(int PacienteId, DateOnly Data, int? AgendamentoId);

/// <summary>Uma ocorrência: o horário, o tipo, quem assinou o ato e quando.</summary>
public sealed record ExcecaoDaAgenda(
    TipoDeExcecao Tipo, int AgendamentoId, int PacienteId, string Paciente, DateTime DataHora,
    string Pessoa, DateTime? Quando, string Detalhe);

/// <summary>Uma pessoa e quantas exceções de cada tipo levam o nome dela.</summary>
public sealed record ExcecoesPorPessoa(string Pessoa, int Total, IReadOnlyDictionary<TipoDeExcecao, int> PorTipo);

/// <summary>Uma semana (pela segunda-feira) e quantas exceções caíram nela.</summary>
public sealed record ExcecoesPorSemana(DateOnly Segunda, int Total);

public sealed record RelatorioDeExcecoes(
    DateOnly Inicio, DateOnly Fim,
    IReadOnlyList<ExcecaoDaAgenda> Ocorrencias,
    IReadOnlyDictionary<TipoDeExcecao, int> PorTipo,
    IReadOnlyList<ExcecoesPorPessoa> PorPessoa,
    IReadOnlyList<ExcecoesPorSemana> PorSemana)
{
    public bool Vazio => Ocorrencias.Count == 0;
}

public sealed class ExcecoesDaAgendaService(IClinicaRepositorio repo)
{
    public const string AcaoCancelado = "AgendamentoCancelado";
    public const string AcaoFalta = "AgendamentoFalta";
    public const string AcaoPresenca = "PresencaConfirmada";

    /// <summary>As ações da trilha que dão desfecho a um horário.</summary>
    public static readonly IReadOnlyList<string> AcoesDeDesfecho = [AcaoCancelado, AcaoFalta, AcaoPresenca];

    /// <summary>Quem assina quando a trilha não tem a linha do ato (dado anterior à trilha, ou importado).</summary>
    public const string SemAutor = "Sem registro de quem fez";

    /// <summary>O mesmo teto das outras conferências: um ano por leitura.</summary>
    public const int MaximoDias = 366;

    /// <summary>
    /// Lê o período (leituras em FILA: o mesmo repositório é o mesmo DbContext) e monta o relatório.
    /// Quem pode ver é decisão da TELA (<c>Permissao.VerAuditoria</c>): este serviço não lê a sessão.
    /// </summary>
    public async Task<RelatorioDeExcecoes> GerarAsync(DateOnly inicio, DateOnly fim, DateTime agora, CancellationToken ct = default)
    {
        if (fim < inicio) throw new InvalidOperationException("A data final está antes da inicial.");
        if (fim.DayNumber - inicio.DayNumber + 1 > MaximoDias)
            throw new InvalidOperationException($"Escolha um período de até {MaximoDias} dias.");

        var de = inicio.ToDateTime(TimeOnly.MinValue);
        var ate = fim.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var horarios = await repo.HorariosParaExcecoesAsync(de, ate, ct);
        if (horarios.Count == 0) return Montar(inicio, fim, agora, [], [], [], new HashSet<int>());

        // O ato pode ter sido feito DEPOIS do período (o cancelamento de ontem lançado hoje): a trilha é lida
        // do começo do período em diante, sem fim.
        var eventos = await repo.EventosDaAgendaAsync(AcoesDeDesfecho, de, ct);
        var evolucoes = await repo.EvolucoesVivasDoPeriodoAsync(inicio, fim, ct);
        var particulares = horarios.Where(h => h.Status == StatusAgendamento.Realizado && EhParticular(h)).ToList();
        var pagos = await repo.HorariosComEntradaOuPacoteAsync(
            particulares.Select(h => h.Id).ToList(),
            particulares.Where(h => h.AtendimentoId != null).Select(h => h.AtendimentoId!.Value).ToList(), ct);
        return Montar(inicio, fim, agora, horarios, eventos, evolucoes, pagos);
    }

    /// <summary>Particular pela marca do horário ou porque o convênio da ficha não gera guia.</summary>
    public static bool EhParticular(HorarioParaExcecoes h)
        => h.Particular || !CatalogoConvenios.GeraGuia(
            string.IsNullOrWhiteSpace(h.ConvenioCodigo) ? h.Convenio.ToString() : h.ConvenioCodigo!);

    /// <summary>A conta — pura, para o teste.</summary>
    public static RelatorioDeExcecoes Montar(
        DateOnly inicio, DateOnly fim, DateTime agora,
        IReadOnlyList<HorarioParaExcecoes> horarios,
        IReadOnlyList<EventoDaAgenda> eventos,
        IReadOnlyList<EvolucaoDoDia> evolucoes,
        IReadOnlySet<int> horariosPagos)
    {
        // A trilha não guarda o Id do horário: guarda o paciente, e o detalhe COMEÇA pela data e hora dele.
        var porHorario = eventos
            .Where(e => e.PacienteId != null && e.Detalhe is { Length: >= 16 })
            .GroupBy(e => (e.PacienteId!.Value, e.Detalhe![..16]))
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.DataHora).ToList());
        var comEvolucaoNoHorario = evolucoes.Where(e => e.AgendamentoId != null).Select(e => e.AgendamentoId!.Value).ToHashSet();
        var comEvolucaoNoDia = evolucoes.Select(e => (e.PacienteId, e.Data)).ToHashSet();
        var hoje = DateOnly.FromDateTime(agora);

        var ocorrencias = new List<ExcecaoDaAgenda>();
        foreach (var h in horarios)
        {
            var dia = DateOnly.FromDateTime(h.DataHora);
            porHorario.TryGetValue((h.PacienteId, ChaveDaHora(h.DataHora)), out var trilha);
            trilha ??= [];
            EventoDaAgenda? Ultimo(params string[] acoes) => trilha.LastOrDefault(e => acoes.Contains(e.Acao));
            void Somar(TipoDeExcecao tipo, EventoDaAgenda? ato, string detalhe, string? pessoa = null)
                => ocorrencias.Add(new(tipo, h.Id, h.PacienteId, h.Paciente, h.DataHora,
                    pessoa ?? Autor(ato), ato?.DataHora, detalhe));

            if (h.ChegadaEm is { } chegada && h.Status is StatusAgendamento.Cancelado or StatusAgendamento.Faltou)
                Somar(TipoDeExcecao.ChegouENaoFoiAtendido, Ultimo(AcaoCancelado, AcaoFalta),
                    $"Chegada registrada às {chegada.ToString("HH:mm", PtBr)}; o horário terminou como "
                    + (h.Status == StatusAgendamento.Cancelado ? "cancelado." : "falta."));

            // A chegada carimbada pelo sistema NÃO apaga a exceção: o carimbo existe para a fila andar,
            // e quem lê este relatório quer saber justamente quantas vezes o balcão não registrou.
            if (h.Status == StatusAgendamento.Realizado && (h.ChegadaEm is null || h.ChegadaSemRecepcao))
                Somar(TipoDeExcecao.RealizadoSemChegada, Ultimo(AcaoPresenca),
                    (h.InicioAtendimentoEm ?? (h.ChegadaSemRecepcao ? h.ChegadaEm : null)) is { } entrou
                        ? $"O profissional iniciou o atendimento às {entrou.ToString("HH:mm", PtBr)}; a recepção não registrou a chegada."
                        : "Dado como realizado sem chegada e sem início de atendimento registrados.");

            // Só de dia anterior: quem atendeu hoje ainda está no prazo de escrever.
            if (h.Status == StatusAgendamento.Realizado && dia < hoje
                && !comEvolucaoNoHorario.Contains(h.Id) && !comEvolucaoNoDia.Contains((h.PacienteId, dia)))
                Somar(TipoDeExcecao.RealizadoSemEvolucao, null,
                    "Realizado, e o prontuário não tem evolução do paciente neste dia.",
                    string.IsNullOrWhiteSpace(h.Profissional) ? "Sem profissional no horário" : h.Profissional);

            // Trocado: dois atos de desfecho DIFERENTES, o último em dia posterior ao do horário.
            var desfechos = trilha.Where(e => AcoesDeDesfecho.Contains(e.Acao)).ToList();
            if (desfechos.Count >= 2 && desfechos[^1].Acao != desfechos[^2].Acao
                && DateOnly.FromDateTime(desfechos[^1].DataHora) > dia)
                Somar(TipoDeExcecao.DesfechoMudadoDepois, desfechos[^1],
                    $"Era \"{LeituraDasExcecoes.Desfecho(desfechos[^2].Acao)}\" (por {Autor(desfechos[^2])}) e passou a "
                    + $"\"{LeituraDasExcecoes.Desfecho(desfechos[^1].Acao)}\" em {desfechos[^1].DataHora.ToString("dd/MM/yyyy", PtBr)}.");

            if (h.Status == StatusAgendamento.Realizado && EhParticular(h) && !horariosPagos.Contains(h.Id))
                Somar(TipoDeExcecao.ParticularSemEntrada, Ultimo(AcaoPresenca),
                    "Sessão particular realizada sem entrada no caixa e sem sessão de pacote.");
        }

        var ordenadas = ocorrencias.OrderByDescending(o => o.DataHora).ThenBy(o => o.Tipo).ThenBy(o => o.AgendamentoId).ToList();
        var porTipo = Enum.GetValues<TipoDeExcecao>().ToDictionary(t => t, t => ordenadas.Count(o => o.Tipo == t));
        var porPessoa = ordenadas.GroupBy(o => o.Pessoa, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new ExcecoesPorPessoa(g.First().Pessoa, g.Count(),
                g.GroupBy(o => o.Tipo).ToDictionary(t => t.Key, t => t.Count())))
            .OrderByDescending(p => p.Total).ThenBy(p => p.Pessoa, StringComparer.CurrentCultureIgnoreCase).ToList();
        var porSemana = ordenadas.GroupBy(o => Segunda(DateOnly.FromDateTime(o.DataHora)))
            .Select(g => new ExcecoesPorSemana(g.Key, g.Count())).OrderBy(s => s.Segunda).ToList();
        return new RelatorioDeExcecoes(inicio, fim, ordenadas, porTipo, porPessoa, porSemana);
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Como o <c>AgendaService</c> escreve a hora do horário no começo do detalhe da trilha.</summary>
    public static string ChaveDaHora(DateTime dataHora) => dataHora.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    private static string Autor(EventoDaAgenda? ato)
        => ato is null || string.IsNullOrWhiteSpace(ato.Operador) || ato.Operador == "?" ? SemAutor : ato.Operador.Trim();

    /// <summary>A segunda-feira da semana do dia.</summary>
    public static DateOnly Segunda(DateOnly dia) => dia.AddDays(-(((int)dia.DayOfWeek + 6) % 7));
}

/// <summary>O que a tela AFIRMA sobre as exceções — frases em pt-BR fixo, com teste.</summary>
public static class LeituraDasExcecoes
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Titulo(TipoDeExcecao tipo) => tipo switch
    {
        TipoDeExcecao.ChegouENaoFoiAtendido => "Chegou e não foi atendido",
        TipoDeExcecao.RealizadoSemChegada => "Realizado sem chegada",
        TipoDeExcecao.RealizadoSemEvolucao => "Realizado sem evolução",
        TipoDeExcecao.DesfechoMudadoDepois => "Desfecho trocado depois do dia",
        _ => "Particular sem entrada no caixa"
    };

    public static string Explicacao(TipoDeExcecao tipo) => tipo switch
    {
        TipoDeExcecao.ChegouENaoFoiAtendido => "A recepção registrou a chegada e o horário terminou como cancelado ou falta: a sessão saiu da conta.",
        TipoDeExcecao.RealizadoSemChegada => "O horário virou realizado sem a recepção ter registrado que o paciente chegou.",
        TipoDeExcecao.RealizadoSemEvolucao => "A sessão consta como realizada e o prontuário não tem evolução naquele dia.",
        TipoDeExcecao.DesfechoMudadoDepois => "Alguém trocou o desfecho (veio, faltou, cancelou) em dia posterior ao do horário.",
        _ => "A sessão particular aconteceu e não há entrada no caixa nem sessão de pacote ligada a ela."
    };

    /// <summary>O tom do selo: o que tira dinheiro da conta é perigo; o que é falta de rastro é aviso.</summary>
    public static string Tom(TipoDeExcecao tipo) => tipo switch
    {
        TipoDeExcecao.ChegouENaoFoiAtendido or TipoDeExcecao.ParticularSemEntrada or TipoDeExcecao.DesfechoMudadoDepois => "perigo",
        _ => "aviso"
    };

    public static string Desfecho(string acao) => acao switch
    {
        ExcecoesDaAgendaService.AcaoCancelado => "cancelado",
        ExcecoesDaAgendaService.AcaoFalta => "falta",
        _ => "realizado"
    };

    public static string Semana(DateOnly segunda)
        => $"{segunda.ToString("dd/MM", PtBr)} a {segunda.AddDays(6).ToString("dd/MM", PtBr)}";

    public static string Quando(DateTime? quando) => quando is { } q ? q.ToString("dd/MM/yyyy HH:mm", PtBr) : "—";

    public static string Horario(DateTime dataHora) => dataHora.ToString("dd/MM/yyyy HH:mm", PtBr);

    public static string Quantas(int total) => total switch
    {
        0 => "Nenhuma exceção no período",
        1 => "1 exceção no período",
        _ => $"{total.ToString("N0", PtBr)} exceções no período"
    };

    /// <summary>A frase que abre a aba: o que é, e o que não é.</summary>
    public const string Aviso =
        "Leitura, não acusação: cada linha tem explicação possível. O que merece conversa é a repetição — a mesma pessoa, semana após semana.";
}
