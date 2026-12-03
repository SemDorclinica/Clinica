// Dados FICTÍCIOS da prévia — nenhuma pessoa real.
using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// O que a aba "Exceções da agenda" da Auditoria precisa: horários do MÊS CORRENTE que saíram do padrão
/// (chegou e foi cancelado, chegou e virou falta, realizado sem chegada, desfecho trocado dias depois) e
/// a trilha que diz quem assinou cada ato — com o detalhe começando pela data e hora do horário, como o
/// <c>AgendaService</c> grava. Sem Id fixo: tudo se acha pelo que a base gravou.
/// </summary>
public sealed class SementeExcecoesDaAgenda : ISemente
{
    public int Ordem => 106;

    public void Semear(ClinicaDbContext db)
    {
        // ⚠️ PACIENTES PRÓPRIOS, nunca os que as outras sementes criaram: horário novo num paciente que já
        // existe muda o que as OUTRAS telas dizem dele (a primeira versão tirou uma paciente da carteira de
        // relacionamento, e o teste de paridade daquela tela reprovou no CI).
        var novos = new[] { "Exceção Um (fictício)", "Exceção Dois (fictícia)", "Exceção Três (fictício)", "Exceção Quatro (fictícia)" }
            .Select(nome => new Paciente { Nome = nome, Convenio = Convenio.UnimedPadrao, Sexo = Sexo.Feminino }).ToList();
        db.AddRange(novos);
        db.SaveChanges();
        var pacientes = novos.Select(p => p.Id).ToList();
        var profissional = db.Set<Profissional>().OrderBy(p => p.Id).Select(p => (int?)p.Id).FirstOrDefault();

        var agora = DateTime.Now;
        var inicioMes = new DateTime(agora.Year, agora.Month, 1);
        var hoje = agora.Date;
        var n = 0;

        void Caso(int diasAtras, int hora, StatusAgendamento status, bool chegou, bool iniciou, params (string Acao, string Quem, int DiasDepois)[] atos)
        {
            var quando = hoje.AddDays(-diasAtras).AddHours(hora);
            // No começo do mês não há dia anterior DENTRO do mês: o caso vai para hoje cedo, para a aba nunca abrir vazia.
            if (quando < inicioMes) quando = inicioMes.AddHours(7).AddMinutes(10 * n);
            var paciente = pacientes[n++ % pacientes.Count];
            db.Add(new Agendamento
            {
                PacienteId = paciente, ProfissionalId = profissional, DataHora = quando,
                ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
                ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples),
                Status = status, DuracaoMinutos = 50,
                ChegadaEm = chegou ? quando.AddMinutes(-6) : null,
                InicioAtendimentoEm = iniciou ? quando.AddMinutes(4) : null
            });
            var chave = quando.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            foreach (var (acao, quem, diasDepois) in atos)
                db.Add(new EventoAuditoria
                {
                    Acao = acao, Operador = quem, PacienteId = paciente,
                    DataHora = quando.AddDays(diasDepois).AddHours(1),
                    Detalhe = $"{chave} — registro fictício da prévia"
                });
        }

        const string cancelado = ExcecoesDaAgendaService.AcaoCancelado, falta = ExcecoesDaAgendaService.AcaoFalta,
            presenca = ExcecoesDaAgendaService.AcaoPresenca;
        Caso(1, 9, StatusAgendamento.Cancelado, true, false, (cancelado, "recepcao.ana", 0));
        Caso(2, 10, StatusAgendamento.Cancelado, true, false, (cancelado, "recepcao.ana", 0));
        Caso(3, 11, StatusAgendamento.Faltou, true, false, (falta, "recepcao.bia", 0));
        Caso(4, 14, StatusAgendamento.Cancelado, true, false, (cancelado, "recepcao.ana", 0));
        Caso(2, 15, StatusAgendamento.Realizado, false, true, (presenca, "dra.exemplo", 0));
        Caso(5, 16, StatusAgendamento.Realizado, false, false, (presenca, "recepcao.bia", 0));
        Caso(6, 8, StatusAgendamento.Faltou, false, false, (presenca, "recepcao.bia", 0), (falta, "gerencia", 3));
        Caso(8, 9, StatusAgendamento.Cancelado, true, false, (presenca, "recepcao.ana", 0), (cancelado, "recepcao.ana", 2));
        db.SaveChanges();
    }
}
