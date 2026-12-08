using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// Os avisos de VENCIDO na agenda (dez/2026) — dados FICTÍCIOS. Sobre os pacientes que a Agenda do
/// dia e a Grade já semeiam: o Ivo deve uma guia prevista há 23 dias (vencida: o prazo padrão é 10),
/// a Nádia uma de 4 dias (pendente, ainda no prazo — continua o selo "Guia pendente") e a Rosana, da
/// Grade, uma de 15 dias. As consultas da Marta (vencida) e do Felipe (vence em 2 dias) vêm da
/// semente da Agenda do dia.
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

        GuiaPendente("Ivo Sampaio Bastos", 23);
        GuiaPendente("Nádia Fontes Ramos", 4);
        GuiaPendente("Rosana Vilela Quintas", 15);
        db.SaveChanges();
    }
}
