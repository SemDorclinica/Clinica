using System.Data;
using Clinica.Application.Abstracoes;
using Clinica.Application.Grd;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Microsoft.EntityFrameworkCore;
using Clinica.Application.Formatacao;

namespace Clinica.Infrastructure;

/// <summary>Uma guia que o motor geraria, para a prévia (nada gravado).</summary>
public sealed record CodigoPrevistoGrd(TipoCodigo Tipo, OrdemCodigo Ordem, StatusCodigo Status, DateOnly Prevista, bool RecebeABaixa);

/// <summary>
/// O que a regularização faria com UMA guia cobrada sem atendimento — ou por que não faz. Sai do
/// <c>--simular</c> e é refeita, dentro da transação, pelo <c>--aplicar</c>.
/// </summary>
public sealed record AnaliseRegularizacaoGrd(
    PedidoRegularizacaoGrd Pedido,
    bool Pode,
    string? Recusa,
    string Paciente,
    string ConvenioCodigo,
    string ConvenioNome,
    // A ficha está "A definir": o convênio da GRD é gravado nela antes de lançar.
    bool DefineConvenio,
    string Prova,
    string ModalidadeCodigo,
    string? Especialidade,
    string? OrigemDaEspecialidade,
    Categoria? Categoria,
    IReadOnlyList<CodigoPrevistoGrd> Codigos,
    IReadOnlyList<string> Avisos);

public sealed record ResultadoRegularizacaoGrd(PedidoRegularizacaoGrd Pedido, bool Sucesso, string Mensagem,
    string? Atendimento = null, int? CodigoId = null);

/// <summary>
/// REGULARIZAÇÃO de guia cobrada sem atendimento (dez/2026, pedido do dono): a operadora cobrou e
/// pagou uma sessão que existiu (há PROVA: evolução do dia, horário do dia não cancelado ou execução
/// confirmada no portal), mas ninguém lançou o atendimento — então a guia não existe no sistema.
///
/// Nada se escreve por fora do motor: o atendimento nasce pelo <see cref="AtendimentoService.MontarAsync"/>
/// (a regra do convênio, <c>GerarPelaRegraAsync</c>, a mesma do lançamento e da recuperação de guias),
/// a ficha "A definir" ganha o convênio pelo <see cref="PacienteService.DefinirConvenioAsync"/>, e a baixa
/// é a do caminho único (<see cref="FaturamentoService.DarBaixaAsync"/>, com a crítica do número). Tudo
/// numa transação: ou o atendimento nasce baixado, ou nada fica.
///
/// Recusa (e só lista) quando: o paciente é de outro convênio; já há atendimento da mesma modalidade no
/// dia; o número já está noutra guia (cobrada duas vezes); a prova não existe; a regra não gera guia
/// faturável do tipo; a baixa pediria a guia ANS (Petrobras — vai pela tela de baixa).
///
/// ⚠️ Não roda a metade da PRESENÇA que reabre não conformidades (<c>PrepararPresencaAsync</c>): o
/// lançamento é retroativo, e "o paciente voltou hoje" não é verdade. A renovação da consulta
/// (<c>ConcluirPresencaAsync</c>) roda, com a data da sessão — a consulta aconteceu.
/// </summary>
public sealed class RegularizacaoGrdService(
    ClinicaDbContext db, IClinicaRepositorio repo, AtendimentoService atendimentos,
    PacienteService pacientes, FaturamentoService faturamento)
{
    public const string OperadorDoServidor = "Servidor (GRD)";

    /// <summary>Confere o pedido e simula a regra, sem gravar nada.</summary>
    public async Task<AnaliseRegularizacaoGrd> AnalisarAsync(PedidoRegularizacaoGrd p, CancellationToken ct = default)
    {
        try
        {
            return await AnalisarNoContextoAsync(p, ct);
        }
        finally
        {
            // A simulação mexe no convênio da ficha EM MEMÓRIA (para a regra ver o da GRD) — nunca salva.
            db.ChangeTracker.Clear();
        }
    }

    private async Task<AnaliseRegularizacaoGrd> AnalisarNoContextoAsync(PedidoRegularizacaoGrd p, CancellationToken ct)
    {
        var avisos = new List<string>();
        AnaliseRegularizacaoGrd Recusa(string motivo, string paciente = "?", string conv = "", string convNome = "", bool define = false,
            string prova = "", string? esp = null, string? origem = null)
            => new(p, false, motivo, paciente, conv, convNome, define, prova, p.Modalidade, esp, origem, null, [], avisos);

        var convenios = await db.Convenios.AsNoTracking().Select(c => new { c.Codigo, c.Nome, c.Ativo }).ToListAsync(ct);
        var alvo = LeitoresDeGrd.Normalizar(p.Convenio).Replace(" ", "");
        var conv = convenios.FirstOrDefault(c => string.Equals(c.Codigo, p.Convenio.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? convenios.SingleOrDefault(c => LeitoresDeGrd.Normalizar(c.Nome).Replace(" ", "") == alvo);
        if (conv is null || conv.Codigo == ConvenioCadastro.CodigoADefinir)
            return Recusa($"Convênio \"{p.Convenio}\" não encontrado no catálogo.");

        var paciente = await db.Pacientes.SingleOrDefaultAsync(x => x.Id == p.PacienteId, ct);
        if (paciente is null) return Recusa($"Paciente {p.PacienteId} não encontrado.");
        var define = paciente.ConvenioADefinir;
        if (!define && !string.Equals(paciente.ConvenioCodigo, conv.Codigo, StringComparison.OrdinalIgnoreCase))
            return Recusa($"A ficha está em outro convênio ({paciente.ConvenioNome}); a GRD é de {conv.Nome}. Confira o paciente.",
                paciente.Nome, conv.Codigo, conv.Nome);

        if (CatalogoModalidades.Ativas.All(m => !string.Equals(m.Codigo, p.Modalidade, StringComparison.Ordinal))
            && !Enum.TryParse<ModalidadeAtendimento>(p.Modalidade, out _))
            return Recusa($"Modalidade \"{p.Modalidade}\" não existe no catálogo.", paciente.Nome, conv.Codigo, conv.Nome, define);
        var modalidade = CatalogoModalidades.Base(p.Modalidade);
        var tipoGuia = LeitorLoteRegularizacaoGrd.TipoDaGuia(modalidade);

        // O número já está numa guia? Do mesmo paciente e dia, a linha já foi regularizada; de outro, é cobrança dupla.
        var numero = p.Numero.Trim();
        var usado = await db.Codigos.AsNoTracking()
            .Where(c => c.NumeroGuiaReal != null && c.NumeroGuiaReal.Trim().ToUpper() == numero.ToUpper())
            .Select(c => new { c.Id, c.Atendimento!.Numero, c.Atendimento.PacienteId, c.Atendimento.Data }).FirstOrDefaultAsync(ct);
        if (usado is not null)
            return Recusa(usado.PacienteId == p.PacienteId && usado.Data == p.Data
                    ? $"Já regularizada: o atendimento {usado.Numero ?? "?"} do dia tem a guia com {numero}. Nada a fazer."
                    : $"O número {numero} já está na guia {usado.Id} (paciente {usado.PacienteId}, {usado.Data:dd/MM/yyyy}): cobrada duas vezes? Só listar.",
                paciente.Nome, conv.Codigo, conv.Nome, define);

        // A sessão já existe? Então não é caso de lançar: é a conferência normal (baixa ou correção).
        var doDia = await db.Atendimentos.AsNoTracking()
            .Where(a => a.PacienteId == p.PacienteId && a.Data == p.Data && a.EstornadoEm == null)
            .Select(a => new { a.Numero, a.Id, a.Modalidade, Tipos = a.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel).Select(c => c.Tipo).ToList() })
            .ToListAsync(ct);
        if (doDia.FirstOrDefault(a => a.Modalidade == modalidade || a.Tipos.Any(t => ConciliacaoGrd.TipoServe(t, tipoGuia))) is { } ja)
            return Recusa($"Já há atendimento {ja.Numero ?? "#" + ja.Id} no dia com guia deste tipo: dê baixa nele, não lance outro.",
                paciente.Nome, conv.Codigo, conv.Nome, define);
        if (RegraNumeroGuia.Criticar(numero, CatalogoConvenios.FormatoDoNumeroDaGuia(conv.Codigo)) is { } critica)
            return Recusa(critica, paciente.Nome, conv.Codigo, conv.Nome, define);

        // A PROVA, conferida no banco (a do portal é a palavra de quem regulariza, e fica na trilha).
        var (inicio, fim) = (p.Data.ToDateTime(TimeOnly.MinValue), p.Data.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var evolucoes = await db.Evolucoes.AsNoTracking()
            .Where(e => e.PacienteId == p.PacienteId && e.Data == p.Data && e.CanceladaEm == null)
            .Select(e => new { e.Id, e.ProfissionalId, e.CriadoPor, e.AtendimentoId }).ToListAsync(ct);
        var agenda = await db.Agendamentos.AsNoTracking()
            .Where(a => a.PacienteId == p.PacienteId && a.DataHora >= inicio && a.DataHora < fim
                        && a.Status != StatusAgendamento.Cancelado && a.Status != StatusAgendamento.Faltou)
            .Select(a => new { a.Id, a.DataHora, a.ProfissionalId, a.EspecialidadeConsultaCodigo, a.AtendimentoId, a.Particular }).ToListAsync(ct);
        string prova;
        switch (p.Prova)
        {
            case ProvaGrd.Evolucao when evolucoes.Count > 0:
                prova = "evolução " + string.Join(", ", evolucoes.Select(e => "#" + e.Id)) + $" de {p.Data:dd/MM/yyyy}";
                break;
            case ProvaGrd.Agenda when agenda.Count > 0:
                prova = "horário " + string.Join(", ", agenda.Select(a => $"#{a.Id} ({a.DataHora:dd/MM HH:mm})"));
                break;
            case ProvaGrd.Portal:
                prova = "execução confirmada no portal da operadora (declarada por quem regulariza)";
                break;
            default:
                return Recusa(p.Prova == ProvaGrd.Evolucao ? $"Sem evolução do paciente em {p.Data:dd/MM/yyyy}: sem prova, só listar."
                    : $"Sem horário (não cancelado) do paciente em {p.Data:dd/MM/yyyy}: sem prova, só listar.",
                    paciente.Nome, conv.Codigo, conv.Nome, define);
        }
        if (agenda.Any(a => a.Particular)) avisos.Add("O horário do dia está marcado como PARTICULAR — confira antes de aplicar.");

        // A especialidade da consulta: a do pedido; senão a de quem atendeu (horário, ou autor da evolução).
        string? especialidade = null, origem = null;
        if (modalidade == ModalidadeAtendimento.Consulta)
        {
            if (p.Especialidade is { } pedida)
            {
                especialidade = CatalogoEspecialidades.Ativas.FirstOrDefault(e =>
                        string.Equals(e.Codigo, pedida, StringComparison.OrdinalIgnoreCase)
                        || LeitoresDeGrd.Normalizar(e.Nome) == LeitoresDeGrd.Normalizar(pedida))?.Codigo;
                if (especialidade is null)
                    return Recusa($"Especialidade \"{pedida}\" não existe no catálogo.", paciente.Nome, conv.Codigo, conv.Nome, define, prova);
                origem = "informada";
            }
            else if (agenda.FirstOrDefault(a => a.EspecialidadeConsultaCodigo != null) is { } ag)
                (especialidade, origem) = (ag.EspecialidadeConsultaCodigo, $"do horário #{ag.Id}");
            else
            {
                var profs = await db.Profissionais.AsNoTracking().Select(x => new { x.Id, x.Nome, x.EspecialidadeCodigo }).ToListAsync(ct);
                foreach (var e in evolucoes)
                {
                    var autor = e.CriadoPor is { } c ? c.Split(" (")[0].Trim() : null;
                    var prof = profs.FirstOrDefault(x => x.Id == e.ProfissionalId)
                               ?? profs.FirstOrDefault(x => autor != null && string.Equals(x.Nome, autor, StringComparison.OrdinalIgnoreCase));
                    if (prof?.EspecialidadeCodigo is { Length: > 0 } esp) { (especialidade, origem) = (esp, $"de {prof.Nome}, autor(a) da evolução #{e.Id}"); break; }
                }
            }
            if (especialidade is null) avisos.Add("Especialidade da consulta não deduzida: informe no CSV (consulta:Psiquiatria).");
        }

        // A REGRA, simulada com o convênio da GRD (a ficha "A definir" só muda em memória aqui).
        if (define)
        {
            paciente.ConvenioCodigo = conv.Codigo;
            paciente.Convenio = CatalogoConvenios.Familia(conv.Codigo);
        }
        var previa = await atendimentos.PreverAsync(p.PacienteId, p.Data, modalidade, ct,
            modalidadeCodigo: p.Modalidade, especialidadeConsultaCodigo: especialidade);
        avisos.AddRange(previa.Avisos);
        var alvoDaBaixa = CodigoDaBaixa(previa.Codigos, tipoGuia);
        var codigos = previa.Codigos.Select(c => new CodigoPrevistoGrd(c.Tipo, c.Ordem, c.Status, c.DataPrevistaFaturamento, ReferenceEquals(c, alvoDaBaixa))).ToList();
        if (alvoDaBaixa is null)
            return new(p, false, "A regra do convênio não gera guia faturável deste tipo para esta sessão: só listar.", paciente.Nome,
                conv.Codigo, conv.Nome, define, prova, p.Modalidade, especialidade, origem, previa.Categoria, codigos, avisos);
        if (GuiaAnsNaBaixa.Exige(alvoDaBaixa.Tipo, conv.Codigo, CatalogoConvenios.Familia(conv.Codigo)))
            return new(p, false, "A baixa deste convênio pede a guia ANS: faça pela tela de baixa.", paciente.Nome,
                conv.Codigo, conv.Nome, define, prova, p.Modalidade, especialidade, origem, previa.Categoria, codigos, avisos);

        return new(p, true, null, paciente.Nome, conv.Codigo, conv.Nome, define, prova, p.Modalidade, especialidade, origem,
            previa.Categoria, codigos, avisos);
    }

    /// <summary>A guia que recebe a senha da GRD: a 1ª faturável do tipo (a acupuntura, numa sessão com eletro).</summary>
    public static CodigoFaturamento? CodigoDaBaixa(IEnumerable<CodigoFaturamento> codigos, TipoGuiaGrd tipo)
        => codigos.Where(c => c.Status == StatusCodigo.Aberto && ConciliacaoGrd.TipoServe(c.Tipo, tipo))
            .OrderBy(c => c.Ordem).ThenBy(c => c.Tipo).FirstOrDefault();

    /// <summary>
    /// Lança o atendimento e dá a baixa — numa transação, depois de refazer a análise lá dentro (o que
    /// mudou desde a simulação não passa). Falha devolve a frase; nada fica gravado.
    /// </summary>
    public async Task<ResultadoRegularizacaoGrd> AplicarAsync(PedidoRegularizacaoGrd p, string operador, DateOnly dataBaixa,
        Func<ResultadoRegularizacaoGrd, CancellationToken, Task>? depoisDoLancamento = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador)) throw new InvalidOperationException("A regularização leva quem regularizou.");
        db.ChangeTracker.Clear();
        ResultadoRegularizacaoGrd resultado;
        Atendimento? lancado = null;
        try
        {
            resultado = await TransacaoResiliente.ExecutarAsync(db, async c =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, c);
                if (db.Database.IsNpgsql())
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(20261202, {p.PacienteId})", c);
                var r = await AplicarNaTransacaoAsync(p, operador.Trim(), dataBaixa, c);
                lancado = r.Atendimento;
                if (depoisDoLancamento is not null) await depoisDoLancamento(r.Resultado, c);
                await tx.CommitAsync(c);
                return r.Resultado;
            }, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return new ResultadoRegularizacaoGrd(p, false, ex.Message);
        }

        // Depois do commit, como no lançamento: a renovação da consulta tem gravação própria e não desfaz nada.
        if (lancado is not null)
        {
            var avisos = await atendimentos.ConcluirPresencaAsync(lancado, ct);
            if (avisos.Count > 0) resultado = resultado with { Mensagem = resultado.Mensagem + " " + string.Join(" ", avisos) };
        }
        return resultado;
    }

    private async Task<(ResultadoRegularizacaoGrd Resultado, Atendimento Atendimento)> AplicarNaTransacaoAsync(
        PedidoRegularizacaoGrd p, string operador, DateOnly dataBaixa, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var a = await AnalisarAsync(p, ct);
        if (!a.Pode) throw new InvalidOperationException(a.Recusa);

        if (a.DefineConvenio)
            await pacientes.DefinirConvenioAsync(p.PacienteId, a.ConvenioCodigo, operador: operador, ct: ct);

        var modalidade = CatalogoModalidades.Base(a.ModalidadeCodigo);
        var montado = await atendimentos.MontarAsync(p.PacienteId, p.Data, modalidade,
            $"Regularização da GRD ({a.ConvenioNome}): guia {p.Numero} cobrada sem atendimento; prova: {a.Prova}.", ct,
            modalidadeCodigo: a.ModalidadeCodigo, especialidadeConsultaCodigo: a.Especialidade, operador: operador);
        var atendimento = montado.Atendimento;

        var (inicio, fim) = (p.Data.ToDateTime(TimeOnly.MinValue), p.Data.AddDays(1).ToDateTime(TimeOnly.MinValue));
        // O horário do dia sem atendimento ganha este (o regime "guia no agendamento" já tem horário com atendimento).
        var horario = await db.Agendamentos
            .Where(x => x.PacienteId == p.PacienteId && x.DataHora >= inicio && x.DataHora < fim && x.AtendimentoId == null
                        && x.Status != StatusAgendamento.Cancelado && x.Status != StatusAgendamento.Faltou
                        && x.ModalidadePrevista == modalidade)
            .OrderBy(x => x.DataHora).FirstOrDefaultAsync(ct);
        atendimento.RealizadoEm = horario?.DataHora ?? p.Data.ToDateTime(TimeOnly.MinValue);
        if (horario is not null) horario.Atendimento = atendimento;

        // As evoluções do dia que não apontam para atendimento nenhum passam a apontar para este — a mesma
        // amarração do AgendaService.ConfirmarPresencaAsync, no mesmo commit em que o atendimento nasce.
        var evolucoes = await db.Evolucoes
            .Where(e => e.PacienteId == p.PacienteId && e.Data == p.Data && e.CanceladaEm == null && e.AtendimentoId == null
                        && (e.AgendamentoId == null || (horario != null && e.AgendamentoId == horario.Id)))
            .ToListAsync(ct);
        foreach (var e in evolucoes) e.Atendimento = atendimento;

        await repo.AdicionarAtendimentoAsync(atendimento, ct);
        await repo.SalvarAsync(ct);
        atendimento.Numero = $"{p.Data.Year}-{atendimento.Id:D6}";

        var tipo = LeitorLoteRegularizacaoGrd.TipoDaGuia(modalidade);
        var codigo = CodigoDaBaixa(atendimento.Codigos, tipo)
                     ?? throw new InvalidOperationException("A regra não gerou guia faturável deste tipo. Nada foi gravado.");
        await repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = operador,
            Acao = "AtendimentoRegularizadoPelaGrd",
            PacienteId = p.PacienteId,
            Detalhe = $"Atendimento {atendimento.Numero} de {p.Data:dd/MM/yyyy} ({CatalogoModalidades.Nome(a.ModalidadeCodigo)}) lançado pela GRD "
                      + $"({a.ConvenioNome}, guia {p.Numero}): cobrada sem atendimento; prova: {a.Prova}"
                      + (horario is null ? "" : $"; horário #{horario.Id} vinculado")
                      + (evolucoes.Count == 0 ? "" : $"; evolução {string.Join(", ", evolucoes.Select(e => "#" + e.Id))} vinculada")
                      + (a.DefineConvenio ? $"; convênio da ficha definido como {a.ConvenioNome}" : "") + "."
        }, ct);
        await repo.SalvarAsync(ct);

        await faturamento.DarBaixaAsync(codigo.Id, dataBaixa, p.Numero.Trim(), operador,
            $"Regularização da GRD ({a.ConvenioNome}): cobrada sem atendimento", ct);

        return (new ResultadoRegularizacaoGrd(p, true,
            $"Atendimento {atendimento.Numero} lançado ({Plural.Contar(montado.Atendimento.Codigos.Count(c => c.Status != StatusCodigo.NaoAplicavel), "guia", "guias")}) e guia de {codigo.Tipo} baixada com {p.Numero}.",
            atendimento.Numero, codigo.Id), atendimento);
    }
}
