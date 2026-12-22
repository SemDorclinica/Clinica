using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// O "SÓ UM" do casal (dez/2026, desenho do casal v2.3, fatia 2): trocar a titular e desfazer o casal, as duas peças
/// que o cancelar, o remarcar, a falta, o estorno e o "Só um compareceu" de uma pessoa só usam. Mora aqui, fora do
/// <see cref="CasalService"/>, porque o <see cref="AgendaService"/> e o <see cref="EstornoAtendimentoService"/> também
/// a chamam, e o CasalService depende do AgendaService.
///
/// Nada aqui grava: quem chama decide o SaveChanges (o ato e a trilha no MESMO commit, regra 7 da conformidade).
/// O dinheiro nunca muda de VALOR: a troca de titular só muda para quem a entrada aponta.
/// </summary>
internal static class CasalSeparacao
{
    /// <summary>Os dois horários do casal deste horário, titular primeiro; vazio fora de casal.</summary>
    public static async Task<IReadOnlyList<Agendamento>> DoisAsync(IClinicaRepositorio repo, Agendamento ag, CancellationToken ct)
        => ag.CasalId is { } casal ? await repo.AgendamentosDoCasalAsync(casal, ct) : [];

    /// <summary>
    /// Troca a titular: a entrada única (do atendimento) e o pagamento da marcação (do horário) passam a apontar
    /// para o parceiro. Recusa quando a entrada já entrou num repasse fechado — o caminho é o estorno de sempre.
    /// </summary>
    public static async Task TrocarTitularAsync(IClinicaRepositorio repo, Agendamento titular, Agendamento parceiro,
        string? operador, CancellationToken ct)
    {
        if (titular.AtendimentoId is { } daTitular && await repo.AtendimentoNoRepasseFechadoAsync(daTitular, ct))
            throw new InvalidOperationException(CasalNaAgenda.RecusaTrocaComRepasseFechado(titular.Paciente?.Nome));

        var pacienteDaTitular = titular.Paciente ?? await repo.ObterPacienteAsync(titular.PacienteId, ct);
        var pacienteDoParceiro = parceiro.Paciente ?? await repo.ObterPacienteAsync(parceiro.PacienteId, ct);
        foreach (var entrada in await repo.EntradasParaTrocaDeTitularAsync(titular.Id, titular.AtendimentoId, ct))
        {
            // A entrada passa a ser DO PARCEIRO: é pela ficha (PacienteId) que Pagamentos e o recibo a acham.
            if (entrada.PacienteId == titular.PacienteId)
            {
                entrada.PacienteId = parceiro.PacienteId;
                if (pacienteDoParceiro is not null) entrada.Paciente = pacienteDoParceiro;
                entrada.Descricao = CasalNaAgenda.DescricaoAposTrocaDeTitular(entrada.Descricao, pacienteDaTitular?.Nome, pacienteDoParceiro?.Nome);
            }
            if (entrada.AgendamentoId == titular.Id)
            {
                entrada.AgendamentoId = parceiro.Id;
                // O parceiro já atendido não passa de novo pelo ConfirmarNucleoAsync: a entrada vai direto ao atendimento dele.
                if (entrada.AtendimentoId is null && parceiro.AtendimentoId is { } jaAtendido) entrada.AtendimentoId = jaAtendido;
            }
            if (titular.AtendimentoId is { } at && entrada.AtendimentoId == at)
            {
                // Sem atendimento do parceiro, a entrada vai para o HORÁRIO dele: o ConfirmarNucleoAsync a leva ao
                // atendimento quando ele nascer (o mesmo caminho do pagamento na marcação).
                entrada.AtendimentoId = parceiro.AtendimentoId;
                if (parceiro.AtendimentoId is null) entrada.AgendamentoId = parceiro.Id;
            }
        }

        titular.CasalTitular = false;
        parceiro.CasalTitular = true;
        // O atendimento do parceiro apontava para o da titular (é por ele que o "sem receita" o ignora): agora é o
        // contrário — enquanto o casal existir. Quem chama desfaz logo depois, quando a troca é para separar.
        if (parceiro.AtendimentoId is { } novo && await repo.ObterAtendimentoAsync(novo, ct) is { } atNovo)
        {
            atNovo.CasalTitularAtendimentoId = null;
            atNovo.CasalTitularAtendimento = null;
            if (titular.AtendimentoId is { } antigo && await repo.ObterAtendimentoAsync(antigo, ct) is { } atAntigo)
                atAntigo.CasalTitularAtendimentoId = novo;
        }
        await AuditarAsync(repo, "CasalTitularTrocada", parceiro, titular, operador,
            $"a entrada passou de {CasalNaAgenda.PrimeiroNome(titular.Paciente?.Nome)} para {CasalNaAgenda.PrimeiroNome(parceiro.Paciente?.Nome)}", ct);
    }

    /// <summary>
    /// Desfaz o casal: os horários voltam a ser individuais (nada cancelado, nenhum dinheiro muda).
    /// <paramref name="avisarSemEntrada"/>: no "Desfazer" da janela, quem já foi atendido sem entrada própria
    /// ganha o aviso; no "só um" quem sai não foi atendido (falta, cancelado) ou é estornado em seguida.
    /// </summary>
    public static async Task<IReadOnlyList<string>> DesfazerAsync(IClinicaRepositorio repo, IReadOnlyList<Agendamento> dois,
        string? operador, string oQue, CancellationToken ct, bool avisarSemEntrada = true)
    {
        if (dois.Count == 0) return [];
        var titular = dois.FirstOrDefault(a => a.CasalTitular == true) ?? dois[0];
        var parceiro = dois.FirstOrDefault(a => a.Id != titular.Id) ?? dois[0];
        var avisos = new List<string>();
        foreach (var a in dois)
        {
            if (a.AtendimentoId is { } at && await repo.ObterAtendimentoAsync(at, ct) is { CasalTitularAtendimentoId: not null } atendimento)
            {
                atendimento.CasalTitularAtendimentoId = null;
                atendimento.CasalTitularAtendimento = null;
                if (avisarSemEntrada && atendimento.RealizadoEm is not null && atendimento.EstornadoEm is null)
                    avisos.Add($"{CasalNaAgenda.PrimeiroNome(a.Paciente?.Nome)} já foi atendido(a) e fica sem entrada própria: "
                               + "se for o caso, cobre pelo botão “Receber” da Agenda do dia, na data da sessão.");
            }
            a.CasalId = null;
            a.CasalTitular = null;
        }
        await AuditarAsync(repo, "CasalDesfeito", titular, parceiro, operador, oQue, ct);
        return avisos;
    }

    /// <summary>
    /// Separa UMA pessoa do casal (o "só um"): se ela é a titular, a titularidade passa ao outro antes; depois o
    /// casal se desfaz. Devolve quem fica (com a entrada) e os avisos.
    /// </summary>
    public static async Task<(Agendamento Fica, IReadOnlyList<string> Avisos)> SepararAsync(IClinicaRepositorio repo,
        Agendamento sai, string? operador, string oQue, CancellationToken ct)
    {
        var dois = await DoisAsync(repo, sai, ct);
        var fica = dois.FirstOrDefault(a => a.Id != sai.Id)
                   ?? throw new InvalidOperationException("Este horário não é de casal.");
        var eSai = dois.First(a => a.Id == sai.Id);
        if (eSai.CasalTitular == true) await TrocarTitularAsync(repo, eSai, fica, operador, ct);
        var avisos = await DesfazerAsync(repo, dois, operador, oQue, ct, avisarSemEntrada: false);
        return (fica, avisos);
    }

    /// <summary>Um evento por FICHA, com o mesmo detalhe: o filtro da trilha por paciente acha o ato pelas duas.</summary>
    public static async Task AuditarAsync(IClinicaRepositorio repo, string acao, Agendamento titular, Agendamento parceiro,
        string? operador, string oQue, CancellationToken ct)
    {
        var nomeTitular = titular.Paciente?.Nome ?? (await repo.ObterPacienteAsync(titular.PacienteId, ct))?.Nome;
        var nomeParceiro = parceiro.Paciente?.Nome ?? (await repo.ObterPacienteAsync(parceiro.PacienteId, ct))?.Nome;
        var detalhe = $"Casal {CasalNaAgenda.Rotulo(nomeTitular, nomeParceiro)} — {oQue}; "
                      + $"horários #{titular.Id} (titular) e #{parceiro.Id}, {titular.DataHora:dd/MM/yyyy HH:mm}";
        // Um evento por horário (R29-A1): cada um dos dois "Abrir o horário" mostra o que aconteceu ao casal.
        foreach (var ag in new[] { titular, parceiro }.DistinctBy(a => a.PacienteId))
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
                Acao = acao,
                Detalhe = detalhe,
                PacienteId = ag.PacienteId,
                AgendamentoId = AgendaService.DoHorario(ag)
            }, ct);
    }

    /// <summary>O que já entrou no caixa por este horário (o pagamento da marcação, ou a entrada do atendimento).</summary>
    public static async Task<decimal> PagoAsync(IClinicaRepositorio repo, Agendamento ag, CancellationToken ct)
    {
        var doHorario = (await repo.EntradasDoHorarioAsync(ag.Id, ct)).Sum(l => l.Valor);
        if (doHorario > 0m || ag.AtendimentoId is not { } at) return doHorario;
        return (await repo.LancamentosDosAtendimentosAsync([at], ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status != StatusLancamento.Cancelado)
            .Sum(l => l.Valor);
    }

    /// <summary>
    /// Quando a titular já pagou e o casal passa a custar outro valor (casal misto, ou a forma de um que mudou): a
    /// frase da diferença. O dinheiro nunca muda sozinho (§3.7).
    /// </summary>
    public static async Task<string?> AvisoDeDiferencaAsync(IClinicaRepositorio repo, Agendamento titular, Agendamento parceiro, CancellationToken ct)
    {
        var pago = await PagoAsync(repo, titular, ct);
        if (pago <= 0m) return null;
        var dia = DateOnly.FromDateTime(titular.DataHora);
        var precos = new PrecoParticularService(repo);
        async Task<decimal?> PrecoAsync(Agendamento a)
        {
            if (!ReceitaDoParticularService.EhParticular(a.Paciente ?? await repo.ObterPacienteAsync(a.PacienteId, ct), a.Particular))
                return null;
            var p = await precos.ProporAsync(a.ModalidadeCodigo, a.ModalidadePrevista, a.EspecialidadeConsultaCodigo, dia, ct, a.ProfissionalId);
            return p.Houve ? p.Valor : null;
        }
        var deTitular = await PrecoAsync(titular);
        if (deTitular is null) return null; // sem tabela, não há o que comparar
        return CasalNaAgenda.AvisoDeDiferenca(CasalNaAgenda.ValorDoCasal(deTitular, await PrecoAsync(parceiro)), pago);
    }

    /// <summary>
    /// O preço da consulta INDIVIDUAL deste horário pela tabela do particular, no dia dele. Nulo quando ele vai pelo
    /// plano ou a tabela não tem preço (R19-D3: o "Remarcar só um" diz quanto cada um passa a pagar).
    /// </summary>
    public static async Task<decimal?> PrecoIndividualAsync(IClinicaRepositorio repo, Agendamento a, CancellationToken ct)
    {
        if (!ReceitaDoParticularService.EhParticular(a.Paciente ?? await repo.ObterPacienteAsync(a.PacienteId, ct), a.Particular))
            return null;
        var p = await new PrecoParticularService(repo).ProporAsync(a.ModalidadeCodigo, a.ModalidadePrevista,
            a.EspecialidadeConsultaCodigo, DateOnly.FromDateTime(a.DataHora), ct, a.ProfissionalId);
        return p.Houve ? p.Valor : null;
    }

    /// <summary>O casal de uma entrada: ela está no horário (ou no atendimento) da titular de um casal ainda formado.</summary>
    public static async Task<(Agendamento Titular, Agendamento Parceiro)?> CasalDaEntradaAsync(IClinicaRepositorio repo,
        LancamentoFinanceiro l, CancellationToken ct)
    {
        var horario = l.AgendamentoId is { } ag ? await repo.ObterAgendamentoAsync(ag, ct)
            : l.AtendimentoId is { } at ? await repo.AgendamentoDoAtendimentoAsync(at, ct) : null;
        if (horario?.CasalId is null || horario.CasalTitular != true) return null;
        var parceiro = (await DoisAsync(repo, horario, ct)).FirstOrDefault(a => a.Id != horario.Id);
        return parceiro is null ? null : (horario, parceiro);
    }

    /// <summary>
    /// As partes do recibo do casal (§3.9): a de cada um pela cobrança dele (metade do preço do tipo); quando a tabela
    /// não fecha com o que foi pago, metade e metade (o centavo ímpar na titular). Parte zero (quem vai pelo plano) sai.
    /// Nulo fora de casal.
    /// </summary>
    public static async Task<IReadOnlyList<(int PacienteId, string Nome, decimal Valor)>?> PartesDoReciboAsync(
        IClinicaRepositorio repo, LancamentoFinanceiro l, CancellationToken ct)
    {
        if (await CasalDaEntradaAsync(repo, l, ct) is not var (titular, parceiro)) return null;
        var precos = new PrecoParticularService(repo);
        var dia = DateOnly.FromDateTime(titular.DataHora);
        async Task<decimal?> PrecoAsync(Agendamento a)
        {
            if (!ReceitaDoParticularService.EhParticular(a.Paciente ?? await repo.ObterPacienteAsync(a.PacienteId, ct), a.Particular))
                return null;
            var p = await precos.ProporAsync(a.ModalidadeCodigo, a.ModalidadePrevista, a.EspecialidadeConsultaCodigo, dia, ct, a.ProfissionalId);
            return p.Houve ? p.Valor : null;
        }
        var daTitular = CasalNaAgenda.ParteDaTitular(await PrecoAsync(titular));
        var doParceiro = CasalNaAgenda.ParteDoParceiro(await PrecoAsync(parceiro));
        if (daTitular + doParceiro != l.Valor)
        {
            doParceiro = Math.Floor(l.Valor * 100m / 2m) / 100m;
            daTitular = l.Valor - doParceiro;
        }
        var nomeT = titular.Paciente?.Nome ?? (await repo.ObterPacienteAsync(titular.PacienteId, ct))?.Nome ?? "";
        var nomeP = parceiro.Paciente?.Nome ?? (await repo.ObterPacienteAsync(parceiro.PacienteId, ct))?.Nome ?? "";
        return new[] { (titular.PacienteId, nomeT, daTitular), (parceiro.PacienteId, nomeP, doParceiro) }
            .Where(p => p.Item3 > 0m).ToList();
    }
}
