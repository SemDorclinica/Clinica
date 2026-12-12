using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>O parceiro (ou a parceira) de um casal: a ficha, a forma e a guia interna dele.</summary>
public sealed record ParceiroDoCasal(int PacienteId, bool Particular = false, string? InfertilidadeGuiaDe = null);

/// <summary>O casal gravado: os dois horários e os avisos (o dinheiro nunca muda sozinho).</summary>
public sealed record ResultadoDoCasal(Agendamento Titular, Agendamento Parceiro, IReadOnlyList<string> Avisos);

/// <summary>
/// O ATENDIMENTO DE CASAL (dez/2026, desenho do casal v2.3, fatia 1): marcar, lançar, acrescentar, juntar e
/// desfazer. Cada ato grava os dois horários e a trilha (um evento por ficha) num SaveChanges/transação só.
/// As regras puras moram em <see cref="CasalNaAgenda"/>; o dinheiro do casal, no
/// <see cref="ReceitaDoParticularService"/> (a entrada única nasce na titular, pelo lançamento de sempre).
/// O "só um" (fatia 2): trocar a titular, só um compareceu, cancelar e remarcar um só — as peças moram em
/// <see cref="CasalSeparacao"/>, que a agenda e o estorno também usam.
/// </summary>
public sealed class CasalService
{
    private readonly IClinicaRepositorio _repo;
    private readonly AgendaService _agenda;

    public CasalService(IClinicaRepositorio repo, AgendaService agenda)
    {
        _repo = repo;
        _agenda = agenda;
    }

    /// <summary>
    /// Marca o casal: dois horários, mesmo profissional, mesma hora, mesmo <c>CasalId</c>. A primeira pessoa é a
    /// titular. Tudo ou nada: se o horário do parceiro for recusado, o da titular também não fica.
    /// </summary>
    public async Task<ResultadoDoCasal> MarcarAsync(
        int titularPacienteId, DateTime dataHora, string especialidadeConsultaCodigo, ParceiroDoCasal parceiro,
        int? profissionalId, string? operador, bool particular = false, string? infertilidadeGuiaDe = null,
        string? observacoes = null, int? salaId = null, int? duracaoMinutos = null, bool encaixe = false,
        CancellationToken ct = default)
    {
        Conferir(titularPacienteId, parceiro, ModalidadeAtendimento.Consulta, especialidadeConsultaCodigo);
        return await _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var casal = CasalNaAgenda.NovoId();
            var titular = await _agenda.AgendarAsync(titularPacienteId, dataHora, ModalidadeAtendimento.Consulta, observacoes,
                ct: ct, especialidadeConsultaCodigo: especialidadeConsultaCodigo, profissionalId: profissionalId,
                salaId: salaId, duracaoMinutos: duracaoMinutos, encaixe: encaixe, operador: operador,
                particular: particular, infertilidadeGuiaDe: infertilidadeGuiaDe, casalId: casal, casalTitular: true);
            var doParceiro = await MarcarParceiroAsync(titular, parceiro, operador, ct);
            await AuditarAsync("CasalFormado", titular, doParceiro, operador, "marcado em casal", ct);
            await _repo.SalvarAsync(ct);
            return new ResultadoDoCasal(titular, doParceiro, []);
        }, ct);
    }

    /// <summary>
    /// O casal que chega SEM MARCAR (o "Lançar" do balcão): marca os dois agora, como encaixe com chegada, e lança
    /// a titular primeiro — é nela que a entrada única nasce.
    /// </summary>
    public async Task<ResultadoDoCasal> LancarAsync(
        int titularPacienteId, string especialidadeConsultaCodigo, ParceiroDoCasal parceiro, int? profissionalId,
        string? operador, bool particular = false, string? infertilidadeGuiaDe = null, int? salaId = null,
        DateTime? agora = null, CancellationToken ct = default)
    {
        Conferir(titularPacienteId, parceiro, ModalidadeAtendimento.Consulta, especialidadeConsultaCodigo);
        var quando = agora ?? DateTime.Now;
        return await _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var marcado = await MarcarAsync(titularPacienteId, quando, especialidadeConsultaCodigo, parceiro, profissionalId,
                operador, particular, infertilidadeGuiaDe, salaId: salaId, encaixe: true, ct: ct);
            var avisos = new List<string>();
            var (titular, lancTitular) = await _agenda.LancarNoHorarioAsync(marcado.Titular.Id, null, ct, operador: operador);
            avisos.AddRange(lancTitular.Avisos);
            var (doParceiro, lancParceiro) = await _agenda.LancarNoHorarioAsync(marcado.Parceiro.Id, null, ct, operador: operador);
            avisos.AddRange(lancParceiro.Avisos);
            return new ResultadoDoCasal(titular, doParceiro, avisos);
        }, ct);
    }

    /// <summary>
    /// "Acrescentar parceiro(a)": o horário que já existe vira o da titular e o do parceiro nasce ao lado. Se a
    /// titular já foi atendida, o parceiro é lançado agora, SEM entrada nova (o caixa não muda); se o total do casal
    /// for outro (casal misto), o aviso diz a diferença — quem ajusta é o Financeiro.
    /// </summary>
    public async Task<ResultadoDoCasal> AcrescentarParceiroAsync(
        int agendamentoId, ParceiroDoCasal parceiro, string? operador, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException("Agendamento não encontrado.");
        if (ag.CasalId is not null) throw new InvalidOperationException(CasalNaAgenda.RecusaJaEmCasal);
        if (ag.Status is StatusAgendamento.Cancelado or StatusAgendamento.Faltou or StatusAgendamento.Substituido)
            throw new InvalidOperationException("Este horário não está mais marcado — reabra-o antes de acrescentar o casal.");
        Conferir(ag.PacienteId, parceiro, ag.ModalidadePrevista, ag.EspecialidadeConsultaCodigo);

        return await _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
                ?? throw new InvalidOperationException("Agendamento não encontrado.");
            ag.CasalId = CasalNaAgenda.NovoId();
            ag.CasalTitular = true;
            await _repo.SalvarAsync(ct);

            var doParceiro = await MarcarParceiroAsync(ag, parceiro, operador, ct);
            await AuditarAsync("CasalFormado", ag, doParceiro, operador, "parceiro acrescentado", ct);
            await _repo.SalvarAsync(ct);

            var avisos = new List<string>();
            if (ag.Status == StatusAgendamento.Realizado)
            {
                var (lancado, resultado) = await _agenda.LancarNoHorarioAsync(doParceiro.Id, null, ct, operador: operador);
                doParceiro = lancado;
                avisos.AddRange(resultado.Avisos);
                if (await AvisoDeDiferencaAsync(ag, doParceiro, ct) is { } aviso) avisos.Add(aviso);
            }
            return new ResultadoDoCasal(ag, doParceiro, avisos);
        }, ct);
    }

    /// <summary>
    /// "Juntar ao casal": o parceiro já tem um horário solto do MESMO profissional no MESMO dia (encaixe do tablet,
    /// "+" da Grade). A titular é quem já tem entrada; sem entrada, o primeiro. Recusa quando os dois já pagaram.
    /// </summary>
    public async Task<ResultadoDoCasal> JuntarAsync(
        int agendamentoTitularId, int agendamentoParceiroId, string? operador, CancellationToken ct = default)
    {
        return await _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var a = await _repo.ObterAgendamentoAsync(agendamentoTitularId, ct)
                ?? throw new InvalidOperationException("Agendamento não encontrado.");
            var b = await _repo.ObterAgendamentoAsync(agendamentoParceiroId, ct)
                ?? throw new InvalidOperationException("Agendamento não encontrado.");
            if (a.CasalId is not null || b.CasalId is not null) throw new InvalidOperationException(CasalNaAgenda.RecusaJaEmCasal);
            if (a.PacienteId == b.PacienteId) throw new InvalidOperationException(CasalNaAgenda.RecusaMesmaFicha);
            if (a.ProfissionalId != b.ProfissionalId || a.DataHora.Date != b.DataHora.Date)
                throw new InvalidOperationException("Só se juntam horários do mesmo profissional, no mesmo dia.");
            if (!a.OcupaAgenda || !b.OcupaAgenda)
                throw new InvalidOperationException("Os dois horários precisam estar marcados (não cancelados nem com falta).");
            if (!CasalNaAgenda.AceitaCasal(a.ModalidadePrevista == ModalidadeAtendimento.Consulta, a.EspecialidadeConsultaCodigo))
                throw new InvalidOperationException(CasalNaAgenda.RecusaTipo);

            var pagoA = await CasalSeparacao.PagoAsync(_repo, a, ct);
            var pagoB = await CasalSeparacao.PagoAsync(_repo, b, ct);
            if (pagoA > 0m && pagoB > 0m)
                throw new InvalidOperationException(CasalNaAgenda.RecusaJuntarComDuasEntradas(b.Paciente?.Nome, pagoB));
            var (titular, parceiro) = pagoB > 0m ? (b, a) : (a, b);

            var casal = CasalNaAgenda.NovoId();
            titular.CasalId = casal; titular.CasalTitular = true;
            parceiro.CasalId = casal; parceiro.CasalTitular = false;
            if (parceiro.AtendimentoId is { } doParceiro && titular.AtendimentoId is { } daTitular
                && ReceitaDoParticularService.EhParticular(titular.Paciente, titular.Particular)
                && await _repo.ObterAtendimentoAsync(doParceiro, ct) is { } atParceiro)
                atParceiro.CasalTitularAtendimentoId = daTitular;

            await AuditarAsync("CasalFormado", titular, parceiro, operador, "horários juntados", ct);
            await _repo.SalvarAsync(ct);

            var avisos = new List<string>();
            if (await AvisoDeDiferencaAsync(titular, parceiro, ct) is { } aviso) avisos.Add(aviso);
            return new ResultadoDoCasal(titular, parceiro, avisos);
        }, ct);
    }

    /// <summary>
    /// Desfaz o casal: os dois horários voltam a ser individuais (nada é cancelado, nada de dinheiro muda). É a saída
    /// das travas da fatia 1 ("faça pelos dois ou desfaça o casal antes"). Se o parceiro já foi atendido pelo
    /// particular, ele volta à lista de sessões sem dinheiro da Conciliação — o aviso diz isso.
    /// </summary>
    public async Task<IReadOnlyList<string>> DesfazerAsync(int agendamentoId, string? operador, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException("Agendamento não encontrado.");
        if (ag.CasalId is null) throw new InvalidOperationException("Este horário não é de casal.");
        var avisos = await CasalSeparacao.DesfazerAsync(_repo, await CasalSeparacao.DoisAsync(_repo, ag, ct), operador, "casal desfeito", ct);
        await _repo.SalvarAsync(ct);
        return avisos;
    }

    /// <summary>
    /// Troca a titular (§3.7): a entrada e o pagamento da marcação passam ao parceiro, o valor não muda. Recusada se a
    /// entrada já entrou num repasse fechado.
    /// </summary>
    public async Task TrocarTitularAsync(int agendamentoId, string? operador, CancellationToken ct = default)
    {
        await _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
                ?? throw new InvalidOperationException("Agendamento não encontrado.");
            var dois = await CasalSeparacao.DoisAsync(_repo, ag, ct);
            if (dois.Count < 2) throw new InvalidOperationException("Este horário não é de casal.");
            var titular = dois.First(a => a.CasalTitular == true);
            await CasalSeparacao.TrocarTitularAsync(_repo, titular, dois.First(a => a.Id != titular.Id), operador, ct);
            await _repo.SalvarAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// "Só um compareceu" (§3.7): quem faltou ganha a falta e sai do casal; se era a titular, a entrada passa antes
    /// ao outro. O dinheiro não muda de valor. Trilha: <c>CasalSoUmCompareceu</c> (+ a troca e o desfazer).
    /// </summary>
    public async Task<IReadOnlyList<string>> SoUmCompareceuAsync(int faltouAgendamentoId, string? operador, CancellationToken ct = default)
        => await SairUmAsync(faltouAgendamentoId, StatusAgendamento.Faltou, "CasalSoUmCompareceu", "só um compareceu", null, operador, ct);

    /// <summary>Cancelar só um (§3.7): o mesmo caminho do "só um compareceu", com o horário dele cancelado.</summary>
    public async Task<IReadOnlyList<string>> CancelarSoUmAsync(int agendamentoId, string? motivo, string? operador, CancellationToken ct = default)
        => await SairUmAsync(agendamentoId, StatusAgendamento.Cancelado, "CasalDesfeito", "cancelado só um", motivo, operador, ct);

    /// <summary>
    /// Remarcar só um (§3.7): troca a titular se preciso, desfaz o casal e remarca aquele horário sozinho — com as
    /// regras de sempre do <see cref="AgendaService.RemarcarAsync"/>, na mesma transação.
    /// </summary>
    public async Task<(Agendamento Movido, IReadOnlyList<string> Avisos)> RemarcarSoUmAsync(int agendamentoId, DateTime dataHora,
        string? operador, CancellationToken ct = default, int? profissionalId = null, int? salaId = null, int? duracaoMinutos = null)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException("Agendamento não encontrado.");
        var avisos = new List<string>();
        var movido = await _agenda.RemarcarAsync(ag.Id, dataHora, ag.Observacoes, operador: operador, ct: ct,
            profissionalId: profissionalId ?? ag.ProfissionalId, salaId: salaId ?? ag.SalaId,
            duracaoMinutos: duracaoMinutos ?? ag.DuracaoMinutos, encaixe: ag.Encaixe, avisosGuia: avisos, soEsteDoCasal: true);
        return (movido, avisos);
    }

    private async Task<IReadOnlyList<string>> SairUmAsync(int agendamentoId, StatusAgendamento status, string acao, string oQue,
        string? motivo, string? operador, CancellationToken ct)
    {
        return await _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
                ?? throw new InvalidOperationException("Agendamento não encontrado.");
            if (ag.Status == StatusAgendamento.Realizado)
                throw new InvalidOperationException(
                    $"{CasalNaAgenda.PrimeiroNome(ag.Paciente?.Nome)} já foi atendido(a): para desfazer, estorne o atendimento.");
            var dois = await CasalSeparacao.DoisAsync(_repo, ag, ct);
            var outro = dois.FirstOrDefault(a => a.Id != ag.Id) ?? throw new InvalidOperationException("Este horário não é de casal.");
            var titularAntes = dois.First(a => a.CasalTitular == true);
            if (acao == "CasalSoUmCompareceu")
                await CasalSeparacao.AuditarAsync(_repo, acao, titularAntes, dois.First(a => a.Id != titularAntes.Id), operador,
                    $"{CasalNaAgenda.PrimeiroNome(ag.Paciente?.Nome)} faltou", ct);
            var (fica, avisos) = await CasalSeparacao.SepararAsync(_repo, ag, operador, oQue, ct);
            await _repo.SalvarAsync(ct);
            // O status pelo caminho de sempre (chegada limpa, fila, lembretes): agora ele é um horário individual.
            var doStatus = status == StatusAgendamento.Faltou ? await _agenda.MarcarFaltaAsync(ag.Id, operador, ct)
                : string.IsNullOrWhiteSpace(motivo) ? await _agenda.CancelarAsync(ag.Id, operador, ct)
                : await _agenda.CancelarComMotivoAsync(ag.Id, motivo, operador, ct);
            avisos = [.. avisos, .. doStatus];
            return (IReadOnlyList<string>)[.. avisos, CasalNaAgenda.SoUmFicou(fica.Paciente?.Nome, ag.Paciente?.Nome)];
        }, ct);
    }

    // ==================== leituras da janela do horário ====================

    /// <summary>Os dois horários do casal deste horário (titular primeiro); vazio fora de casal.</summary>
    public async Task<IReadOnlyList<Agendamento>> DoCasalAsync(int agendamentoId, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct);
        return ag?.CasalId is { } casal ? await _repo.AgendamentosDoCasalAsync(casal, ct) : [];
    }

    /// <summary>
    /// O que cada um paga no casal e separado (R19-D3), para a pergunta do "Remarcar só um". Nulo fora de casal ou
    /// quando nenhum dos dois paga pelo particular.
    /// </summary>
    public async Task<string?> ValoresAoSepararAsync(int agendamentoId, CancellationToken ct = default)
    {
        var doCasal = await DoCasalAsync(agendamentoId, ct);
        if (doCasal.FirstOrDefault(a => a.Id == agendamentoId) is not { } sai
            || doCasal.FirstOrDefault(a => a.Id != agendamentoId) is not { } fica) return null;
        return CasalNaTela.ValoresAoSeparar(sai.Paciente?.Nome, fica.Paciente?.Nome, sai.CasalTitular == true,
            await CasalSeparacao.PrecoIndividualAsync(_repo, sai, ct), await CasalSeparacao.PrecoIndividualAsync(_repo, fica, ct));
    }

    /// <summary>
    /// "Juntar ao casal": os horários soltos do MESMO profissional, no MESMO dia, de OUTRA ficha, ainda marcados —
    /// os que o <see cref="JuntarAsync"/> aceitaria.
    /// </summary>
    public async Task<IReadOnlyList<Agendamento>> CandidatosParaJuntarAsync(int agendamentoId, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct);
        if (ag is null || ag.CasalId is not null || ag.ProfissionalId is not { } profissional) return [];
        var dia = ag.DataHora.Date;
        return (await _repo.AgendamentosNoPeriodoParaLeituraAsync(dia, dia.AddDays(1), ct))
            .Where(o => o.Id != ag.Id && o.ProfissionalId == profissional && o.PacienteId != ag.PacienteId
                        && o.CasalId is null && o.OcupaAgenda && o.DataHora.Date == dia)
            .OrderBy(o => Math.Abs((o.DataHora - ag.DataHora).TotalMinutes))
            .ToList();
    }

    /// <summary>
    /// R19-D4 (homologação R2): depois de remarcar a Ana para 17/12 11:00, onde a Dra. já atende o Beto sozinho, a
    /// agenda ficava com dois individuais às 11:00 sem dizer nada. Este é o horário solto da MESMA hora, do MESMO
    /// profissional, de um tipo que aceita casal — o que o Remarcar oferece "Juntar ao casal". Nulo quando não há.
    /// </summary>
    public async Task<Agendamento?> ParaJuntarNoMesmoHorarioAsync(int agendamentoId, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct);
        if (ag is null || !AceitaCasal(ag)) return null;
        return (await CandidatosParaJuntarAsync(agendamentoId, ct)).FirstOrDefault(o => o.DataHora == ag.DataHora && AceitaCasal(o));

        static bool AceitaCasal(Agendamento a)
            => CasalNaAgenda.AceitaCasal(a.ModalidadePrevista == ModalidadeAtendimento.Consulta, a.EspecialidadeConsultaCodigo);
    }

    // ==================== peças ====================

    private static void Conferir(int titularPacienteId, ParceiroDoCasal parceiro, ModalidadeAtendimento modalidade, string? especialidade)
    {
        if (parceiro.PacienteId <= 0) throw new InvalidOperationException(CasalNaAgenda.RecusaSemParceiro);
        if (parceiro.PacienteId == titularPacienteId) throw new InvalidOperationException(CasalNaAgenda.RecusaMesmaFicha);
        if (!CasalNaAgenda.AceitaCasal(modalidade == ModalidadeAtendimento.Consulta, especialidade))
            throw new InvalidOperationException(CasalNaAgenda.RecusaTipo);
    }

    /// <summary>O horário do parceiro: o mesmo da titular (hora, profissional, sala, duração, tipo); a forma e a guia, dele.</summary>
    private Task<Agendamento> MarcarParceiroAsync(Agendamento titular, ParceiroDoCasal parceiro, string? operador, CancellationToken ct)
        => _agenda.AgendarAsync(parceiro.PacienteId, titular.DataHora, titular.ModalidadePrevista, null,
            ct: ct, modalidadeCodigo: titular.ModalidadeCodigo, especialidadeConsultaCodigo: titular.EspecialidadeConsultaCodigo,
            profissionalId: titular.ProfissionalId, salaId: titular.SalaId, duracaoMinutos: titular.DuracaoMinutos,
            encaixe: titular.Encaixe, operador: operador, particular: parceiro.Particular,
            infertilidadeGuiaDe: parceiro.InfertilidadeGuiaDe, casalId: titular.CasalId, casalTitular: false);

    private Task<string?> AvisoDeDiferencaAsync(Agendamento titular, Agendamento parceiro, CancellationToken ct)
        => CasalSeparacao.AvisoDeDiferencaAsync(_repo, titular, parceiro, ct);

    private Task AuditarAsync(string acao, Agendamento titular, Agendamento parceiro, string? operador, string oQue, CancellationToken ct)
        => CasalSeparacao.AuditarAsync(_repo, acao, titular, parceiro, operador, oQue, ct);
}
