// Dados FICTÍCIOS da prévia — nenhuma pessoa real.
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// O ATENDIMENTO DE CASAL (dez/2026, desenho do casal v2.3, fatia 1): um casal de infertilidade HOJE às 15:00 com a
/// Dra. Helena — dois horários, mesmo <c>CasalId</c>, a titular particular e o parceiro particular. É o caso que a
/// bateria de uso da secretária procura na agenda, e o que faz o <c>TelasBlazorAbremTests</c> abrir as telas com um
/// casal no dia. Pacientes PRÓPRIOS desta semente.
/// </summary>
public sealed class SementeCasalNaAgenda : ISemente
{
    public int Ordem => 105;

    public void Semear(ClinicaDbContext db)
    {
        var hoje = DateTime.Today;
        var helena = db.Set<Profissional>().First(p => p.NomeCurto == "Dra. Helena");

        var talita = new Paciente
        {
            Nome = "Talita dos Santos Prado", Telefone = "(21) 98222-0001", Sexo = Sexo.Feminino,
            DataNascimento = new DateOnly(1991, 3, 8), ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        var marcos = new Paciente
        {
            Nome = "Marcos Prado Lima", Telefone = "(21) 98222-0002", Sexo = Sexo.Masculino,
            DataNascimento = new DateOnly(1989, 11, 21), ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        db.AddRange(talita, marcos);
        db.SaveChanges();

        var casal = CasalNaAgenda.NovoId();
        Agendamento Horario(Paciente p, bool titular) => new()
        {
            PacienteId = p.Id, ProfissionalId = helena.Id, DataHora = hoje.AddHours(15), DuracaoMinutos = 40,
            ModalidadePrevista = ModalidadeAtendimento.Consulta, ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta),
            EspecialidadeConsultaCodigo = "Infertilidade", InfertilidadeGuiaDe = nameof(Especialidade.Ginecologia),
            Status = StatusAgendamento.Agendado, CasalId = casal, CasalTitular = titular,
            CriadoPor = "recepcao", CriadoEm = hoje.AddDays(-2).AddHours(11)
        };
        db.AddRange(Horario(talita, titular: true), Horario(marcos, titular: false));
        db.SaveChanges();
    }
}
