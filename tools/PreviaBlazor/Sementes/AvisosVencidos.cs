using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// Os avisos de VENCIDO na agenda (dez/2026) — dados FICTÍCIOS, os casos do roteiro da bateria de uso
/// (PR #25). Sobre os pacientes que a Agenda do dia e a Grade já semeiam:
/// <list type="bullet">
///   <item>Ivo (14:30): guia prevista há 12 dias — VENCIDA (o prazo padrão é 10);</item>
///   <item>Nádia (15:00): guia de 4 dias (pendente, ainda no prazo — continua "Guia pendente") e a
///   consulta do convênio vencendo em 3 dias ("Consulta vence em 3 dias");</item>
///   <item>Rosana, da Grade: guia de 15 dias.</item>
/// </list>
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

        GuiaPendente("Ivo Sampaio Bastos", 12);
        GuiaPendente("Nádia Fontes Ramos", 4);
        GuiaPendente("Rosana Vilela Quintas", 15);

        // A consulta do convênio da Nádia vence em 3 dias (validade de 22): "vence em breve".
        if (db.Set<Paciente>().FirstOrDefault(x => x.Nome == "Nádia Fontes Ramos") is { } nadia)
            db.Add(new Consulta
            {
                PacienteId = nadia.Id, Convenio = nadia.Convenio, ValidadeDias = 22,
                DataEmissao = hoje.AddDays(3 - 22), DataVencimento = hoje.AddDays(3)
            });
        db.SaveChanges();
    }
}
