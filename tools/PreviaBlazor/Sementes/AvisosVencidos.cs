using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// Os avisos de VENCIDO na agenda (dez/2026) — dados FICTÍCIOS, os casos do roteiro da bateria de uso
/// (PR #25). Sobre os pacientes que a Agenda do dia e a Grade já semeiam:
/// <list type="bullet">
///   <item>Laura (14:00): a consulta do convênio venceu há 12 dias — VENCIDA;</item>
///   <item>Wagner (15:00): a consulta do convênio vence em 3 dias ("Consulta vence em 3 dias").</item>
/// </list>
/// São pacientes sem outra pendência nas sementes, para o selo mostrar exatamente o caso.
/// A consulta VENCIDA da Marta vem da semente da Agenda do dia. A guia não acende aviso nenhum
/// desde 21/12/2026 (o dono: "Guia não é baseamento para nada").
/// </summary>
public sealed class SementeAvisosVencidos : ISemente
{
    public int Ordem => 97;

    public void Semear(ClinicaDbContext db)
    {
        var hoje = DateOnly.FromDateTime(DateTime.Today);

        // A consulta do convênio da Laura venceu há 12 dias (validade de 22): neon cheio.
        if (db.Set<Paciente>().FirstOrDefault(x => x.Nome == "Laura Bittencourt Reis") is { } laura)
            db.Add(new Consulta
            {
                PacienteId = laura.Id, Convenio = laura.Convenio, ValidadeDias = 22,
                DataEmissao = hoje.AddDays(-12 - 22), DataVencimento = hoje.AddDays(-12)
            });

        // A consulta do convênio do Wagner vence em 3 dias (validade de 22): "vence em breve".
        if (db.Set<Paciente>().FirstOrDefault(x => x.Nome == "Wagner Nogueira Lopes") is { } wagner)
        {
            db.Add(new Consulta
            {
                PacienteId = wagner.Id, Convenio = wagner.Convenio, ValidadeDias = 22,
                DataEmissao = hoje.AddDays(3 - 22), DataVencimento = hoje.AddDays(3)
            });
            // O horário de HOJE do Wagner vem da semana da recepção (RecepcaoBalcao), que é de segunda a sexta:
            // no sábado e no domingo ele não tinha horário hoje, o selo não aparecia e o teste da tela
            // (AvisosVencidosNaTelaTests) reprovava o fim de semana inteiro. Só no dia sem horário dele.
            var inicio = hoje.ToDateTime(TimeOnly.MinValue);
            var fim = inicio.AddDays(1);
            if (!db.Set<Agendamento>().Any(a => a.PacienteId == wagner.Id && a.DataHora >= inicio && a.DataHora < fim)
                && db.Set<Profissional>().FirstOrDefault(p => p.NomeCurto == "Dra. Helena") is { } helena)
                db.Add(new Agendamento
                {
                    PacienteId = wagner.Id, ProfissionalId = helena.Id, DataHora = inicio.AddHours(15), DuracaoMinutos = 50,
                    ModalidadePrevista = ModalidadeAtendimento.BsvComAcupuntura,
                    ModalidadeCodigo = ModalidadeAtendimento.BsvComAcupuntura.ToString(),
                    Status = StatusAgendamento.Agendado, CriadoPor = "Rayssa", CriadoEm = inicio.AddHours(8)
                });
        }
        db.SaveChanges();
    }
}
