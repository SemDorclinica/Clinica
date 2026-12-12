using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// Os avisos de VENCIDO na agenda (dez/2026) — dados FICTÍCIOS, os casos do roteiro da bateria de uso
/// (PR #25). Sobre os pacientes que a Agenda do dia e a Grade já semeiam:
/// <list type="bullet">
///   <item>Laura (14:00): guia prevista há 12 dias — VENCIDA (o prazo padrão é 10);</item>
///   <item>Iara (12:00): guia de 4 dias — pendente, ainda no prazo (continua "Guia pendente");</item>
///   <item>Wagner (15:00): a consulta do convênio vence em 3 dias ("Consulta vence em 3 dias");</item>
///   <item>Rosana (11:00): guia de 15 dias.</item>
/// </list>
/// São pacientes sem outra pendência nas sementes, para o selo mostrar exatamente o caso.
/// A consulta VENCIDA da Marta vem da semente da Agenda do dia.
/// </summary>
public sealed class SementeAvisosVencidos : ISemente
{
    public int Ordem => 97;

    public void Semear(ClinicaDbContext db)
    {
        var hoje = DateOnly.FromDateTime(DateTime.Today);

        void GuiaPendente(string nome, int diasDeAtraso)
        {
            var p = db.Set<Paciente>().FirstOrDefault(x => x.Nome == nome);
            if (p is null) return;
            var at = new Atendimento
            {
                PacienteId = p.Id, Data = hoje.AddDays(-diasDeAtraso - 1), Modalidade = ModalidadeAtendimento.AcupunturaSimples,
                RealizadoEm = hoje.AddDays(-diasDeAtraso - 1).ToDateTime(new TimeOnly(9, 40))
            };
            at.Codigos.Add(new CodigoFaturamento
            {
                Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Segundo, DataPrevistaFaturamento = hoje.AddDays(-diasDeAtraso),
                FormaObtencao = FormaObtencao.App, Status = StatusCodigo.Aberto, Descricao = "2º código da acupuntura (fictício)."
            });
            db.Add(at);
        }

        GuiaPendente("Laura Bittencourt Reis", 12);
        GuiaPendente("Iara Lacerda Fontes", 4);
        GuiaPendente("Rosana Vilela Quintas", 15);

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
