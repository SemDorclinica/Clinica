using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.Tablet;

public sealed partial class PostoTabletService
{
    public async Task<object> PendenciasAsync(SessaoTablet s,int pagina,CancellationToken ct)
    {
        var u=await Autorizar(s,ct);
        if(pagina is <0 or >10000)throw ErroFormularioTablet.Criar("Página inválida.");
        var inicio=acesso.Hoje.AddDays(-90).ToDateTime(TimeOnly.MinValue);
        var fim=acesso.Hoje.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var sessoes=await db.Agendamentos.AsNoTracking()
            .Where(a=>PoliticaAtendimentoTablet.PodeAtender(u)&&a.ProfissionalId==u.ProfissionalId&&a.DataHora>=inicio&&a.DataHora<fim
                &&(a.Status==StatusAgendamento.Agendado||a.Status==StatusAgendamento.Realizado&&a.FimAtendimentoEm==null))
            .OrderBy(a=>a.DataHora).ThenBy(a=>a.Id).Skip(pagina*50).Take(51)
            .Select(a=>new {a.Id,a.PacienteId,Paciente=a.Paciente!.Nome,a.DataHora,
                EvolucaoSalva=db.Evolucoes.Any(e=>e.AgendamentoId==a.Id&&e.CanceladaEm==null),a.InicioAtendimentoEm}).ToListAsync(ct);
        var podePrescrever=u.Pode(Permissao.Prescrever);
        var documentos=await db.DocumentosClinicos.AsNoTracking()
            // A MESMA leitura da aba "Para assinar" da central de Documentos (Clinica.Domain.Regras.DocumentosParaAssinar).
            .Where(d=>podePrescrever&&u.ProfissionalId!=null).Where(Clinica.Domain.Regras.DocumentosParaAssinar.Do(u.ProfissionalId??0))
            .OrderBy(d=>d.Id).Skip(pagina*50).Take(51)
            // D264: o posto só ESCREVE este campo na tela, e por isso vai o nome do papel em português. Nas outras leituras o
            // tipo é a chave que o portal compara (clinico.js, modelos-documento.js) e continua sendo o nome do enum.
            .Select(d=>new {d.Id,d.PacienteId,Paciente=d.Paciente!.Nome,d.Data,d.Numero,Tipo=TipoDocumentoInfo.Rotular(d.Tipo)}).ToListAsync(ct);
        // R1-D16: o rascunho de infusão de quem prescreve é lembrado aqui, mas mora na Fila de infusões
        // (uma porta por pergunta): as pendências levam só a CONTAGEM e o botão para a fila.
        var rascunhosInfusao=podePrescrever&&u.ProfissionalId!=null?await db.PrescricoesInternas.AsNoTracking()
            .CountAsync(p=>p.ProfissionalId==u.ProfissionalId&&p.CanceladaEm==null
                &&!p.OrigemEnfermagem&&p.Situacao==SituacaoPrescricao.Rascunho,ct):0;
        // A cobrança a conferir pela recepção (dez/2026, o dono: "Guias não é baseamento para nada"): só a
        // sessão concluída que não vai ao convênio e não tem pacote nem recebimento. A guia sem baixa saiu
        // daqui; o campo GuiasSemBaixa fica, sempre 0, porque o portal já publicado ainda o lê (contrato).
        var recepcao=await db.Agendamentos.AsNoTracking()
            .Where(a=>PoliticaAtendimentoTablet.PodeAtender(u)&&a.ProfissionalId==u.ProfissionalId&&a.DataHora>=inicio&&a.DataHora<fim
                &&a.FimAtendimentoEm!=null&&a.Atendimento!=null&&a.Atendimento.EstornadoEm==null
                &&!a.Atendimento.Codigos.Any(c=>c.Status!=StatusCodigo.NaoAplicavel)
                &&!db.ConsumosPacote.Any(c=>c.AtendimentoId==a.AtendimentoId&&c.CanceladoEm==null)
                &&!db.Lancamentos.Any(l=>l.AtendimentoId==a.AtendimentoId&&l.Tipo==TipoLancamento.Entrada&&l.Status!=StatusLancamento.Cancelado))
            .OrderBy(a=>a.DataHora).ThenBy(a=>a.Id).Skip(pagina*50).Take(51)
            .Select(a=>new {a.Id,a.PacienteId,Paciente=a.Paciente!.Nome,a.DataHora,Numero=a.Atendimento!.Numero,
                GuiasSemBaixa=0}).ToListAsync(ct);
        // A evolução pendente (dez/2026): a MESMA lista do aviso do Meu dia, aditiva (os apps em campo não a leem).
        var evolucoesPendentes=PoliticaAtendimentoTablet.PodeAtender(u)?await acesso.EvolucoesPendentesAsync(u,ct):new EvolucoesPendentesTablet(0,[]);
        return new {Pagina=pagina,Desde=DateOnly.FromDateTime(inicio),Ate=acesso.Hoje,EvolucoesPendentes=evolucoesPendentes,
            Mais=sessoes.Count>50||documentos.Count>50||recepcao.Count>50,
            MaisDocumentos=documentos.Count>50,RascunhosInfusao=rascunhosInfusao,
            Sessoes=sessoes.Take(50),Documentos=documentos.Take(50),Recepcao=recepcao.Take(50)};
    }
}
