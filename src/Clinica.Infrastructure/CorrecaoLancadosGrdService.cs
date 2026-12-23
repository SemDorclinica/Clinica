using System.Data;
using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Microsoft.EntityFrameworkCore;
using Clinica.Application.Formatacao;

namespace Clinica.Infrastructure;

/// <summary>Um código na correção: o que existe e o que a regra quer. <c>Acao</c>: "ok", "ajustar", "criar" ou "sem par".</summary>
public sealed record CodigoNaCorrecaoGrd(int? Id, TipoCodigo Tipo, OrdemCodigo Ordem, StatusCodigo Status, DateOnly Prevista,
    FormaObtencao Forma, string? Descricao, string? Senha, string Acao, string? Diferenca,
    Especialidade? Especialidade = null, string? EspecialidadeCodigo = null);

/// <summary>O que a correção faria com UM atendimento lançado por fora do motor.</summary>
public sealed record AnaliseCorrecaoGrd(
    int AtendimentoId, string? Numero, int PacienteId, string Paciente, DateOnly Data, string ModalidadeCodigo,
    Categoria CategoriaAtual, Categoria CategoriaDaRegra, Categoria? FichaDe, Categoria? FichaPara,
    DateTime? RealizadoAtual, DateTime? RealizadoNovo, string OrigemDoHorario,
    int? HorarioParaLigar, IReadOnlyList<int> EvolucoesParaLigar, IReadOnlyList<CodigoNaCorrecaoGrd> Codigos,
    IReadOnlyList<string> Avisos, string? Recusa)
{
    public bool Pode => Recusa is null;
    public bool MudaAlgo => Pode && (CategoriaAtual != CategoriaDaRegra || FichaPara is not null || RealizadoNovo != RealizadoAtual
                                     || HorarioParaLigar is not null || EvolucoesParaLigar.Count > 0
                                     || Codigos.Any(c => c.Acao is "ajustar" or "criar"));
}

/// <summary>
/// CORREÇÃO DOS ATENDIMENTOS LANÇADOS POR FORA DO MOTOR (dez/2026, pedido da direção): a conferência das
/// GRDs lançou atendimentos por SQL direto (auditoria <c>AtendimentoLancadoPelaGrd</c>), com UM código
/// baixado, a categoria da ficha e o horário 12:00. Aqui cada um é refeito pela REGRA
/// (<see cref="AtendimentoService.PreverParaExistenteAsync"/>, a mesma montagem do lançamento) e comparado:
/// categoria, códigos (o 2º quando a regra pede), forma/ordem/prevista do código baixado, o horário real
/// (agenda do dia, senão a evolução) e as evoluções soltas do dia.
/// <para>
/// ⚠️ A BAIXA e a SENHA que já estão lá ficam como estão (vieram da GRD e estão certas): o código baixado só
/// recebe ordem, prevista, forma e descrição da regra; o que falta nasce como a regra manda. Nada é apagado.
/// </para>
/// </summary>
public sealed class CorrecaoLancadosGrdService(ClinicaDbContext db, IClinicaRepositorio repo, AtendimentoService atendimentos)
{
    /// <summary>A trilha que marca os atendimentos lançados pelo SQL da conferência.</summary>
    public const string AcaoDoLancamentoPorFora = "AtendimentoLancadoPelaGrd";

    /// <summary>Os atendimentos a conferir: os do código com a trilha do lançamento por fora, não estornados.</summary>
    public async Task<IReadOnlyList<int>> CandidatosAsync(CancellationToken ct = default)
    {
        var codigos = db.Auditoria.Where(a => a.Acao == AcaoDoLancamentoPorFora && a.CodigoId != null).Select(a => a.CodigoId!.Value);
        return await db.Codigos.Where(c => codigos.Contains(c.Id) && c.Atendimento!.EstornadoEm == null)
            .Select(c => c.AtendimentoId).Distinct().OrderBy(x => x).ToListAsync(ct);
    }

    public async Task<AnaliseCorrecaoGrd> AnalisarAsync(int atendimentoId, CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        try { return await AnalisarNoContextoAsync(atendimentoId, ct); }
        finally { db.ChangeTracker.Clear(); }
    }

    private async Task<AnaliseCorrecaoGrd> AnalisarNoContextoAsync(int atendimentoId, CancellationToken ct)
    {
        var avisos = new List<string>();
        var a = await db.Atendimentos.AsNoTracking().Include(x => x.Codigos).Include(x => x.Paciente)
            .SingleOrDefaultAsync(x => x.Id == atendimentoId, ct);
        if (a is null)
            return new(atendimentoId, null, 0, "?", default, "", default, default, null, null, null, null, "", null, [], [], avisos,
                "Atendimento não encontrado.");
        AnaliseCorrecaoGrd Recusa(string motivo) => new(a.Id, a.Numero, a.PacienteId, a.Paciente?.Nome ?? "?", a.Data, a.ModalidadeCodigo,
            a.Categoria, a.Categoria, null, null, a.RealizadoEm, a.RealizadoEm, "", null, [], [], avisos, motivo);
        if (a.EstornadoEm is not null) return Recusa("Atendimento estornado: fica como está.");
        if (a.Paciente is null) return Recusa("Paciente não encontrado.");
        if (a.Paciente.ConvenioADefinir) return Recusa("A ficha está com o convênio A DEFINIR: defina antes de corrigir.");

        // 1. A REGRA, como no lançamento (os códigos deste atendimento fora do histórico).
        var regra = await atendimentos.PreverParaExistenteAsync(a, ct);
        avisos.AddRange(regra.Avisos);

        // 2. Os códigos: cada existente casa com o da regra do mesmo tipo (de preferência a mesma ordem);
        //    o que sobra da regra nasce; o que não tem par fica (é baixa da GRD) e avisa.
        var livres = regra.Codigos.ToList();
        var codigos = new List<CodigoNaCorrecaoGrd>();
        foreach (var e in a.Codigos.OrderBy(c => c.Ordem).ThenBy(c => c.Id))
        {
            var par = livres.FirstOrDefault(n => n.Tipo == e.Tipo && n.Ordem == e.Ordem) ?? livres.FirstOrDefault(n => n.Tipo == e.Tipo);
            if (par is null)
            {
                codigos.Add(new(e.Id, e.Tipo, e.Ordem, e.Status, e.DataPrevistaFaturamento, e.FormaObtencao, e.Descricao, e.NumeroGuiaReal,
                    "sem par", "a regra não gera guia deste tipo; fica como está", e.Especialidade, e.EspecialidadeCodigo));
                avisos.Add($"O código #{e.Id} ({e.Tipo}, senha {e.NumeroGuiaReal}) não tem par na regra: fica como está, confira.");
                continue;
            }
            livres.Remove(par);
            var dif = new List<string>();
            if (e.Ordem != par.Ordem) dif.Add($"ordem {e.Ordem} → {par.Ordem}");
            if (e.DataPrevistaFaturamento != par.DataPrevistaFaturamento) dif.Add($"prevista {e.DataPrevistaFaturamento:dd/MM/yyyy} → {par.DataPrevistaFaturamento:dd/MM/yyyy}");
            if (e.FormaObtencao != par.FormaObtencao) dif.Add($"forma {e.FormaObtencao} → {par.FormaObtencao}");
            if (!string.Equals(e.Descricao, par.Descricao, StringComparison.Ordinal)) dif.Add($"descrição “{e.Descricao}” → “{par.Descricao}”");
            if (e.EspecialidadeCodigo != par.EspecialidadeCodigo) dif.Add($"especialidade {e.EspecialidadeCodigo ?? "—"} → {par.EspecialidadeCodigo ?? "—"}");
            codigos.Add(new(e.Id, par.Tipo, par.Ordem, e.Status, par.DataPrevistaFaturamento, par.FormaObtencao, par.Descricao, e.NumeroGuiaReal,
                dif.Count == 0 ? "ok" : "ajustar", dif.Count == 0 ? null : string.Join("; ", dif), par.Especialidade, par.EspecialidadeCodigo));
        }
        foreach (var n in livres)
            codigos.Add(new(null, n.Tipo, n.Ordem, n.Status, n.DataPrevistaFaturamento, n.FormaObtencao, n.Descricao, null, "criar", null,
                n.Especialidade, n.EspecialidadeCodigo));

        // 3. Outros atendimentos do paciente no dia: com dois, a evolução solta não tem dono certo.
        var outrosNoDia = await db.Atendimentos.AsNoTracking()
            .Where(x => x.PacienteId == a.PacienteId && x.Data == a.Data && x.Id != a.Id && x.EstornadoEm == null)
            .Select(x => x.Id).ToListAsync(ct);

        // 4. O horário real: o horário ligado; senão um livre do dia na mesma modalidade (que passa a ser deste);
        //    senão a evolução do dia; senão um horário cancelado/falta do dia (avisa); senão fica.
        var (inicio, fim) = (a.Data.ToDateTime(TimeOnly.MinValue), a.Data.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var agenda = await db.Agendamentos.AsNoTracking()
            .Where(x => x.PacienteId == a.PacienteId && x.DataHora >= inicio && x.DataHora < fim)
            .Select(x => new { x.Id, x.DataHora, x.Status, x.AtendimentoId, x.ModalidadePrevista }).OrderBy(x => x.DataHora).ToListAsync(ct);
        var evolucoes = await db.Evolucoes.AsNoTracking()
            .Where(e => e.PacienteId == a.PacienteId && e.Data == a.Data && e.CanceladaEm == null)
            .Select(e => new { e.Id, e.CriadoEm, e.AtendimentoId, e.AgendamentoId }).OrderBy(e => e.CriadoEm).ToListAsync(ct);

        int? ligar = null;
        DateTime? realizado;
        string origem;
        if (agenda.FirstOrDefault(x => x.AtendimentoId == a.Id) is { } ligado)
            (realizado, origem) = (ligado.DataHora, $"horário #{ligado.Id} ({ligado.Status}), já ligado");
        else if (agenda.FirstOrDefault(x => x.AtendimentoId == null && x.ModalidadePrevista == a.Modalidade
                                            && x.Status != StatusAgendamento.Cancelado && x.Status != StatusAgendamento.Faltou) is { } livre)
            (realizado, origem, ligar) = (livre.DataHora, $"horário #{livre.Id} ({livre.Status}), passa a ser deste atendimento", livre.Id);
        else if (evolucoes.FirstOrDefault(e => e.AtendimentoId == null || e.AtendimentoId == a.Id) is { } ev)
            (realizado, origem) = (ev.CriadoEm, $"evolução #{ev.Id} (hora em que foi escrita)");
        else if (agenda.FirstOrDefault(x => x.Status is StatusAgendamento.Cancelado or StatusAgendamento.Faltou) is { } cancelado)
        {
            (realizado, origem) = (cancelado.DataHora, $"horário #{cancelado.Id}, que está {cancelado.Status}");
            avisos.Add($"O horário do dia está {cancelado.Status} (#{cancelado.Id}): a hora vem dele; o status fica como está, confira.");
        }
        else
        {
            (realizado, origem) = (a.RealizadoEm, "sem horário nem evolução no dia: fica como está");
            avisos.Add("Sem horário nem evolução no dia: o horário fica o lançado (12:00).");
        }
        if (agenda.Any(x => x.AtendimentoId == null && x.Id != ligar && x.Status == StatusAgendamento.Agendado))
            avisos.Add("Há outro horário do dia ainda Agendado e sem atendimento: fica para o Fechamento do dia.");

        // 5. Evoluções soltas do dia: ligam quando este é o ÚNICO atendimento do paciente no dia.
        var soltas = evolucoes.Where(e => e.AtendimentoId == null && (e.AgendamentoId == null || e.AgendamentoId == ligar)).Select(e => e.Id).ToList();
        if (soltas.Count > 0 && outrosNoDia.Count > 0)
        {
            avisos.Add($"O paciente tem outro atendimento no dia (#{string.Join(", #", outrosNoDia)}): {Plural.Palavra(soltas.Count, "a evolução", "as evoluções")} #{string.Join(", #", soltas)} "
                       + $"{Plural.Palavra(soltas.Count, "fica", "ficam")} para a pessoa ligar ao certo.");
            soltas = [];
        }

        // 6. A ficha: a categoria dela é a do atendimento MAIS RECENTE (como no lançamento).
        var maisRecente = await db.Atendimentos.AsNoTracking()
            .Where(x => x.PacienteId == a.PacienteId && x.EstornadoEm == null)
            .OrderByDescending(x => x.Data).ThenByDescending(x => x.Id).Select(x => x.Id).FirstAsync(ct);
        Categoria? fichaPara = maisRecente == a.Id && !SessaoParticular.ApesarDoConvenio(a.Paciente, a.Particular)
                                                   && a.Paciente.Categoria != regra.Categoria
            ? regra.Categoria : null;

        return new(a.Id, a.Numero, a.PacienteId, a.Paciente.Nome, a.Data, a.ModalidadeCodigo,
            a.Categoria, regra.Categoria, fichaPara is null ? null : a.Paciente.Categoria, fichaPara,
            a.RealizadoEm, realizado, origem, ligar, soltas, codigos, avisos, null);
    }

    /// <summary>Aplica a correção de UM atendimento, numa transação, refazendo a análise lá dentro.</summary>
    public async Task<(bool Sucesso, string Mensagem)> AplicarAsync(int atendimentoId, string operador, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador)) throw new InvalidOperationException("A correção leva quem corrigiu.");
        db.ChangeTracker.Clear();
        try
        {
            return await TransacaoResiliente.ExecutarAsync(db, async c =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, c);
                var pacienteId = await db.Atendimentos.Where(x => x.Id == atendimentoId).Select(x => x.PacienteId).SingleAsync(c);
                if (db.Database.IsNpgsql())
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(20261202, {pacienteId})", c);
                db.ChangeTracker.Clear();
                var an = await AnalisarNoContextoAsync(atendimentoId, c);
                db.ChangeTracker.Clear();
                if (!an.Pode) throw new InvalidOperationException(an.Recusa);
                if (!an.MudaAlgo) { await tx.CommitAsync(c); return (true, "Nada a corrigir."); }

                var a = await db.Atendimentos.Include(x => x.Codigos).Include(x => x.Paciente).SingleAsync(x => x.Id == atendimentoId, c);
                var feito = new List<string>();
                if (a.Categoria != an.CategoriaDaRegra) { feito.Add($"categoria {a.Categoria} → {an.CategoriaDaRegra}"); a.Categoria = an.CategoriaDaRegra; }
                if (an.FichaPara is { } ficha) { feito.Add($"ficha {a.Paciente!.Categoria} → {ficha}"); a.Paciente!.Categoria = ficha; }
                if (an.RealizadoNovo != a.RealizadoEm) { feito.Add($"realizado {a.RealizadoEm:dd/MM HH:mm} → {an.RealizadoNovo:dd/MM HH:mm}"); a.RealizadoEm = an.RealizadoNovo; }
                foreach (var cod in an.Codigos)
                {
                    if (cod.Acao == "ajustar" && a.Codigos.SingleOrDefault(x => x.Id == cod.Id) is { } e)
                    {
                        (e.Ordem, e.DataPrevistaFaturamento, e.FormaObtencao, e.Descricao) = (cod.Ordem, cod.Prevista, cod.Forma, cod.Descricao);
                        (e.Especialidade, e.EspecialidadeCodigo) = (cod.Especialidade, cod.EspecialidadeCodigo);
                        feito.Add($"código #{e.Id}: {cod.Diferenca}");
                    }
                    else if (cod.Acao == "criar")
                    {
                        a.Codigos.Add(new CodigoFaturamento
                        {
                            Tipo = cod.Tipo, Ordem = cod.Ordem, DataPrevistaFaturamento = cod.Prevista, FormaObtencao = cod.Forma,
                            Status = cod.Status, Descricao = cod.Descricao,
                            EspecialidadeCodigo = cod.EspecialidadeCodigo, Especialidade = cod.Especialidade
                        });
                        feito.Add($"código novo {cod.Tipo} {cod.Ordem} ({cod.Status}, prevista {cod.Prevista:dd/MM/yyyy})");
                    }
                }
                if (an.HorarioParaLigar is { } h)
                {
                    var horario = await db.Agendamentos.SingleAsync(x => x.Id == h, c);
                    horario.AtendimentoId = a.Id;
                    if (horario.Status == StatusAgendamento.Agendado) horario.Status = StatusAgendamento.Realizado;
                    feito.Add($"horário #{h} ligado");
                }
                if (an.EvolucoesParaLigar.Count > 0)
                {
                    var ids = an.EvolucoesParaLigar.ToList();
                    foreach (var e in await db.Evolucoes.Where(x => ids.Contains(x.Id) && x.AtendimentoId == null).ToListAsync(c))
                        e.AtendimentoId = a.Id;
                    feito.Add($"evolução #{string.Join(", #", ids)} ligada");
                }
                await repo.RegistrarAuditoriaAsync(new EventoAuditoria
                {
                    Operador = operador.Trim(), Acao = "AtendimentoCorrigidoPeloMotor", PacienteId = a.PacienteId,
                    Detalhe = $"Atendimento {a.Numero} de {a.Data:dd/MM/yyyy} (lançado por fora do motor) refeito pela regra, mantendo baixa e senha: "
                              + string.Join("; ", feito) + "."
                }, c);
                await repo.SalvarAsync(c);
                await tx.CommitAsync(c);
                return (true, string.Join("; ", feito));
            }, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return (false, ex.Message);
        }
    }
}
