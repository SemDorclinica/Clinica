using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Lê o que a tela Saúde dos pacientes precisa e entrega a conta a <see cref="SaudeDosPacientesNaTela"/>.
/// Só LÊ. O valor de cada atendimento segue a mesma regra do repasse, que já está em produção:
/// - convênio: o preço da TABELA do convênio na data do atendimento, por código (<see cref="PrecoConvenioService.Escolher"/>);
///   código não aplicável fica de fora; a NÃO CONFORMIDADE conta (é problema da guia) e é avisada à parte;
/// - particular: o que entrou no balcão ligado ao atendimento (lançamento que ENTROU). A baixa de guia nunca
///   entra aqui: a Gestão não espera guia.
/// Sem preço, a sessão fica "a apurar" e a média a deixa de fora.
/// </summary>
public sealed class SaudeDosPacientesService(IClinicaRepositorio repo, ValorDoAtendimentoService valores)
{
    public async Task<SaudeDosPacientesDoPeriodo> CalcularAsync(
        DateOnly hoje, int diasDeCorte, DateOnly mes, CancellationToken ct = default)
    {
        var inicioDoMes = new DateOnly(mes.Year, mes.Month, 1);
        var fimDoMes = inicioDoMes.AddMonths(1).AddDays(-1);
        var inicioLeitura = hoje.AddMonths(-SaudeDosPacientesNaTela.MesesDeHistorico);
        if (inicioDoMes < inicioLeitura) inicioLeitura = inicioDoMes;
        var fimLeitura = hoje.AddDays(90);
        if (fimDoMes > fimLeitura) fimLeitura = fimDoMes;

        var agenda = await repo.AgendamentosNoPeriodoParaLeituraAsync(
            inicioLeitura.ToDateTime(TimeOnly.MinValue), fimLeitura.ToDateTime(TimeOnly.MaxValue), ct);

        var realizados = agenda
            .Where(a => a.Status == StatusAgendamento.Realizado)
            .ToList();
        var comHorarioMarcado = agenda
            .Where(a => a.Status == StatusAgendamento.Agendado && DateOnly.FromDateTime(a.DataHora) > hoje)
            .Select(a => a.PacienteId)
            .ToHashSet();

        var idsDeAtendimento = realizados
            .Select(a => a.AtendimentoId ?? a.AtendimentoSubstitutoId)
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var tabelaDoPeriodo = await valores.TabelaDoPeriodoAsync(idsDeAtendimento, inicioLeitura, fimLeitura, ct);
        var valorConvenio = tabelaDoPeriodo.Valores;

        // Particular: o que entrou no balcão. Só para quem não tem preço de tabela.
        // Só o PARTICULAR: convênio sem preço de tabela fica a apurar, e a baixa da guia nunca vira valor.
        var particularesSemTabela = realizados
            .Where(a => SessaoParticular.Eh(a))
            .Select(a => a.AtendimentoId ?? a.AtendimentoSubstitutoId)
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Where(id => !valorConvenio.ContainsKey(id))
            .Distinct()
            .ToList();
        var valorBalcao = await valores.BalcaoAsync(particularesSemTabela, ct);

        var sessoes = realizados
            .Select(a =>
            {
                var id = a.AtendimentoId ?? a.AtendimentoSubstitutoId;
                decimal? valor = null;
                if (id is { } k)
                {
                    if (valorConvenio.TryGetValue(k, out var tabela)) valor = tabela;
                    else if (valorBalcao.TryGetValue(k, out var balcao) && balcao > 0m) valor = balcao;
                }
                return new SessaoParaSaude(a.PacienteId, a.Paciente?.Nome ?? "(sem ficha)", DateOnly.FromDateTime(a.DataHora), valor);
            })
            .ToList();

        // O mesmo recorte do ticket do mês (sessão do mês até hoje): quantos atendimentos têm guia em não conformidade.
        var ateHoje = fimDoMes < hoje ? fimDoMes : hoje;
        var comNaoConformidade = realizados
            .Where(a => DateOnly.FromDateTime(a.DataHora) is var dia && dia >= inicioDoMes && dia <= ateHoje)
            .Select(a => a.AtendimentoId ?? a.AtendimentoSubstitutoId)
            .Where(id => id is { } k && tabelaDoPeriodo.ComGuiaEmNaoConformidade.Contains(k))
            .Distinct()
            .Count();

        return SaudeDosPacientesNaTela.Montar(hoje, diasDeCorte, mes, sessoes, comHorarioMarcado)
            with { AtendimentosComGuiaEmNaoConformidadeNoMes = comNaoConformidade };
    }
}
