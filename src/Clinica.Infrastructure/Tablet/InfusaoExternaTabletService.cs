using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.Tablet;

public sealed partial class PostoTabletService
{
    public async Task<object> ContextoEnfermagemAsync(SessaoTablet s, int paciente, DateOnly data, CancellationToken ct)
    {
        var u = await Autorizar(s,ct,Permissao.RegistrarEvolucaoEnfermagem);
        await Paciente(paciente,ct);
        var sessoes = await repo.AgendamentosDoPacienteNoDiaAsync(paciente,data,ct);
        var ids = sessoes.Select(a => a.Id).ToArray();
        var fases = await db.EvolucoesEnfermagem.AsNoTracking()
            .Where(e => e.PacienteId == paciente && e.AgendamentoId != null
                && ids.Contains(e.AgendamentoId.Value) && e.FaseAtendimento != null && e.CanceladaEm == null)
            .Select(e => new { e.AgendamentoId, e.FaseAtendimento, e.Hora })
            .ToListAsync(ct);
        var medicos = await new PrescricaoInternaService(repo,conferencia).MedicosParaValidacaoAsync(ct);
        // R5-D8/R6-D3/R8-D10 (dez/2026): a lista de sessões dizia "Responsável não informado" porque a leitura
        // do dia não traz a navegação do profissional. O nome vem por id, numa consulta só.
        var profissionais = sessoes.Where(a => a.ProfissionalId != null).Select(a => a.ProfissionalId!.Value).Distinct().ToArray();
        var nomes = await db.Profissionais.AsNoTracking().Where(p => profissionais.Contains(p.Id))
            .Select(p => new { p.Id, p.Nome }).ToDictionaryAsync(p => p.Id, p => p.Nome, ct);
        await Auditar(u,paciente,"TabletContextoEnfermagemConsultado",ct);await db.SaveChangesAsync(ct);
        return new { Sessoes = sessoes.Where(a=>a.Status is StatusAgendamento.Agendado or StatusAgendamento.Realizado)
                .Select(a=>new {a.Id,a.DataHora,a.ProfissionalId,Profissional=a.Profissional?.Nome ?? (a.ProfissionalId is int pid ? nomes.GetValueOrDefault(pid) : null),a.FimAtendimentoEm,
                    PermiteEvolucaoEnfermagem=EvolucaoEnfermagemService.PermiteEvolucao(a.ModalidadePrevista),
                    ChegadaHora=fases.FirstOrDefault(e=>e.AgendamentoId==a.Id&&e.FaseAtendimento=="Chegada")?.Hora,
                    AposAplicacaoHora=fases.FirstOrDefault(e=>e.AgendamentoId==a.Id&&e.FaseAtendimento=="AposAplicacao")?.Hora}),
            Medicos = medicos.Where(p=>p.Id!=u.ProfissionalId).Select(p=>new {p.Id,p.Nome}) };
    }

    public Task<ResultadoFichaTablet> RegistrarInfusaoExternaAsync(SessaoTablet s,int paciente,InfusaoExternaTablet p,CancellationToken ct)
        => Escrever(s,paciente,p.Idempotencia,p,"TabletInfusaoExterna",
            Permissao.ChecarPrescricao|Permissao.RegistrarEvolucaoEnfermagem,async u=> {
                if(p.Dados.PacienteId!=paciente)throw new RecursoClinicoIndisponivel();
                // R5-A3: a recusa do serviço já diz QUAL campo está errado (execução no futuro, prescrição, via…).
                var registro=await FraseDoServico(()=>new PrescricaoInternaService(repo,conferencia).RegistrarExecucaoExternaAsync(p.Dados,u.Id,ct));
                return new ResultadoFichaTablet(registro.Id);
            },ct);
}
