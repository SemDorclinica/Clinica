using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>Os números do mês e o que a conferência ainda aponta, para "Fechar o mês". Fluxo, nunca saldo.</summary>
public sealed record NumerosDoMes(
    DateOnly Mes, decimal Entrou, decimal Saiu, decimal ProduzidoNosConvenios, decimal TaxasDoCartao, decimal Glosas, decimal AReceber,
    int DepositosSemConfirmar, decimal ValorDosDepositos,
    int ConveniosEmAberto, decimal ValorDosConvenios,
    int SemCategoria,
    int ContasAPagarVencidas, decimal ValorAPagar);

/// <summary>
/// O LEITOR ÚNICO do dinheiro da Gestão (Contas a pagar/receber, dez/2026). As abas Hoje, Contas e Conferir e a projeção
/// de caixa (D258) perguntam aqui, e só aqui, o que está em aberto, o que entra e o que sai: três telas com três contas próprias dariam três
/// números. Só lê. Não calcula nada que outro serviço já calcule: o previsto é do <see cref="ContasService"/>, o depósito é
/// do <see cref="RecebiveisService"/>, o convênio é do <see cref="DemonstrativosService"/> (atendimento × tabela, nada de
/// guia) e as fixas por vir são da <see cref="ProjecaoDeCaixaService"/>. As regras são de <see cref="DinheiroDaClinica"/>,
/// puras. Leituras em FILA: é o mesmo DbContext.
/// </summary>
public sealed class ResumoDoDinheiro(IClinicaRepositorio repo, DemonstrativosService demonstrativos, ParametrosService parametros)
{
    /// <summary>Até onde as fixas por vir são lidas: o maior período da aba Hoje e o horizonte da projeção.</summary>
    public const int DiasDasFixas = 90;

    /// <summary>Tudo o que está em aberto, dos dois lados, sem corte de data.</summary>
    public async Task<DinheiroEmAberto> EmAbertoAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var previstas = await PrevistasAsync(hoje, ct);
        var saidas = previstas.Where(l => l.Tipo == TipoLancamento.Saida).Select(l => l.Id).ToList();
        IReadOnlySet<int> deRepasse = saidas.Count == 0 ? new HashSet<int>() : await repo.LancamentosDeRepasseAsync(saidas, ct);

        var mes = new DateOnly(hoje.Year, hoje.Month, 1);
        var primeiro = mes.AddMonths(1 - DinheiroDaClinica.MesesDeConvenio);
        var convenios = new List<(DateOnly, LinhaDoDemonstrativo)>();
        // De uma vez só: mês a mês seriam doze voltas de várias idas ao banco.
        foreach (var (m, linhas) in await demonstrativos.MesesAsync(primeiro, mes, ct))
            convenios.AddRange(linhas.Select(l => (m, l)));
        var glosas = await repo.GlosasDoConvenioAsync(primeiro, mes, ct);
        var prazos = await parametros.PrazosDePagamentoAsync(ct);

        var depositos = await new RecebiveisService(repo).EsperadosAsync(hoje.AddYears(3), ct);
        var fixas = (await ProjecaoDeCaixaService.FixasNaoGeradasAsync(repo, hoje, hoje.AddDays(DiasDasFixas - 1), ct))
            .Select(f => new FixaPorVir(f.Molde.Tipo, f.Molde.Descricao, f.Vencimento, f.Molde.Valor) { Periodicidade = f.Molde.PeriodicidadeTexto })
            .ToList();

        return new DinheiroEmAberto(hoje, DinheiroDaClinica.Montar(hoje, previstas, convenios, glosas, depositos, prazos, deRepasse), fixas);
    }

    /// <summary>As contas previstas, com e sem vencimento.</summary>
    private async Task<IReadOnlyList<LancamentoFinanceiro>> PrevistasAsync(DateOnly hoje, CancellationToken ct)
    {
        var comData = await repo.LancamentosComVencimentoAteAsync(hoje.AddYears(50), null, ct);
        var semData = await repo.PrevistosSemVencimentoAsync(ct);
        return [.. comData, .. semData];
    }

    /// <summary>
    /// O que UM convênio ainda deve de um mês, qualquer que seja o mês: a lista de cima e Convênios › A receber
    /// mostram doze. Nulo = nada em aberto.
    /// </summary>
    public async Task<ContaDaClinica?> ConvenioEmAbertoAsync(string convenioCodigo, DateOnly mes, DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var linhas = await demonstrativos.MesAsync(inicio, ct);
        var glosas = await repo.GlosasDoConvenioAsync(inicio, inicio, ct);
        return DinheiroDaClinica.Montar(hoje, [], linhas.Select(l => (inicio, l)).ToList(), glosas, [],
                new Dictionary<string, PrazoDePagamento>(), new HashSet<int>())
            .FirstOrDefault(c => c.Convenio is { } x && string.Equals(x.Codigo, convenioCodigo, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A aba Hoje: o dia, os próximos dias, quem deve e o que pede ação.</summary>
    public async Task<DinheiroDeHoje> HojeAsync(DateOnly hoje, int dias, CancellationToken ct = default)
    {
        var aberto = await EmAbertoAsync(hoje, ct);
        var doDia = await repo.LancamentosNoPeriodoAsync(hoje, hoje, ct: ct);
        var caiuHoje = await new RecebiveisService(repo).ConfirmadosAsync(hoje, hoje, ct);
        var anterior = new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(-1);
        var fechado = await repo.FechamentoVigenteDoMesAsync(anterior, ct) is not null;

        return new DinheiroDeHoje(aberto,
            DinheiroDaClinica.Fluxo(aberto, dias),
            DinheiroDaClinica.Movimento(aberto, doDia, caiuHoje),
            DinheiroDaClinica.PacientesQueDevem(aberto),
            aberto.Contas.Where(c => c.Grupo == GrupoDaConta.Convenios && !c.PagouAMenos && c.Atrasada(hoje)).ToList(),
            aberto.Contas.Where(c => c.Grupo == GrupoDaConta.Cartao && c.Atrasada(hoje)).ToList(),
            DinheiroDaClinica.PedeVoce(aberto, fechado ? null : anterior));
    }

    /// <summary>Os números de um mês e as pendências dele, para a aba Conferir.</summary>
    public async Task<NumerosDoMes> DoMesAsync(DateOnly mes, DateOnly hoje, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        var lancamentos = await repo.LancamentosNoPeriodoAsync(inicio, fim, ct: ct);
        var realizados = lancamentos.Where(l => l.Status == StatusLancamento.Realizado).ToList();
        var entradas = realizados.Where(l => l.Tipo == TipoLancamento.Entrada).ToList();
        // O previsto do mês que não aconteceu. O do convênio vem logo abaixo, pelo mês de atendimento.
        var previstos = lancamentos.Where(l => l.Status == StatusLancamento.Previsto).ToList();
        var aReceber = previstos.Where(l => l.Tipo == TipoLancamento.Entrada && !DinheiroDaClinica.EhDeConvenio(l)).Sum(l => l.Valor);
        var aPagar = previstos.Where(l => l.EstaVencido(hoje) && l.Tipo == TipoLancamento.Saida).ToList();

        var linhas = await demonstrativos.MesAsync(inicio, ct);
        var glosas = await repo.GlosasDoConvenioAsync(inicio, inicio, ct);
        // A conta lançada para o convênio entra pela MESMA regra da lista de Contas: some atrás dos atendimentos do mês dela e,
        // sem atendimento naquele mês, vale por si. Fora daqui, o "ainda falta receber" ficaria menor que a lista.
        var lancadas = (await PrevistasAsync(hoje, ct))
            .Where(l => DinheiroDaClinica.EhDeConvenio(l) && l.Data >= inicio && l.Data <= fim).ToList();
        var convenios = DinheiroDaClinica.Montar(hoje, lancadas, linhas.Select(l => (inicio, l)).ToList(), glosas, [],
            new Dictionary<string, PrazoDePagamento>(), new HashSet<int>());

        var depositos = (await new RecebiveisService(repo).EsperadosAsync(fim, ct))
            .Where(d => d.Previsao >= inicio && d.Previsao <= hoje).ToList();

        return new NumerosDoMes(inicio,
            entradas.Sum(l => l.Valor), realizados.Where(l => l.Tipo == TipoLancamento.Saida).Sum(l => l.Valor),
            linhas.Sum(l => l.Previsto), entradas.Sum(l => l.ValorTaxa ?? 0m), glosas.Sum(g => g.Valor),
            aReceber + convenios.Sum(c => c.Falta),
            depositos.Count, depositos.Sum(d => d.Liquido),
            convenios.Count, convenios.Sum(c => c.Falta),
            realizados.Count(l => l.CategoriaFinanceiraId is null),
            aPagar.Count, aPagar.Sum(l => l.Valor));
    }
}
