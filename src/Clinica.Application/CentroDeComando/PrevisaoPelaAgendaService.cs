using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// Projetado e Produzido do mês pela agenda (previsao-agenda.md §3 e §4). SOMENTE LEITURA:
/// recebe a fotografia em <see cref="LeituraDaAgenda"/> e devolve as linhas classificadas.
///
/// - Agendou: soma ao projetado (de hoje em diante, sem realização viva).
/// - Cancelou, faltou ou foi substituído: sai do projetado (a perda vai ao <see cref="IndicadorDePerdasService"/>).
/// - Remarcou: o mesmo horário muda de data; como a leitura é sempre da fotografia atual, o mês
///   antigo perde e o novo ganha UMA vez, pelo preço vigente no dia novo.
/// - Realizou: o atendimento (uma vez por Id, pela data do atendimento) vira produzido.
/// - Recebido: reduz o SALDO, nunca a produção.
/// </summary>
public sealed class PrevisaoPelaAgendaService
{
    public const string SemProfissional = "(sem profissional)";

    public PrevisaoDoMes Calcular(LeituraDaAgenda leitura, int ano, int mes, DateOnly hoje)
    {
        ArgumentNullException.ThrowIfNull(leitura);
        var inicio = new DateOnly(ano, mes, 1);
        var fim = inicio.AddMonths(1); // aberto: a meia-noite do mês seguinte fica de fora
        bool NoMes(DateOnly d) => d >= inicio && d < fim;

        var sessoes = leitura.Sessoes.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var pacotesSimulados = SimularPacotes(leitura, hoje, sessoes);
        var linhas = new List<LinhaDaPrevisao>();

        // ── 1. Horários: projetado, sem desfecho, revisão ──
        foreach (var h in leitura.Horarios.OrderBy(h => h.DataHora).ThenBy(h => h.Id))
        {
            var dia = DateOnly.FromDateTime(h.DataHora);
            if (!NoMes(dia)) continue;
            var valor = ValorDoHorario(h, leitura);
            string grupo = ValorizacaoDaSessao.GrupoDoPagador(h.Pagador);
            string proc = ValorizacaoDaSessao.Procedimento(h.Modalidade, h.Especialidade);
            LinhaDaPrevisao Linha(EstadoNaPrevisao e, string? motivo = null, ValorDaSessao? v = null, SaldoDaSessao? saldo = null) =>
                new(e, dia, h.PacienteId, h.Id, h.AtendimentoId ?? h.AtendimentoSubstitutoId, grupo, h.ProfissionalId, proc, v ?? valor, motivo, saldo);

            sessoes.TryGetValue(h.AtendimentoId ?? -1, out var direta);

            switch (h.Status)
            {
                case StatusAgendamento.Agendado:
                    if (direta is not null && direta.Viva)
                    {
                        // Presença viva contraditória: a sessão já conta no produzido; sem segunda previsão.
                        linhas.Add(Linha(EstadoNaPrevisao.Revisao, "Horário ainda agendado com sessão realizada"));
                        break;
                    }
                    if (dia < hoje) { linhas.Add(Linha(EstadoNaPrevisao.SemDesfecho, "Dia passado sem desfecho")); break; }
                    if (CasalComFaltaUnilateral(h, leitura))
                    {
                        linhas.Add(Linha(EstadoNaPrevisao.Revisao, "Casal com falta ou cancelamento de um dos lados"));
                        break;
                    }
                    if (pacotesSimulados.TryGetValue(h.Id, out var pacoteId))
                        valor = valor with { PacoteId = pacoteId };
                    linhas.Add(Linha(EstadoNaPrevisao.Projetado, v: valor, saldo: valor.CobertoPorPacote ? null : ExpectativaDeEntrada(h, valor, leitura)));
                    break;

                case StatusAgendamento.Realizado:
                    // Conta pela sessão (bloco 2). Aqui só o que NÃO tem sessão comprovada.
                    var vinculada = direta ?? (h.AtendimentoSubstitutoId is int sid && sessoes.TryGetValue(sid, out var sub) ? sub : null);
                    if (vinculada is null || vinculada.RealizadoEm is null)
                        linhas.Add(Linha(EstadoNaPrevisao.Revisao, "Realizado sem sessão comprovada"));
                    else if (vinculada.PacienteId != h.PacienteId)
                        linhas.Add(Linha(EstadoNaPrevisao.Revisao, "Vínculo do horário com sessão de outro paciente"));
                    break;

                default:
                    linhas.Add(Linha(EstadoNaPrevisao.Fora, h.Status.ToString()));
                    break;
            }
        }

        // ── 2. Sessões: produzido (uma vez por Atendimento.Id, pela data do atendimento) ──
        var consumos = (leitura.Consumos ?? Array.Empty<ConsumoDePacote>()).Where(c => c.Vivo).ToList();
        foreach (var s in sessoes.Values.OrderBy(s => s.Data).ThenBy(s => s.Id))
        {
            if (!NoMes(s.Data) || s.RealizadoEm is null) continue;
            var horarios = HorariosDaSessao(s.Id, leitura);
            var profissional = s.ProfissionalId ?? horarios.Select(h => h.ProfissionalId).FirstOrDefault(p => p is not null);
            var pedido = new ValorizacaoDaSessao.Pedido(s.Data, s.Modalidade, s.Pagador, s.Especialidade, s.ColetaPreventivo,
                profissional, s.PossuiApp, s.CasalTitular, !string.IsNullOrWhiteSpace(s.CasalId),
                s.ModalidadeCodigo, s.EspecialidadeCodigo);
            var valor = ValorizacaoDaSessao.Valorizar(pedido, leitura);
            var grupo = ValorizacaoDaSessao.GrupoDoPagador(s.Pagador);
            var proc = ValorizacaoDaSessao.Procedimento(s.Modalidade, s.Especialidade);
            var entradas = EntradasDaSessao(s.Id, horarios.Select(h => h.Id), leitura);

            if (s.EstornadoEm is not null)
            {
                var motivo = entradas.Any(e => e.Situacao == SituacaoEntrada.Realizada)
                    ? "Sessão estornada com entrada: conferir crédito ou devolução"
                    : "Sessão estornada";
                linhas.Add(new(entradas.Any(e => e.Situacao == SituacaoEntrada.Realizada) ? EstadoNaPrevisao.Revisao : EstadoNaPrevisao.Fora,
                    s.Data, s.PacienteId, horarios.FirstOrDefault()?.Id, s.Id, grupo, profissional, proc, valor, motivo));
                continue;
            }

            var consumo = consumos.FirstOrDefault(c => c.AtendimentoId == s.Id);
            if (consumo is not null)
            {
                // Consumo confirmado: não cobra de novo nem divide a venda. Sem saldo a receber.
                linhas.Add(new(EstadoNaPrevisao.Produzido, s.Data, s.PacienteId, horarios.FirstOrDefault()?.Id, s.Id, grupo,
                    profissional, proc, valor with { PacoteId = consumo.PacoteId }));
                continue;
            }

            if (s.Pagador.Tipo == TipoPagador.Particular && TemPacoteElegivel(s.PacienteId, s.Data, leitura))
            {
                // Pacote elegível sem consumo confirmado: cobrar a sessão poderia duplicar a receita da venda.
                linhas.Add(new(EstadoNaPrevisao.Revisao, s.Data, s.PacienteId, horarios.FirstOrDefault()?.Id, s.Id, grupo,
                    profissional, proc, valor, "Sessão particular com pacote elegível sem consumo confirmado"));
                continue;
            }

            linhas.Add(new(EstadoNaPrevisao.Produzido, s.Data, s.PacienteId, horarios.FirstOrDefault()?.Id, s.Id, grupo,
                profissional, proc, valor, null, Saldo(s.Pagador.Tipo, valor, entradas, leitura.FinanceiroIndisponivel)));
        }

        return new PrevisaoDoMes(ano, mes, linhas);
    }

    // ───────────────────────────── Peças ─────────────────────────────

    internal static ValorDaSessao ValorDoHorario(HorarioDaAgenda h, LeituraDaAgenda leitura) =>
        ValorizacaoDaSessao.Valorizar(new ValorizacaoDaSessao.Pedido(
            DateOnly.FromDateTime(h.DataHora), h.Modalidade, h.Pagador, h.Especialidade, h.ColetaPreventivo,
            h.ProfissionalId, h.PossuiApp, h.CasalTitular, !string.IsNullOrWhiteSpace(h.CasalId),
            h.ModalidadeCodigo, h.EspecialidadeCodigo), leitura);

    private static IReadOnlyList<HorarioDaAgenda> HorariosDaSessao(int sessaoId, LeituraDaAgenda leitura) =>
        leitura.Horarios.Where(h => h.AtendimentoId == sessaoId).Concat(leitura.Horarios.Where(h => h.AtendimentoSubstitutoId == sessaoId))
            .DistinctBy(h => h.Id).ToList();

    private static IReadOnlyList<EntradaFinanceira> EntradasDaSessao(int sessaoId, IEnumerable<int> horarioIds, LeituraDaAgenda leitura)
    {
        var ids = horarioIds.ToHashSet();
        return (leitura.Entradas ?? Array.Empty<EntradaFinanceira>())
            .Where(e => e.AtendimentoId == sessaoId || (e.AgendamentoId is int a && ids.Contains(a)))
            .DistinctBy(e => e.Id) // um adiantamento com dois vínculos conta uma vez
            .ToList();
    }

    private static bool TemPacoteElegivel(int pacienteId, DateOnly dia, LeituraDaAgenda leitura) =>
        (leitura.Pacotes ?? Array.Empty<PacoteDoPaciente>()).Any(p =>
            !p.Cancelado && p.PacienteId == pacienteId && p.CompradoEm <= dia &&
            (p.ValidoAte is null || dia <= p.ValidoAte) && (p.SaldoAtual is null || p.SaldoAtual > 0));

    private static bool CasalComFaltaUnilateral(HorarioDaAgenda h, LeituraDaAgenda leitura) =>
        !string.IsNullOrWhiteSpace(h.CasalId) && leitura.Horarios.Any(o =>
            o.Id != h.Id && o.CasalId == h.CasalId && o.DataHora.Date == h.DataHora.Date &&
            o.Status is StatusAgendamento.Faltou or StatusAgendamento.Cancelado);

    /// <summary>
    /// Saldo do produzido. Particular: bruto − entradas realizadas ligadas (limitado a zero,
    /// excesso à parte); entrada prevista é parte do mesmo saldo, sem somar de novo. Convênio:
    /// recebimento não verificável sem guias.
    /// </summary>
    internal static SaldoDaSessao? Saldo(TipoPagador tipo, ValorDaSessao valor, IReadOnlyList<EntradaFinanceira> entradas, bool financeiroIndisponivel)
    {
        if (tipo == TipoPagador.Convenio) return new SaldoDaSessao(0m, null, null, 0m, true, null);
        var recebido = entradas.Where(e => e.Situacao == SituacaoEntrada.Realizada).Sum(e => e.Valor);
        if (financeiroIndisponivel || valor.Total is not decimal bruto)
            return new SaldoDaSessao(recebido, null, null, 0m, false, null);

        var automatica = entradas.Where(e => e.Situacao == SituacaoEntrada.Realizada && e.SemFormaDePagamento).ToList();
        if (automatica.Count > 0)
        {
            // Entrada automática sem forma: cobre no livro. Diferença vai à revisão, sem cobrança residual.
            var diferenca = bruto - recebido;
            return new SaldoDaSessao(recebido, 0m, 0m, Math.Max(0m, -diferenca), false, diferenca == 0m ? null : diferenca);
        }

        var saldo = Math.Max(0m, bruto - recebido);
        var excesso = Math.Max(0m, recebido - bruto);
        var previsto = entradas.Where(e => e.Situacao == SituacaoEntrada.Prevista).Sum(e => e.Valor);
        var documentado = Math.Min(saldo, previsto);
        return new SaldoDaSessao(recebido, documentado, saldo - documentado, excesso, false, null);
    }

    /// <summary>Até a sessão, adiantamento só altera a expectativa de entrada; a previsão bruta continua.</summary>
    private static SaldoDaSessao? ExpectativaDeEntrada(HorarioDaAgenda h, ValorDaSessao valor, LeituraDaAgenda leitura)
    {
        var entradas = (leitura.Entradas ?? Array.Empty<EntradaFinanceira>()).Where(e => e.AgendamentoId == h.Id).DistinctBy(e => e.Id).ToList();
        return entradas.Count == 0 && h.Pagador.Tipo != TipoPagador.Convenio
            ? null
            : Saldo(h.Pagador.Tipo, valor, entradas, leitura.FinanceiroIndisponivel);
    }

    /// <summary>
    /// Simulação cronológica do saldo dos pacotes, por paciente, só sobre horários particulares
    /// projetados (de hoje em diante). Reduz só o saldo SIMULADO; não reserva nem consome.
    /// Escolha: primeiro vencimento, depois compra mais antiga, depois menor Id.
    /// </summary>
    private static Dictionary<int, int> SimularPacotes(LeituraDaAgenda leitura, DateOnly hoje, IReadOnlyDictionary<int, SessaoDoAtendimento> sessoes)
    {
        var resultado = new Dictionary<int, int>();
        var pacotes = (leitura.Pacotes ?? Array.Empty<PacoteDoPaciente>()).Where(p => !p.Cancelado).ToList();
        if (pacotes.Count == 0) return resultado;
        var saldo = pacotes.ToDictionary(p => p.Id, p => p.SaldoAtual);

        var candidatos = leitura.Horarios
            .Where(h => h.Status == StatusAgendamento.Agendado && h.Pagador.Tipo == TipoPagador.Particular)
            .Where(h => DateOnly.FromDateTime(h.DataHora) >= hoje)
            .Where(h => !(h.AtendimentoId is int a && sessoes.TryGetValue(a, out var s) && s.Viva))
            .OrderBy(h => h.DataHora).ThenBy(h => h.Id);

        foreach (var h in candidatos)
        {
            var dia = DateOnly.FromDateTime(h.DataHora);
            var escolhido = pacotes
                .Where(p => p.PacienteId == h.PacienteId && p.CompradoEm <= dia && (p.ValidoAte is null || dia <= p.ValidoAte))
                .Where(p => saldo[p.Id] is null || saldo[p.Id] > 0)
                .OrderBy(p => p.ValidoAte ?? DateOnly.MaxValue).ThenBy(p => p.CompradoEm).ThenBy(p => p.Id)
                .FirstOrDefault();
            if (escolhido is null) continue;
            if (saldo[escolhido.Id] is int n) saldo[escolhido.Id] = n - 1;
            resultado[h.Id] = escolhido.Id;
        }
        return resultado;
    }

    // ───────────────────────────── Somas ─────────────────────────────

    public static string ChaveDoProfissional(LinhaDaPrevisao l) => l.ProfissionalId?.ToString() ?? SemProfissional;

    public static AgregadoDaPrevisao Agregar(string chave, IEnumerable<LinhaDaPrevisao> linhas)
    {
        var lista = linhas.ToList();
        var cobrar = lista.Where(l => !l.Valor.CobertoPorPacote).ToList();
        return new AgregadoDaPrevisao(
            chave,
            lista.Count,
            ValorFirme: cobrar.Where(l => l.Valor.Confianca == Confianca.Completa).Sum(l => l.Valor.SubtotalIdentificado),
            SessoesCompletas: cobrar.Count(l => l.Valor.Confianca == Confianca.Completa),
            SubtotalParcial: cobrar.Where(l => l.Valor.Confianca == Confianca.Parcial).Sum(l => l.Valor.SubtotalIdentificado),
            SessoesParciais: cobrar.Count(l => l.Valor.Confianca == Confianca.Parcial),
            SessoesPendentes: cobrar.Count(l => l.Valor.Confianca == Confianca.Pendente),
            ComponentesPendentes: cobrar.Sum(l => l.Valor.ComponentesPendentes),
            CobertasPorPacote: lista.Count - cobrar.Count);
    }

    public static IReadOnlyList<AgregadoDaPrevisao> AgruparPor(IEnumerable<LinhaDaPrevisao> linhas, Func<LinhaDaPrevisao, string> chave) =>
        linhas.GroupBy(chave).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Agregar(g.Key, g)).ToList();
}
