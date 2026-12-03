// Dados FICTÍCIOS da prévia — nenhuma pessoa real, nenhum valor de tabela real.
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// O que a aba "Demonstrativo do mês" da Produção precisa além das sessões que a semente de
/// Repasses já grava:
/// - PREÇO de tabela para as guias dessas sessões (acupuntura e eletro) em cada convênio dos
///   pacientes da prévia — MENOS a eletro de um deles, de propósito: é o selo "sem preço";
/// - a AGENDA que não virou sessão no mês corrente: cancelados, faltas, dois horários que já
///   passaram e continuam "Agendado" (sem desfecho) e os que ainda vão acontecer.
/// Sem Id fixo: tudo se acha pelo que a base gravou.
/// </summary>
public sealed class SementeDemonstrativoDoMes : ISemente
{
    public int Ordem => 105;

    public void Semear(ClinicaDbContext db)
    {
        var pacientes = db.Set<Paciente>().OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Convenio, p.ConvenioCodigo }).ToList();
        if (pacientes.Count == 0) return;

        var convenios = pacientes
            .Select(p => string.IsNullOrWhiteSpace(p.ConvenioCodigo) ? p.Convenio.ToString() : p.ConvenioCodigo!)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        var precos = db.Set<PrecoConvenio>().Where(p => p.Ativo).ToList();
        bool Tem(string convenio, TipoCodigo tipo) => precos.Any(p =>
            p.Tipo == tipo && string.Equals(p.ConvenioCodigo, convenio, StringComparison.OrdinalIgnoreCase)
            && p.VigenteDe == null && p.VigenteAte == null);

        for (var i = 0; i < convenios.Count; i++)
        {
            if (!Tem(convenios[i], TipoCodigo.Acupuntura))
                db.Add(new PrecoConvenio { ConvenioCodigo = convenios[i], Tipo = TipoCodigo.Acupuntura, Valor = 96m + 8m * i, CriadoPor = "Prévia" });
            // O último convênio fica SEM preço de eletro: a tela tem de contar a guia e dizer que ficou de fora.
            if (i < convenios.Count - 1 && !Tem(convenios[i], TipoCodigo.Eletroacupuntura))
                db.Add(new PrecoConvenio { ConvenioCodigo = convenios[i], Tipo = TipoCodigo.Eletroacupuntura, Valor = 54m + 4m * i, CriadoPor = "Prévia" });
        }

        // ⚠️ Os HORÁRIOS vão em pacientes PRÓPRIOS: horário novo (ainda mais futuro) num paciente das outras
        // sementes muda o que as outras telas dizem dele — a primeira versão tirou uma paciente da carteira
        // de relacionamento e reprovou o teste de paridade daquela tela no CI.
        var doDemonstrativo = pacientes.Take(4).Select((p, i) => new Paciente
        {
            Nome = $"Demonstrativo {i + 1} (fictício)", Convenio = p.Convenio, ConvenioCodigo = p.ConvenioCodigo, Sexo = Sexo.Feminino
        }).ToList();
        db.AddRange(doDemonstrativo);
        db.SaveChanges();

        var agora = DateTime.Now;
        var inicioMes = new DateTime(agora.Year, agora.Month, 1);
        var fimMes = inicioMes.AddMonths(1);
        var rnd = new Random(23);

        void Horario(DateTime quando, StatusAgendamento status)
        {
            if (quando < inicioMes || quando >= fimMes) return;
            db.Add(new Agendamento
            {
                PacienteId = doDemonstrativo[rnd.Next(doDemonstrativo.Count)].Id, DataHora = quando,
                ModalidadePrevista = ModalidadeAtendimento.AcupunturaComEletro,
                ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaComEletro),
                Status = status, DuracaoMinutos = 50
            });
        }

        var hoje = agora.Date;
        for (var i = 0; i < 7; i++) Horario(hoje.AddDays(-1 - i * 2).AddHours(9 + i), StatusAgendamento.Cancelado);
        for (var i = 0; i < 4; i++) Horario(hoje.AddDays(-2 - i * 3).AddHours(14 + i), StatusAgendamento.Faltou);
        // Sem desfecho: já passaram e ninguém disse o que houve.
        Horario(hoje.AddDays(-1).AddHours(16), StatusAgendamento.Agendado);
        Horario(hoje.AddDays(-3).AddHours(10), StatusAgendamento.Agendado);
        for (var i = 0; i < 9; i++) Horario(hoje.AddDays(1 + i).AddHours(8 + i), StatusAgendamento.Agendado);

        db.SaveChanges();
    }
}
