// Dados FICTÍCIOS da prévia — nenhuma pessoa real.
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// O ATENDIMENTO DE CASAL (dez/2026, desenho do casal v2.3, fatia 1): um casal de infertilidade HOJE às 15:00 com a
/// Dra. Helena — dois horários, mesmo <c>CasalId</c>, a titular particular e o parceiro particular. É o caso que a
/// bateria de uso da secretária procura na agenda, e o que faz o <c>TelasBlazorAbremTests</c> abrir as telas com um
/// casal no dia. Cecília e Rafael Brandão ficam SEM horário: são o casal que a secretária marca ou lança do zero
/// (o roteiro do PR da fatia 1b). Fatia 2: Luana e Diego Couto, um casal JÁ ATENDIDO hoje às 09:00, com a entrada
/// única de R$ 700,00 na titular — é nele que a secretária estorna "o casal inteiro" ou "só Luana" e emite o
/// "Recibo de cada um". Pacientes PRÓPRIOS desta semente.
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
        // Um casal SEM horário: é o que a secretária marca (ou lança, chegando sem marcar) do zero na prévia.
        var cecilia = new Paciente
        {
            Nome = "Cecília Moura Brandão", Telefone = "(21) 98734-2205", Sexo = Sexo.Feminino,
            DataNascimento = new DateOnly(1992, 5, 14), ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        var rafael = new Paciente
        {
            Nome = "Rafael Teles Brandão", Telefone = "(21) 99162-4480", Sexo = Sexo.Masculino,
            DataNascimento = new DateOnly(1990, 9, 2), ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        db.AddRange(talita, marcos, cecilia, rafael);
        db.SaveChanges();

        // O preço do particular da consulta de infertilidade (R$ 700,00, o do PEDIDO.md): é o que o quadro do total do
        // casal mostra ao marcar (350,00 + 350,00).
        if (!db.Set<PrecoParticular>().Any(p => p.EspecialidadeCodigo == "Infertilidade"))
        {
            db.Add(new PrecoParticular
            {
                ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta), EspecialidadeCodigo = "Infertilidade",
                Valor = 700m, VigenteDe = DateOnly.FromDateTime(hoje).AddMonths(-6)
            });
            db.SaveChanges();
        }

        var casal = CasalNaAgenda.NovoId();
        Agendamento Horario(Paciente p, bool titular) => new()
        {
            PacienteId = p.Id, ProfissionalId = helena.Id, DataHora = hoje.AddHours(15), DuracaoMinutos = 40,
            ModalidadePrevista = ModalidadeAtendimento.Consulta, ModalidadeCodigo = nameof(ModalidadeAtendimento.Consulta),
            EspecialidadeConsultaCodigo = "Infertilidade", InfertilidadeGuiaDe = nameof(Especialidade.Ginecologia),
            Status = StatusAgendamento.Agendado, CasalId = casal, CasalTitular = titular,
            CriadoPor = "Recepção", CriadoEm = hoje.AddDays(-2).AddHours(11)
        };
        db.AddRange(Horario(talita, titular: true), Horario(marcos, titular: false));
        db.SaveChanges();

        // Fatia 2: o casal JÁ ATENDIDO hoje cedo, lançado pelo caminho de sempre (a entrada única nasce na titular).
        var luana = new Paciente
        {
            Nome = "Luana Ferraz Couto", Telefone = "(21) 98410-3307", Sexo = Sexo.Feminino,
            DataNascimento = new DateOnly(1993, 1, 27), ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        var diego = new Paciente
        {
            Nome = "Diego Couto Ramos", Telefone = "(21) 99573-1182", Sexo = Sexo.Masculino,
            DataNascimento = new DateOnly(1988, 7, 9), ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        db.AddRange(luana, diego);
        db.SaveChanges();
        var atendido = CasalNaAgenda.NovoId();
        Agendamento Cedo(Paciente p, bool titular)
        {
            var h = Horario(p, titular);
            h.DataHora = hoje.AddHours(9);
            h.CasalId = atendido;
            return h;
        }
        var (deLuana, deDiego) = (Cedo(luana, true), Cedo(diego, false));
        db.AddRange(deLuana, deDiego);
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var repo = new ClinicaRepositorio(db);
        var agenda = new AgendaService(repo, new AtendimentoService(repo));
        agenda.ConfirmarPresencaAsync(deLuana.Id, default, "Dra. Helena").GetAwaiter().GetResult();
        agenda.ConfirmarPresencaAsync(deDiego.Id, default, "Dra. Helena").GetAwaiter().GetResult();
        db.ChangeTracker.Clear();

    }
}
