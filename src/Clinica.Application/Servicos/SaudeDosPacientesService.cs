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
///   código não aplicável ou não conformidade não foi faturado e fica de fora;
/// - particular: o que entrou no balcão ligado ao atendimento (lançamento que ENTROU). A baixa de guia nunca
///   entra aqui: a Gestão não espera guia.
/// Sem preço, a sessão fica "a apurar" e a média a deixa de fora.
/// </summary>
public sealed class SaudeDosPacientesService(IClinicaRepositorio repo, PrecoConvenioService precos)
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

        var valorConvenio = await ValorDaTabelaAsync(idsDeAtendimento, inicioLeitura, fimLeitura, ct);

        // Particular: o que entrou ligado ao atendimento. Só para quem não tem preço de tabela.
        var particularesSemTabela = realizados
            .Select(a => (Id: a.AtendimentoId ?? a.AtendimentoSubstitutoId, a))
            .Where(x => x.Id is not null && !valorConvenio.ContainsKey(x.Id.Value) && SessaoParticular.Eh(x.a))
            .Select(x => x.Id!.Value)
            .Distinct()
            .ToList();
        var valorBalcao = particularesSemTabela.Count == 0
            ? new Dictionary<int, decimal>()
            : (await repo.LancamentosDosAtendimentosAsync(particularesSemTabela, ct))
                .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null)
                .GroupBy(l => l.AtendimentoId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));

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

        return SaudeDosPacientesNaTela.Montar(hoje, diasDeCorte, mes, sessoes, comHorarioMarcado);
    }

    /// <summary>Soma o preço de tabela de cada código faturado de atendimento convênio. Uma ida ao banco por tabela e por códigos.</summary>
    private async Task<Dictionary<int, decimal>> ValorDaTabelaAsync(
        IReadOnlyList<int> idsDeAtendimento, DateOnly inicio, DateOnly fim, CancellationToken ct)
    {
        var valores = new Dictionary<int, decimal>();
        if (idsDeAtendimento.Count == 0) return valores;

        var ids = idsDeAtendimento.ToHashSet();
        var codigos = (await repo.CodigosNoPeriodoAsync(inicio, fim, ct))
            .Where(c => ids.Contains(c.AtendimentoId) && c.Atendimento?.EstornadoEm is null
                        && c.Status is not (StatusCodigo.NaoAplicavel or StatusCodigo.NaoConformidade))
            .ToList();
        if (codigos.Count == 0) return valores;

        var tabela = (await precos.CatalogoAsync(somenteAtivos: true, ct)).Where(p => p.Ativo).ToList();
        foreach (var c in codigos)
        {
            var paciente = c.Atendimento?.Paciente;
            if (paciente is null) continue;
            var preco = PrecoConvenioService.Escolher(
                tabela, paciente.ConvenioCodigo ?? paciente.Convenio.ToString(), c.Tipo, c.Atendimento!.Data, c.Especialidade);
            if (preco is null || preco.Valor <= 0m) continue;
            valores[c.AtendimentoId] = valores.GetValueOrDefault(c.AtendimentoId) + preco.Valor;
        }
        return valores;
    }
}
