using System.Data;
using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Infrastructure;

public sealed record PendenciaConclusao(int AgendamentoId, string Paciente, string Profissional, DateTime Data, string Motivo);

/// <summary>Conclusão por prazo é um ato do sistema, nunca uma assinatura ou declaração médica.</summary>
public sealed class ConclusaoAutomaticaService(ClinicaDbContext db, IClinicaRepositorio repo,
    AgendaService agenda, PoliticaConclusaoService politica)
{
    public static DateTime Agora => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Sao_Paulo").DateTime;
    private IQueryable<Agendamento> Abertos() => db.Agendamentos.Where(a =>
        a.Status == StatusAgendamento.Agendado || a.Status == StatusAgendamento.Realizado && a.FimAtendimentoEm == null);

    public const string Operador = "sistema:conclusao-automatica";

    /// <summary>
    /// O BLOQUEIO SEM ESPERA dos laços automáticos (dez/2026, a recepção travou por 1 h). Com
    /// <c>pg_advisory_xact_lock</c>, a estação que encontrava o horário bloqueado ESPERAVA; o cliente desistia (tempo-limite,
    /// rede caindo) e o servidor, que não percebe o cliente sumir enquanto o processo espera um bloqueio, pegava o bloqueio
    /// depois para ninguém — "idle in transaction" com ele na mão, e a fila seguinte presa atrás. O laço não tem pressa:
    /// quem não pega o bloqueio pula a vez e volta no minuto seguinte. Fora do Postgres (testes), sempre pega.
    /// </summary>
    private async Task<bool> TentarBloquearAsync(int chave, int id, CancellationToken ct)
        => !db.Database.IsNpgsql()
           || await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({chave}, {id}) AS \"Value\"").SingleAsync(ct);

    /// <summary>
    /// A ficha com o convênio A DEFINIR (sem o horário marcado como particular): a conclusão recusaria
    /// (<c>ConvenioNaoDefinidoException</c>), sempre. O laço nem tenta — a recepção define o convênio e a próxima volta
    /// conclui — e a pendência diz o que fazer (<see cref="ConvenioADefinir"/>). Pela COLUNA: a propriedade
    /// <c>Paciente.ConvenioADefinir</c> é derivada e o EF não a traduz.
    /// </summary>
    private static readonly string CodigoADefinir = ConvenioCadastro.CodigoADefinir.ToUpperInvariant();
    public const string ConvenioADefinir = "Convênio A DEFINIR na ficha do paciente: defina o convênio (ou marque o horário como particular) para a sessão concluir e gerar as guias.";

    public async Task<int[]> CandidatosAsync(DateTime agora, int depois = 0, CancellationToken ct = default)
    {
        var regra = await politica.ObterAsync(ct);
        if (!regra.Automatica) return [];
        var limite = agora.AddHours(-regra.Horas);
        return await Abertos().AsNoTracking().Where(a => a.Id > depois && a.DataHora <= agora
            && (a.Particular || (a.Paciente!.ConvenioCodigo ?? "").ToUpper() != CodigoADefinir)
            && db.Evolucoes.Any(e => e.AgendamentoId == a.Id && e.CanceladaEm == null
                && (e.AtualizadoEm ?? e.CriadoEm) >= regra.AtivadaEm && (e.AtualizadoEm ?? e.CriadoEm) <= limite)
            // Texto escrito e não salvo ainda vale: a sessão com rascunho aberto espera o prazo
            // DELE (rascunho salvo e sessão encerrada juntos), e não fecha por cima com o velho.
            && !db.RascunhosEvolucao.Any(r => r.AgendamentoId == a.Id && r.EncerradoEm == null))
            .OrderBy(a => a.Id).Select(a => a.Id).Take(100).ToArrayAsync(ct);
    }

    private async Task<string?> ImpedimentoAsync(Agendamento a, PoliticaConclusao regra, DateTime agora, CancellationToken ct,
        bool gravadaAgoraPorPrazo = false)
    {
        if (!a.Particular && await db.Pacientes.AnyAsync(p => p.Id == a.PacienteId && (p.ConvenioCodigo ?? "").ToUpper() == CodigoADefinir, ct))
            return ConvenioADefinir;
        if (await db.RascunhosEvolucao.AnyAsync(r => r.AgendamentoId == a.Id && r.EncerradoEm == null, ct))
            return "Há texto escrito e não salvo: ele é salvo e a sessão encerrada no prazo, contado da última alteração.";
        var evolucoes = await db.Evolucoes.AsNoTracking().Where(e => e.AgendamentoId == a.Id && e.CanceladaEm == null).ToListAsync(ct);
        if (evolucoes.Count != 1) return "Confira o vínculo: a sessão precisa de uma evolução médica vigente e inequívoca.";
        var e = evolucoes[0];
        if (e.ProfissionalId is null || e.ProfissionalId != a.ProfissionalId || e.PacienteId != a.PacienteId
            || (!ProntuarioService.TemRegistro(e) && !await db.MapasCorporais.AnyAsync(m => m.EvolucaoId == e.Id
                && (m.Pontos.Any() || m.Observacoes != null && m.Observacoes.Trim() != ""), ct)))
            return "Confira a evolução e o médico responsável antes de concluir.";
        var salva = e.AtualizadoEm ?? e.CriadoEm;
        // Gravada AGORA pelo prazo do rascunho: o prazo já venceu, contado da última alteração.
        if (!gravadaAgoraPorPrazo && (salva < regra.AtivadaEm || salva.AddHours(regra.Horas) > agora))
            return "O prazo conta a partir da última gravação da evolução médica, após ativar a regra.";
        if (regra.ExigeEnfermagem(a) && !await repo.TemEvolucaoEnfermagemVigenteNoHorarioAsync(a.Id, ct))
            return "Prazo vencido: falta evolução de enfermagem vinculada. Registrar no atendimento de enfermagem; a sessão permanece aberta.";
        return null;
    }

    // A transação roda DENTRO da estratégia de execução: o AddClinica liga o EnableRetryOnFailure
    // do Npgsql, e o EF recusa transação aberta à mão sob estratégia que repete. Sem isto, no
    // Postgres TODA conclusão automática estourava ("does not support user-initiated
    // transactions"), ia ao log e era reavaliada a cada minuto, para sempre — as sessões
    // vencidas desde set/2026 nunca fecharam (achado em 22/10/2026). A releitura logo abaixo
    // (ChangeTracker.Clear) é o que torna a repetição segura.
    public Task<bool> ConcluirSeVencidoAsync(int id, DateTime agora, CancellationToken ct = default)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(c => ConcluirNaTransacaoAsync(id, agora, c), ct);

    private async Task<bool> ConcluirNaTransacaoAsync(int id, DateTime agora, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await TentarBloquearAsync(20260916, id, ct)) return false; // outra estação está nele: pula a vez
        // Releitura dentro da transação: outra estação ou o médico pode ter acabado de concluir.
        db.ChangeTracker.Clear();
        var regra = await politica.ObterAsync(ct);
        if (!regra.Automatica) return false;
        var a = await Abertos().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (a is null || a.DataHora > agora || await ImpedimentoAsync(a, regra, agora, ct) is not null) return false;
        await repo.RegistrarAuditoriaAsync(new EventoAuditoria { Operador = Operador,
            Acao = "ConclusaoAutomaticaPorPrazo", PacienteId = a.PacienteId,
            Detalhe = $"Sessão {id}; prazo de {regra.Horas} horas após evolução salva. Encerramento administrativo automático; não representa nova avaliação ou assinatura médica." }, ct);
        // Mesmo núcleo da conclusão manual: mantém atendimento original e códigos existentes.
        await agenda.ConcluirAtendimentoClinicoAsync(id, Operador, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    // ==================== Conclusão automática POR PROFISSIONAL (nov/2026) ====================
    //
    // Pedido da gerência: a médica que não usa o sistema. Ninguém conclui as sessões dela, então
    // as guias não nascem e o faturamento não dá baixa. Com o prazo no cadastro do profissional
    // (Profissional.ConcluirAutomaticamenteHoras), o horário com CHEGADA registrada se conclui
    // sozinho N horas depois do horário marcado, pelo MESMO núcleo do "Concluir". Não depende da
    // política de conclusão por prazo acima (essa conta da evolução salva; esta, do horário) e não
    // escreve prontuário. A regra e as frases: Application/Modelos/ConclusaoPorProfissional.

    /// <summary>
    /// Os horários vencidos dos profissionais com a regra ligada, ainda em aberto. <paramref name="comChegada"/>:
    /// os que se concluem (chegada registrada) ou os que viram aviso (sem chegada). A conta do prazo
    /// (horário + N horas, N por profissional) é feita aqui na memória, sobre um recorte pequeno: o banco
    /// filtra estado, chegada, profissional ligado e uma janela de dias.
    /// </summary>
    private async Task<List<(Agendamento Horario, Profissional Profissional, int Horas)>> VencidosPorProfissionalAsync(
        DateTime agora, bool comChegada, int depois, CancellationToken ct)
    {
        var linhas = await ConsultaAbertosDosProfissionaisComPrazo(agora, comChegada, depois).ToListAsync(ct);
        return linhas
            .Select(a => (Horario: a, Profissional: a.Profissional!, Horas: ConclusaoPorProfissional.Horas(a.Profissional)))
            .Where(l => l.Horas is { } h && ConclusaoPorProfissional.NoAlcance(l.Profissional, l.Horario.DataHora)
                && ConclusaoPorProfissional.Venceu(l.Horario.DataHora, h, agora))
            .Select(l => (l.Horario, l.Profissional, l.Horas!.Value))
            .ToList();
    }

    /// <summary>O recorte do banco (estado, chegada, profissional com a regra, janela de dias) — público para a rede de tradução.</summary>
    public IQueryable<Agendamento> ConsultaAbertosDosProfissionaisComPrazo(DateTime agora, bool comChegada, int depois)
    {
        var ultimoPossivel = agora.AddHours(-1);
        var abertos = db.Agendamentos.AsNoTracking().Include(a => a.Profissional)
            .Where(a => a.Id > depois && a.Status == StatusAgendamento.Agendado
                && a.DataHora <= ultimoPossivel
                && a.Profissional != null && a.Profissional.ConcluirAutomaticamenteHoras > 0
                // A DATA do cadastro barra tudo o que é anterior (pedido do dono: só a partir de 01/12/2026).
                // Sem data, nada: a regra nunca anda para trás.
                && a.Profissional.ConcluirAutomaticamenteDesde != null
                && a.DataHora >= a.Profissional.ConcluirAutomaticamenteDesde);
        // Com chegada (concluir): desde a DATA do cadastro, sem outro corte — gravar 01/11 em 18/11 conclui
        // os horários de novembro que ficaram abertos (pedido do dono). Sem chegada (o aviso do sino): a data
        // E os últimos dias, para o sino não virar o arquivo morto do mês inteiro.
        if (comChegada)
        {
            // Teto de segurança (120 dias): data "a partir de" antiga não reabre a agenda de meses atrás.
            var retroativoDesde = agora.Date.AddDays(-ConclusaoPorProfissional.DiasMaximoRetroativo);
            abertos = abertos.Where(a => a.ChegadaEm != null && a.DataHora >= retroativoDesde
                // Convênio A DEFINIR: concluir recusaria sempre — fica fora até a recepção definir (ver ConvenioADefinir).
                && (a.Particular || (a.Paciente!.ConvenioCodigo ?? "").ToUpper() != CodigoADefinir));
        }
        else
        {
            // Sem corte de 30 dias (dez/2026, decisão do dono): a mesma janela da conferência da agenda.
            var avisoDesde = agora.Date.AddDays(-ConclusaoPorProfissional.DiasMaximoRetroativo);
            abertos = abertos.Where(a => a.ChegadaEm == null && a.DataHora >= avisoDesde);
        }
        return abertos.OrderBy(a => a.Id).Take(500);
    }

    /// <summary>Os horários com chegada e prazo vencido — os que <see cref="ConcluirPorProfissionalAsync"/> conclui.</summary>
    public async Task<int[]> CandidatosPorProfissionalAsync(DateTime agora, int depois = 0, CancellationToken ct = default)
        => (await VencidosPorProfissionalAsync(agora, comChegada: true, depois, ct)).Select(l => l.Horario.Id).Take(100).ToArray();

    /// <summary>
    /// Conclui UM horário pela regra do profissional, se ele ainda está em aberto, com chegada e vencido.
    /// Mesma transação serializável e mesmo bloqueio do horário que a conclusão por prazo (as duas, o
    /// médico e a outra estação disputam o mesmo horário): rodar duas vezes, ou em dois lugares ao mesmo
    /// tempo, conclui uma vez só — a releitura dentro da transação vê o Realizado da primeira.
    /// </summary>
    public Task<bool> ConcluirPorProfissionalAsync(int id, DateTime agora, CancellationToken ct = default)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(c => ConcluirPorProfissionalNaTransacaoAsync(id, agora, c), ct);

    private async Task<bool> ConcluirPorProfissionalNaTransacaoAsync(int id, DateTime agora, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await TentarBloquearAsync(20260916, id, ct)) return false; // outra estação está nele: pula a vez
        db.ChangeTracker.Clear();
        var a = await db.Agendamentos.Include(x => x.Profissional).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (a is not { Status: StatusAgendamento.Agendado, ChegadaEm: not null, Profissional: { } profissional }
            || ConclusaoPorProfissional.Horas(profissional) is not { } horas
            || !ConclusaoPorProfissional.NoAlcance(profissional, a.DataHora)
            || a.DataHora < agora.Date.AddDays(-ConclusaoPorProfissional.DiasMaximoRetroativo)
            || !ConclusaoPorProfissional.Venceu(a.DataHora, horas, agora))
            return false;

        var operador = ConclusaoPorProfissional.Operador(profissional, horas);
        a.ConcluidoAutomaticamenteEm = agora;
        await repo.RegistrarAuditoriaAsync(new EventoAuditoria { Operador = operador,
            Acao = "ConclusaoAutomaticaPorProfissional", PacienteId = a.PacienteId,
            Detalhe = ConclusaoPorProfissional.Detalhe(a, horas, agora) }, ct);
        // O MESMO núcleo do botão Concluir: atendimento, códigos (as guias pendentes de baixa),
        // particular, pacote e a trilha "PresencaConfirmada" — num SaveChanges só, com o carimbo acima.
        await agenda.ConcluirAtendimentoClinicoAsync(id, operador, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Os horários SEM chegada que passaram do prazo, por profissional — o aviso do sino da recepção
    /// ("3 horários sem chegada na agenda de Dra. Ana: confirme falta ou presença"). Até
    /// <see cref="ConclusaoPorProfissional.DiasMaximoRetroativo"/> dias, a janela da conferência da agenda.
    /// </summary>
    ///
    /// E, na MESMA leitura do sino (dez/2026, sem relógio novo), os horários de DIAS ANTERIORES ainda em
    /// "Agendado" que a regra do profissional não alcança — profissional sem a conclusão automática, ou
    /// horário anterior à data dela. É o caso de 14/09/2026: a sessão foi cobrada da operadora e o horário
    /// ficou "Agendado", sem atendimento e sem guia. Leitura só: quem resolve é a recepção.
    /// </summary>
    public async Task<IReadOnlyList<HorariosSemChegada>> SemChegadaAsync(DateTime agora, CancellationToken ct = default)
    {
        // SEQUENCIAL: o mesmo DbContext não aceita duas consultas ao mesmo tempo.
        var vencidos = await VencidosPorProfissionalAsync(agora, comChegada: false, 0, ct);
        var paradosAnteriores = await ConsultaDeDiasAnterioresForaDaRegra(agora).ToListAsync(ct);

        // Os que já têm evolução vigente (dez/2026): o paciente veio e a guia só espera o "Veio".
        var ids = vencidos.Select(l => l.Horario.Id).Concat(paradosAnteriores.Select(a => a.Id)).ToList();
        var comEvolucao = ids.Count == 0 ? new HashSet<int>() : (await db.Evolucoes.AsNoTracking()
                .Where(e => e.AgendamentoId != null && ids.Contains(e.AgendamentoId.Value) && e.CanceladaEm == null)
                .Select(e => e.AgendamentoId!.Value).Distinct().ToListAsync(ct)).ToHashSet();

        var semChegada = vencidos
            .GroupBy(l => l.Profissional.Id)
            .Select(g =>
            {
                var p = g.First().Profissional;
                var nome = string.IsNullOrWhiteSpace(p.NomeCurto) ? p.Nome : p.NomeCurto!;
                return new HorariosSemChegada(p.Id, nome, g.Count(), g.Min(l => l.Horario.DataHora),
                    ConclusaoPorProfissional.ChaveSemChegada(p.Id, g.Max(l => l.Horario.Id), g.Count()),
                    ComEvolucao: g.Count(l => comEvolucao.Contains(l.Horario.Id)));
            });

        var anteriores = paradosAnteriores
            .GroupBy(a => a.ProfissionalId ?? 0)
            .Select(g =>
            {
                var p = g.First().Profissional;
                var nome = p is null ? ConclusaoPorProfissional.SemProfissional
                    : string.IsNullOrWhiteSpace(p.NomeCurto) ? p.Nome : p.NomeCurto!;
                return new HorariosSemChegada(g.Key, nome, g.Count(), g.Min(a => a.DataHora),
                    ConclusaoPorProfissional.ChaveDeDiasAnteriores(g.Key, g.Max(a => a.Id), g.Count()), DeDiasAnteriores: true,
                    ComEvolucao: g.Count(a => comEvolucao.Contains(a.Id)));
            });

        return semChegada.Concat(anteriores).OrderBy(h => h.MaisAntigo).ToList();
    }

    /// <summary>
    /// Os horários "Agendado" de DIAS ANTERIORES (até <see cref="ConclusaoPorProfissional.DiasMaximoRetroativo"/>
    /// dias, a janela da conferência da agenda) que a conclusão por profissional NÃO alcança — a outra metade do sino, sem sobreposição: o que a
    /// regra alcança já é concluído (com chegada) ou já é avisado como "sem chegada". Público para a rede de tradução.
    /// </summary>
    public IQueryable<Agendamento> ConsultaDeDiasAnterioresForaDaRegra(DateTime agora)
    {
        var hoje = agora.Date;
        var desde = hoje.AddDays(-ConclusaoPorProfissional.DiasMaximoRetroativo);
        return db.Agendamentos.AsNoTracking().Include(a => a.Profissional)
            .Where(a => a.Status == StatusAgendamento.Agendado && a.DataHora < hoje && a.DataHora >= desde
                // O "!= null" explícito: sem ele, NULL > 0 é NULL no SQL, o NOT de NULL é NULL e o
                // profissional SEM a regra (horas nulas) sumia do aviso.
                && !(a.Profissional != null
                     && a.Profissional.ConcluirAutomaticamenteHoras != null
                     && a.Profissional.ConcluirAutomaticamenteHoras > 0
                     && a.Profissional.ConcluirAutomaticamenteHoras <= Profissional.ConcluirAutomaticamenteHorasMaximo
                     && a.Profissional.ConcluirAutomaticamenteDesde != null
                     && a.DataHora >= a.Profissional.ConcluirAutomaticamenteDesde))
            .OrderBy(a => a.Id).Take(500);
    }

    // ==================== O horário cuja sessão foi lançada POR FORA (dez/2026) ====================
    //
    // "Nenhum horário sem desfecho": o horário vencido, sem chegada, cujo paciente TEM a sessão daquele dia
    // lançada por fora (o Novo atendimento, sem passar pelo horário) — veio, e o atendimento já existe. O laço
    // o encerra apontando para essa sessão pelo MESMO AgendaService.SubstituirPorSessaoAsync da conferência:
    // nenhuma guia nasce (a sessão já tem as dela). Só quando é inequívoco: UMA sessão do dia, da mesma
    // modalidade (na consulta, a mesma especialidade), que nenhum horário usa, e UM horário disputando-a.

    /// <summary>Quem assina o encerramento automático na trilha.</summary>
    public const string OperadorSubstituicao = "sistema:conclusao-automatica (sessão lançada por fora)";

    /// <summary>Os pares (horário, sessão) que o laço encerra — inequívocos, até 120 dias para trás.</summary>
    public async Task<(int HorarioId, int AtendimentoId)[]> SubstituiveisAsync(DateTime agora, int depois = 0, CancellationToken ct = default)
    {
        var hoje = agora.Date;
        var desde = hoje.AddDays(-ConclusaoPorProfissional.DiasMaximoRetroativo);
        // Página a página (200 horários) até achar par ou acabar: uma página inteira sem par não para a busca.
        while (!ct.IsCancellationRequested)
        {
            var horarios = await ConsultaHorariosVencidosSemChegada(hoje, desde, depois).ToListAsync(ct);
            if (horarios.Count == 0) return [];
            var achados = await ParesDaPaginaAsync(horarios, ct);
            if (achados.Length > 0 || horarios.Count < TamanhoDaPagina) return achados;
            depois = horarios[^1].Id;
        }
        return [];
    }

    private const int TamanhoDaPagina = 200;

    private async Task<(int HorarioId, int AtendimentoId)[]> ParesDaPaginaAsync(List<Agendamento> horarios, CancellationToken ct)
    {

        // SEQUENCIAL: o mesmo DbContext não aceita duas consultas ao mesmo tempo.
        var pacientes = horarios.Select(h => h.PacienteId).Distinct().ToList();
        var de = DateOnly.FromDateTime(horarios.Min(h => h.DataHora));
        var ate = DateOnly.FromDateTime(horarios.Max(h => h.DataHora));
        var sessoes = await db.Atendimentos.AsNoTracking().Include(a => a.Codigos)
            .Where(a => pacientes.Contains(a.PacienteId) && a.Data >= de && a.Data <= ate && a.EstornadoEm == null)
            .ToListAsync(ct);
        if (sessoes.Count == 0) return [];
        var idsDasSessoes = sessoes.Select(a => a.Id).ToList();
        var usadas = (await db.Agendamentos.AsNoTracking()
                .Where(a => (a.AtendimentoId != null && idsDasSessoes.Contains(a.AtendimentoId.Value))
                    || (a.AtendimentoSubstitutoId != null && idsDasSessoes.Contains(a.AtendimentoSubstitutoId.Value)))
                .Select(a => new { a.AtendimentoId, a.AtendimentoSubstitutoId })
                .ToListAsync(ct))
            .SelectMany(a => new[] { a.AtendimentoId, a.AtendimentoSubstitutoId })
            .Where(id => id != null).Select(id => id!.Value).ToHashSet();

        // ⚠️ A disputa se mede contra TODOS os horários em aberto do paciente naqueles dias, e não só contra
        // os desta página (dez/2026). A página corta por Id: o concorrente de Id menor já ficou para trás (e
        // a releitura dentro da transação começa NO horário, então nunca o via) e o de Id maior pode estar
        // na página seguinte. Sozinho na página, o horário ambíguo parecia inequívoco e era encerrado.
        var naPagina = horarios.Select(h => h.Id).ToHashSet();
        var concorrentes = await ConsultaConcorrentesSemChegada(pacientes, de.ToDateTime(TimeOnly.MinValue),
            ate.AddDays(1).ToDateTime(TimeOnly.MinValue)).ToListAsync(ct);
        var disputantes = horarios.Concat(concorrentes.Where(c => !naPagina.Contains(c.Id))).ToList();

        var pares = new List<(int HorarioId, int AtendimentoId)>();
        foreach (var h in disputantes)
        {
            var livres = sessoes.Where(a => a.PacienteId == h.PacienteId && a.Data == DateOnly.FromDateTime(h.DataHora)
                && !usadas.Contains(a.Id));
            var iguais = AtendimentoService.IguaisNoDia(livres, h.ModalidadeCodigo ?? h.ModalidadePrevista.ToString(),
                h.ModalidadePrevista == Clinica.Domain.ModalidadeAtendimento.Consulta ? h.EspecialidadeConsultaCodigo : null);
            if (iguais.Count == 1) pares.Add((h.Id, iguais[0].Id));
        }
        // Dois horários disputando a MESMA sessão: ambíguo — fica para a conferência.
        // Só os pares DESTA página saem: o concorrente de fora entra na conta da disputa, não na resposta.
        return pares.GroupBy(p => p.AtendimentoId).Where(g => g.Count() == 1).Select(g => g.Single())
            .Where(p => naPagina.Contains(p.HorarioId))
            .OrderBy(p => p.HorarioId).ToArray();
    }

    /// <summary>
    /// Todo horário em aberto, sem chegada e sem atendimento, destes pacientes no intervalo — sem o corte por
    /// Id nem o teto da página: é contra eles que se decide se uma sessão é disputada. Pública para a rede de tradução.
    /// </summary>
    public IQueryable<Agendamento> ConsultaConcorrentesSemChegada(IReadOnlyCollection<int> pacientes, DateTime de, DateTime ateExclusivo)
        => db.Agendamentos.AsNoTracking()
            .Where(a => pacientes.Contains(a.PacienteId) && a.Status == StatusAgendamento.Agendado && a.ChegadaEm == null
                && a.AtendimentoId == null && a.DataHora >= de && a.DataHora < ateExclusivo);

    /// <summary>O recorte do banco (vencido, em aberto, sem chegada, sem atendimento) — público para a rede de tradução.</summary>
    public IQueryable<Agendamento> ConsultaHorariosVencidosSemChegada(DateTime hoje, DateTime desde, int depois)
        => db.Agendamentos.AsNoTracking()
            .Where(a => a.Id > depois && a.Status == StatusAgendamento.Agendado && a.ChegadaEm == null
                && a.AtendimentoId == null && a.DataHora < hoje && a.DataHora >= desde)
            .OrderBy(a => a.Id).Take(TamanhoDaPagina);

    /// <summary>
    /// Encerra UM horário pela sessão lançada por fora, se o par ainda vale. Mesma transação e mesmo
    /// bloqueio sem espera dos outros laços: rodar duas vezes, ou em duas estações, encerra uma vez só.
    /// </summary>
    public Task<bool> SubstituirPelaSessaoDoDiaAsync(int horarioId, int atendimentoId, DateTime agora, CancellationToken ct = default)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(c => SubstituirNaTransacaoAsync(horarioId, atendimentoId, agora, c), ct);

    private async Task<bool> SubstituirNaTransacaoAsync(int horarioId, int atendimentoId, DateTime agora, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await TentarBloquearAsync(20261202, horarioId, ct)) return false;
        db.ChangeTracker.Clear();
        // A releitura dentro da transação: o par ainda é inequívoco? (outra estação, a recepção ou a
        // correção da GRD podem ter ligado o horário ou a sessão no meio-tempo.)
        var aindaVale = (await SubstituiveisAsync(agora, horarioId - 1, ct))
            .Any(p => p.HorarioId == horarioId && p.AtendimentoId == atendimentoId);
        if (!aindaVale) return false;
        db.ChangeTracker.Clear();
        await agenda.SubstituirPorSessaoAsync(horarioId, atendimentoId, OperadorSubstituicao, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Os rascunhos abertos cuja última alteração passou do prazo (depois de ativar a regra).</summary>
    public async Task<int[]> RascunhosVencidosAsync(DateTime agora, int depois = 0, CancellationToken ct = default)
    {
        var regra = await politica.ObterAsync(ct);
        if (!regra.Automatica) return [];
        var limite = agora.AddHours(-regra.Horas);
        return await db.RascunhosEvolucao.AsNoTracking()
            .Where(r => r.Id > depois && r.EncerradoEm == null && r.AtualizadoEm >= regra.AtivadaEm && r.AtualizadoEm <= limite)
            .OrderBy(r => r.Id).Select(r => r.Id).Take(100).ToArrayAsync(ct);
    }

    /// <summary>
    /// O RASCUNHO VENCIDO (out/2026, "como no Excel"): o médico escreveu e não salvou. Passado o
    /// prazo da última alteração, o sistema GRAVA a evolução em nome de quem escreveu (o mesmo
    /// <c>ProntuarioService.SalvarAsync</c> do Salvar, que versiona) e, havendo horário em
    /// aberto sem impedimento, ENCERRA a sessão e gera as guias — na mesma transação, com a
    /// auditoria dizendo que foi o sistema. Rascunho sem conteúdo encerra sem gravar nada.
    /// </summary>
    public Task<bool> SalvarRascunhoVencidoAsync(int rascunhoId, DateTime agora, CancellationToken ct = default)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(c => SalvarRascunhoNaTransacaoAsync(rascunhoId, agora, c), ct);

    private async Task<bool> SalvarRascunhoNaTransacaoAsync(int rascunhoId, DateTime agora, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await TentarBloquearAsync(20261022, rascunhoId, ct)) return false; // outra estação está nele: pula a vez
        db.ChangeTracker.Clear();
        var regra = await politica.ObterAsync(ct);
        if (!regra.Automatica) return false;
        var r = await db.RascunhosEvolucao.SingleOrDefaultAsync(x => x.Id == rascunhoId, ct);
        if (r is null || r.EncerradoEm is not null || r.AtualizadoEm < regra.AtivadaEm || r.AtualizadoEm.AddHours(regra.Horas) > agora)
            return false;

        var horario = r.AgendamentoId is { } idHorario ? await db.Agendamentos.SingleOrDefaultAsync(a => a.Id == idHorario, ct) : null;
        var conteudo = ConteudoDoRascunho.Ler(r.Conteudo);
        var definicoes = await new CampoPersonalizadoService(repo).DaSessaoAsync(horario?.ModalidadeCodigo, ct);
        var dados = conteudo?.ParaEvolucao(r.EvolucaoId ?? 0, r.PacienteId, r.ProfissionalId, r.AgendamentoId, definicoes);
        r.EncerradoEm = agora;
        // Salvo DEPOIS da última alteração (outra estação, o tablet, um Salvar cujo encerramento
        // do rascunho falhou): o prontuário já tem o mais novo, e regravar o velho o desdiria.
        var vigentes = db.Evolucoes.AsNoTracking().Where(e => e.CanceladaEm == null);
        vigentes = r.EvolucaoId is { } continua ? vigentes.Where(e => e.Id == continua)
            : r.AgendamentoId is { } doHorario ? vigentes.Where(e => e.AgendamentoId == doHorario)
            : vigentes.Where(e => false);
        var alteradoEm = r.AtualizadoEm;
        var gravadaDepois = await vigentes.AnyAsync(e => (e.AtualizadoEm ?? e.CriadoEm) >= alteradoEm, ct);
        if (gravadaDepois || dados is null || !ProntuarioService.TemRegistro(dados))
        {
            r.Desfecho = gravadaDepois ? RascunhoEvolucao.Superado : RascunhoEvolucao.SemConteudo;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return false;
        }

        r.Desfecho = RascunhoEvolucao.SalvoPorPrazo;
        var salva = await new ProntuarioService(repo).SalvarAsync(dados, operador: r.AtualizadoPor ?? Operador, ct: ct);
        r.EvolucaoId = salva.Id;
        await repo.RegistrarAuditoriaAsync(new EventoAuditoria { Operador = Operador, Acao = "RascunhoSalvoPorPrazo",
            PacienteId = r.PacienteId,
            Detalhe = $"Evolução {salva.Id} gravada do rascunho {r.Id}, escrito por {r.AtualizadoPor ?? "?"} e não salvo; "
                      + $"última alteração em {r.AtualizadoEm:dd/MM/yyyy HH:mm}, prazo de {regra.Horas} horas. "
                      + "Ato do sistema; não representa nova avaliação ou assinatura médica." }, ct);
        await db.SaveChangesAsync(ct);

        // Com horário em aberto e sem impedimento (médico, enfermagem do BSV), encerra junto.
        if (horario is { } h && h.DataHora <= agora && await Abertos().AnyAsync(a => a.Id == h.Id, ct)
            && await ImpedimentoAsync(h, regra, agora, ct, gravadaAgoraPorPrazo: true) is null)
        {
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria { Operador = Operador,
                Acao = "ConclusaoAutomaticaPorPrazo", PacienteId = h.PacienteId,
                Detalhe = $"Sessão {h.Id}; prazo de {regra.Horas} horas após a última alteração do texto não salvo. "
                          + "Encerramento administrativo automático; não representa nova avaliação ou assinatura médica." }, ct);
            await agenda.ConcluirAtendimentoClinicoAsync(h.Id, Operador, ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    private IQueryable<Agendamento> Pendentes(PoliticaConclusao regra, DateTime agora, int? id)
    {
        var limite = agora.AddHours(-regra.Horas);
        return Abertos().AsNoTracking()
            .Where(a => (id == null || a.Id == id) && a.DataHora <= agora
                && db.Evolucoes.Any(e => e.AgendamentoId == a.Id && e.CanceladaEm == null
                    && (e.AtualizadoEm ?? e.CriadoEm) >= regra.AtivadaEm && (e.AtualizadoEm ?? e.CriadoEm) <= limite)
                && !db.RascunhosEvolucao.Any(r => r.AgendamentoId == a.Id && r.EncerradoEm == null))
            .OrderBy(a => a.DataHora).Take(100);
    }

    /// <summary>
    /// Quantas pendências <see cref="PendenciasAsync"/> listaria — a mesma consulta, contada no banco.
    /// O aviso de fundo (a cada minuto, em todo posto) usa só o número, e montar a lista custava
    /// uma a três consultas POR LINHA para escrever um motivo que ninguém lia ali (out/2026).
    /// </summary>
    public async Task<int> ContarPendenciasAsync(DateTime agora, CancellationToken ct = default)
    {
        var regra = await politica.ObterAsync(ct);
        if (!regra.Automatica) return 0;
        return await Pendentes(regra, agora, null).CountAsync(ct);
    }

    public async Task<IReadOnlyList<PendenciaConclusao>> PendenciasAsync(DateTime agora, int? id = null, CancellationToken ct = default)
    {
        var regra = await politica.ObterAsync(ct);
        if (!regra.Automatica) return [];
        var lista = await Pendentes(regra, agora, id).Include(a => a.Paciente).Include(a => a.Profissional).ToListAsync(ct);
        var resultado = new List<PendenciaConclusao>();
        foreach (var a in lista)
            resultado.Add(new(a.Id, a.Paciente?.Nome ?? "", a.Profissional?.Nome ?? "", a.DataHora,
                await ImpedimentoAsync(a, regra, agora, ct) ?? "Prazo vencido: aguardando a próxima verificação automática."));
        return resultado;
    }

    public static async Task AcompanharAsync(IServiceScopeFactory scopes, CancellationToken ct, Action<int>? avisar = null)
    {
        var ultimoAviso = DateTime.MinValue;
        var quantidadeAnterior = 0;
        // Quem falhou com exceção (impedimento que o laço não previu) só volta depois de um intervalo longo NESTA estação:
        // antes, a mesma sessão falhava a cada minuto em todas as máquinas (dez/2026: 300+ vezes por dia, cada uma).
        var falhas = new EsperaDepoisDaFalha();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // 1) O texto escrito e não salvo, vencido: grava e encerra ("como no Excel").
                // Em try PRÓPRIO: falhar aqui (o papel restrito do portal sem o grant da tabela
                // nova, uma base ainda sem a migration) nunca pode impedir a etapa 2 — foi
                // exatamente assim, calada, que a conclusão ficou parada de set a out/2026.
                try
                {
                    int rascunhoDepois = 0;
                    while (!ct.IsCancellationRequested)
                    {
                        int[] rascunhos;
                        using (var scope = scopes.CreateScope())
                            rascunhos = await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().RascunhosVencidosAsync(Agora, rascunhoDepois, ct);
                        if (rascunhos.Length == 0) break;
                        foreach (var id in rascunhos)
                        {
                            if (falhas.Esperando("rascunho", id, Agora)) continue;
                            try
                            {
                                using var scope = scopes.CreateScope();
                                await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().SalvarRascunhoVencidoAsync(id, Agora, ct);
                            }
                            catch (Exception ex) when (!ct.IsCancellationRequested)
                            { falhas.Falhou("rascunho", id, Agora); Clinica.Application.Diagnostico.Registrar($"Rascunho {id} vencido não pôde ser salvo; será reavaliado em {EsperaDepoisDaFalha.Intervalo.TotalMinutes:0} min", ex); }
                        }
                        rascunhoDepois = rascunhos[^1];
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { Clinica.Application.Diagnostico.Registrar("Rascunhos vencidos indisponíveis; a conclusão das sessões segue", ex); }

                // 2) As sessões com evolução salva e prazo vencido.
                int depois = 0;
                while (!ct.IsCancellationRequested)
                {
                    int[] ids;
                    using (var scope = scopes.CreateScope())
                        ids = await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().CandidatosAsync(Agora, depois, ct);
                    if (ids.Length == 0) break;
                    foreach (var id in ids)
                    {
                        if (falhas.Esperando("sessao", id, Agora)) continue;
                        try
                        {
                            using var scope = scopes.CreateScope();
                            await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().ConcluirSeVencidoAsync(id, Agora, ct);
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        { falhas.Falhou("sessao", id, Agora); Clinica.Application.Diagnostico.Registrar($"Conclusão automática pendente na sessão {id}; será reavaliada em {EsperaDepoisDaFalha.Intervalo.TotalMinutes:0} min", ex); }
                    }
                    depois = ids[^1];
                }
                // 3) A regra do PROFISSIONAL (nov/2026): horário com chegada, N horas depois.
                // Em try próprio, pela mesma razão da etapa 1: falhar aqui não para as outras.
                // Teto por volta (ConclusaoPorProfissional.MaximoPorVolta): um lote retroativo (a data gravada no
                // passado) anda em fatias de 1 minuto, sem prender o portal; o resto fica para a volta seguinte.
                try
                {
                    int profDepois = 0, feitas = 0;
                    while (!ct.IsCancellationRequested && feitas < ConclusaoPorProfissional.MaximoPorVolta)
                    {
                        int[] ids;
                        using (var scope = scopes.CreateScope())
                            ids = await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().CandidatosPorProfissionalAsync(Agora, profDepois, ct);
                        if (ids.Length == 0) break;
                        foreach (var id in ids.Take(ConclusaoPorProfissional.MaximoPorVolta - feitas))
                        {
                            feitas++;
                            if (falhas.Esperando("profissional", id, Agora)) continue;
                            try
                            {
                                using var scope = scopes.CreateScope();
                                await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().ConcluirPorProfissionalAsync(id, Agora, ct);
                            }
                            catch (Exception ex) when (!ct.IsCancellationRequested)
                            { falhas.Falhou("profissional", id, Agora); Clinica.Application.Diagnostico.Registrar($"Conclusão automática do profissional pendente no horário {id}; será reavaliada em {EsperaDepoisDaFalha.Intervalo.TotalMinutes:0} min", ex); }
                        }
                        profDepois = ids[^1];
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { Clinica.Application.Diagnostico.Registrar("Conclusão automática por profissional indisponível; as outras etapas seguem", ex); }

                // 4) O horário vencido cuja sessão foi lançada por fora (dez/2026): encerrado apontando para ela.
                // Em try próprio, como as outras: falhar aqui não para nada.
                try
                {
                    int subDepois = 0, feitas = 0;
                    while (!ct.IsCancellationRequested && feitas < ConclusaoPorProfissional.MaximoPorVolta)
                    {
                        (int HorarioId, int AtendimentoId)[] pares;
                        using (var scope = scopes.CreateScope())
                            pares = await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().SubstituiveisAsync(Agora, subDepois, ct);
                        if (pares.Length == 0) break;
                        foreach (var (horario, sessao) in pares.Take(ConclusaoPorProfissional.MaximoPorVolta - feitas))
                        {
                            feitas++;
                            if (falhas.Esperando("substituicao", horario, Agora)) continue;
                            try
                            {
                                using var scope = scopes.CreateScope();
                                await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().SubstituirPelaSessaoDoDiaAsync(horario, sessao, Agora, ct);
                            }
                            catch (Exception ex) when (!ct.IsCancellationRequested)
                            { falhas.Falhou("substituicao", horario, Agora); Clinica.Application.Diagnostico.Registrar($"Horário {horario} não pôde ser encerrado pela sessão lançada por fora; será reavaliado em {EsperaDepoisDaFalha.Intervalo.TotalMinutes:0} min", ex); }
                        }
                        subDepois = pares[^1].HorarioId;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { Clinica.Application.Diagnostico.Registrar("Encerramento pela sessão lançada por fora indisponível; as outras etapas seguem", ex); }

                if (avisar is not null)
                {
                    using var scope = scopes.CreateScope();
                    var quantidade = await scope.ServiceProvider.GetRequiredService<ConclusaoAutomaticaService>().ContarPendenciasAsync(Agora, ct);
                    if (quantidade > 0 && (quantidade != quantidadeAnterior || Agora - ultimoAviso >= TimeSpan.FromHours(1)))
                    { avisar(quantidade); ultimoAviso = Agora; }
                    quantidadeAnterior = quantidade;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            { Clinica.Application.Diagnostico.Registrar("Verificação automática de sessões indisponível", ex); }
            try { await Task.Delay(TimeSpan.FromMinutes(1), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        }
    }
}

/// <summary>
/// A espera depois de uma falha do laço automático, por estação (dez/2026): a mesma sessão não é retentada a cada minuto.
/// Volta depois de <see cref="Intervalo"/> — e mais cedo nunca, porque o impedimento que o laço não previu não se resolve
/// sozinho em um minuto. Pública para o teste.
/// </summary>
public sealed class EsperaDepoisDaFalha
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromHours(1);
    private readonly Dictionary<(string, int), DateTime> _falhouEm = [];

    public void Falhou(string etapa, int id, DateTime agora) => _falhouEm[(etapa, id)] = agora;

    public bool Esperando(string etapa, int id, DateTime agora)
    {
        if (!_falhouEm.TryGetValue((etapa, id), out var quando)) return false;
        if (agora - quando < Intervalo) return true;
        _falhouEm.Remove((etapa, id));
        return false;
    }
}
