// Dados FICTÍCIOS da prévia — nenhum paciente ou médico real.
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// "Nenhum horário sem desfecho" (dez/2026): horários vencidos ainda "Agendado" — para a conferência da
/// agenda mostrar os botões Remarcou e Cancelou…, e para o Repasses mostrar a trava (a primeira
/// profissional ganha um horário sem desfecho no começo do mês corrente). E um rastro de remarcação e um
/// cancelamento com quem cancelou, para a grade mostrar "Remarcado" e "Cancelado pelo paciente".
/// Roda depois do repasse médico (104). Sem Id fixo.
/// </summary>
public sealed class SementeDesfechoDosHorarios : ISemente
{
    public int Ordem => 120;

    public void Semear(ClinicaDbContext db)
    {
        var profissionais = db.Set<Profissional>().OrderBy(p => p.Id).Take(2).ToList();
        var pacientes = db.Set<Paciente>().OrderBy(p => p.Id).Take(4).ToList();
        if (profissionais.Count < 2 || pacientes.Count < 4) return;
        var hoje = DateTime.Today;
        var inicioMes = new DateTime(hoje.Year, hoje.Month, 1);

        Agendamento Horario(Paciente p, Profissional prof, DateTime quando, StatusAgendamento status = StatusAgendamento.Agendado)
            => new()
            {
                PacienteId = p.Id, ProfissionalId = prof.Id, DataHora = quando, Status = status,
                ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, ModalidadeCodigo = "AcupunturaSimples",
                CriadoPor = "previa", CriadoEm = quando.AddDays(-7)
            };

        // A conferência da agenda (carência de 2 dias): três horários parados.
        db.AddRange(
            Horario(pacientes[0], profissionais[0], hoje.AddDays(-5).AddHours(9)),
            Horario(pacientes[1], profissionais[1], hoje.AddDays(-8).AddHours(14)),
            Horario(pacientes[2], profissionais[0], hoje.AddDays(-40).AddHours(10)));

        // A trava do repasse: um horário da primeira profissional sem desfecho no mês corrente (antes de hoje).
        if (hoje.Day > 1)
            db.Add(Horario(pacientes[3], profissionais[0], inicioMes.AddHours(11)));

        // A grade: o rastro de uma remarcação e um cancelamento com quem cancelou.
        var seguiu = Horario(pacientes[3], profissionais[1], hoje.AddDays(3).AddHours(15));
        db.Add(seguiu);
        db.SaveChanges();
        var rastro = Horario(pacientes[3], profissionais[1], hoje.AddDays(-3).AddHours(15), StatusAgendamento.Cancelado);
        rastro.RemarcadoParaId = seguiu.Id;
        rastro.Observacoes = $"Remarcado para {seguiu.DataHora:dd/MM/yyyy HH:mm}.";
        var cancelado = Horario(pacientes[1], profissionais[0], hoje.AddDays(-4).AddHours(16), StatusAgendamento.Cancelado);
        cancelado.CanceladoPor = QuemCancelou.Paciente;
        cancelado.MotivoCancelamento = "viagem a trabalho";
        db.AddRange(rastro, cancelado);
        db.SaveChanges();
    }
}
