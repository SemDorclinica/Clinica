// Dados FICTÍCIOS da prévia — nenhuma sala real da clínica.
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// A ocupação por sala da prévia (dez/2026). As sementes de agenda não informam sala, e sem sala a tela de
/// Indicadores não tem o que mostrar. Esta semente cria três salas fictícias (se não houver nenhuma) e
/// distribui os horários que não têm sala entre elas, em rodízio, para a tela ter números a conferir.
/// </summary>
public sealed class SementeOcupacaoDasSalas : ISemente
{
    public int Ordem => 96;

    public void Semear(ClinicaDbContext db)
    {
        var salas = db.Set<Sala>().OrderBy(s => s.Id).ToList();
        if (salas.Count == 0)
        {
            salas =
            [
                new Sala { Nome = "Sala 1", Capacidade = 1, Ordem = 1 },
                new Sala { Nome = "Sala 2", Capacidade = 1, Ordem = 2 },
                new Sala { Nome = "Sala de procedimentos", Capacidade = 2, Ordem = 3 }
            ];
            db.AddRange(salas);
            db.SaveChanges();
        }

        // Horário que cruza um bloqueio fica sem sala: no Postgres, a trava da agenda protegida confere
        // os bloqueios a cada alteração do agendamento, e a semente não pode reprovar nela.
        var bloqueios = db.Set<BloqueioAgenda>().Select(b => new { b.Inicio, b.Fim }).ToList();
        var semSala = db.Set<Agendamento>().Where(a => a.SalaId == null).OrderBy(a => a.Id).ToList()
            .Where(a => !bloqueios.Any(b => b.Inicio < a.DataHora.AddHours(3) && b.Fim > a.DataHora.AddHours(-1)))
            .ToList();
        for (var i = 0; i < semSala.Count; i++)
            semSala[i].SalaId = salas[i % salas.Count].Id;
        db.SaveChanges();
    }
}
