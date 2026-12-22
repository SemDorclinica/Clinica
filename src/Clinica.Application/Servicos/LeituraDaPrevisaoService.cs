using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A leitura ÚNICA da previsão de recebimento por mês e origem (dez/2026): a Visão geral (o mês de hoje e as próximas
/// semanas) e a aba Previsão de recebimento usam esta, com a mesma janela, e por isso dão o mesmo número. A conta é do
/// <see cref="RegraDaPrevisao"/>, puro. Só leitura: contas e depósitos vêm dos serviços donos.
/// As duas metades (dinheiro e atendimentos de convênio) são separadas para a tela ler cada uma no seu escopo, juntas.
/// </summary>
public sealed class LeituraDaPrevisaoService(IClinicaRepositorio repo, PrevisaoDeRecebimentoService convenios)
{
    /// <summary>A previsão inteira, em fila no mesmo repositório (quem tem escopos paralelos lê as metades).</summary>
    public async Task<PrevisaoPorOrigem> LerAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var dinheiro = await DinheiroAsync(hoje, ct);
        var atendimentos = await AtendimentosAsync(hoje, ct);
        return RegraDaPrevisao.Montar(hoje, dinheiro, atendimentos);
    }

    public async Task<DinheiroDaPrevisao> DinheiroAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = RegraDaPrevisao.InicioDaJanela(hoje);
        var ate = RegraDaPrevisao.FimDaJanela(hoje);

        var daJanela = await repo.LancamentosNoPeriodoAsync(inicio, ate, ct: ct);
        // O que venceu antes da janela e continua aberto: atrasado antigo ainda é atrasado.
        var antigos = await new ContasService(repo).EmAbertoAsync(inicio.AddDays(-1), null, ct);
        var recebiveis = new RecebiveisService(repo);
        var depositados = await recebiveis.ConfirmadosAsync(inicio, RegraDaPrevisao.UltimoDia(hoje), ct);
        var aDepositar = await recebiveis.EsperadosAsync(ate, ct);
        var fixas = await ProjecaoDeCaixaService.FixasNaoGeradasAsync(repo, hoje, ate, ct);

        // O prazo mais longo lê atendimento de até 400 dias atrás (EntradaDoMes.JanelaDosAtendimentos).
        var glosas = await repo.GlosasDoConvenioAsync(RegraDaPrevisao.PrimeiroDia(hoje).AddMonths(-14), hoje, ct);

        return new DinheiroDaPrevisao(
            daJanela.Concat(antigos).DistinctBy(l => l.Id).ToList(), depositados, aDepositar, fixas) { Glosas = glosas };
    }

    public Task<IReadOnlyList<AtendimentoNaPrevisao>> AtendimentosAsync(DateOnly hoje, CancellationToken ct = default)
        => convenios.AtendimentosDaEntradaAsync(hoje, RegraDaPrevisao.InicioDaJanela(hoje), ct);
}
