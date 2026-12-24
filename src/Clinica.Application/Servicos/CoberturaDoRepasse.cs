using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Quem já pagou o quê no Repasse do mês (D94, passos 2 a 4, dez/2026), lido das apurações VIVAS.
///
/// Três perguntas, numa conta só, para o Repasse do mês e o Apurar darem a mesma resposta:
/// <list type="bullet">
/// <item>o código ou o pagamento já está num item vivo de OUTRA apuração? (então não entra de novo);</item>
/// <item>em que mês entra o pagamento que chegou depois da apuração do mês da sessão? (o primeiro mês
/// aberto do profissional a partir do mês do pagamento);</item>
/// <item>o valor fixo da sessão já foi pago? (ele entra uma vez só, mesmo com dois pagamentos).</item>
/// </list>
/// E, desde a D250 (23/12/2026), uma quarta: a guia ou a sessão de pacote ficou fora do fechamento do mês dela
/// (<see cref="ForaDa"/>) sem ter sido paga de outra forma (<see cref="PagaPorOutraForma"/>)?
/// A apuração ANTIGA, gravada antes da tabela <c>ItensRepasseApurado</c>, não tem itens: ela cobre as sessões
/// de <see cref="RepasseApurado.Inicio"/> a <see cref="RepasseApurado.Fim"/> e os pagamentos até o dia do
/// <see cref="RepasseApurado.CriadoEm"/> (passo 4). O mesmo dia conta como coberto: na dúvida, não paga duas vezes.
/// </summary>
public sealed class CoberturaDoRepasse
{
    private readonly IReadOnlyList<RepasseApurado> _vivas;
    private readonly Dictionary<string, RepasseApurado> _porChave = new(StringComparer.Ordinal);
    private readonly ILookup<int, (ItemRepasseApurado Item, RepasseApurado Apuracao)> _comValor;

    /// <param name="vivas">As apurações não canceladas, com os itens carregados.</param>
    public CoberturaDoRepasse(IReadOnlyList<RepasseApurado> vivas)
    {
        _vivas = vivas;
        foreach (var a in vivas)
            foreach (var i in a.Itens.Where(i => i.CanceladoEm is null))
                _porChave.TryAdd(i.Chave, a);
        _comValor = vivas.SelectMany(a => a.Itens.Where(i => i.CanceladoEm is null && i.Valor > 0m).Select(i => (Item: i, Apuracao: a)))
            .ToLookup(x => x.Item.AtendimentoId);
    }

    /// <summary>A apuração viva do profissional que encosta no período (a mais recente, se houver duas).</summary>
    public RepasseApurado? DoMes(int profissionalId, DateOnly inicio, DateOnly fim)
        => _vivas.Where(a => a.ProfissionalId == profissionalId && a.Sobrepoe(inicio, fim))
            .OrderByDescending(a => a.CriadoEm).ThenByDescending(a => a.Id).FirstOrDefault();

    /// <summary>A apuração viva do profissional que cobre o dia da sessão.</summary>
    public RepasseApurado? DaSessao(int profissionalId, DateOnly dia) => DoMes(profissionalId, dia, dia);

    /// <summary>A outra apuração viva (não <paramref name="exceto"/>) que já tem um item com esta chave.</summary>
    public RepasseApurado? PagaEmOutra(string chave, RepasseApurado? exceto)
        => _porChave.TryGetValue(chave, out var a) && a.Id != exceto?.Id ? a : null;

    /// <summary>O item com esta chave está nesta apuração?</summary>
    public static bool TemItem(RepasseApurado apuracao, string chave)
        => apuracao.Itens.Any(i => i.CanceladoEm is null && i.Chave == chave);

    /// <summary>
    /// O que esta apuração gravou da sessão (D293): o código da <paramref name="chaveDoCodigo"/> ou, sem ela, os pagamentos
    /// e o pacote. Vazio com o mês aberto e na apuração antiga, sem itens.
    /// </summary>
    public static IReadOnlyList<ItemRepasseApurado> GravadosDe(RepasseApurado? apuracao, int atendimentoId, string? chaveDoCodigo = null)
        => apuracao is null ? []
            : apuracao.Itens.Where(i => i.CanceladoEm is null && i.AtendimentoId == atendimentoId
                                        && (chaveDoCodigo is null ? !DeCodigo(i.Chave) : i.Chave == chaveDoCodigo)).ToList();

    /// <summary>As apurações vivas deste mês, uma por profissional: a mesma que a linha dele mostra.</summary>
    public IReadOnlyList<RepasseApurado> TodasDoMes(DateOnly inicio, DateOnly fim)
        => _vivas.Select(a => a.ProfissionalId).Distinct().Select(id => DoMes(id, inicio, fim)).OfType<RepasseApurado>().ToList();

    /// <summary>
    /// A guia ou a sessão de pacote ficou fora deste fechamento (D250)? Só a apuração com itens sabe dizer: a
    /// antiga, sem itens (passo 4), cobre o mês inteiro dela.
    /// </summary>
    public static bool ForaDa(RepasseApurado apuracao, string chave)
        => apuracao.Itens.Count > 0 && !TemItem(apuracao, chave);

    /// <summary>Alguma apuração viva pagou esta chave com valor? (o código que saiu R$ 0,00 porque o fixo já entrou não conta).</summary>
    public bool PagouComValor(int atendimentoId, string chave) => _comValor[atendimentoId].Any(x => x.Item.Chave == chave);

    /// <summary>
    /// A apuração viva que já pagou esta sessão de OUTRA forma (D250): a guia de uma sessão paga pelo recebimento ou pelo
    /// pacote, ou o pacote de uma sessão paga pela guia. A sessão que ganha guia, ou muda de convênio para particular,
    /// depois do fechamento não é paga de novo.
    /// </summary>
    public RepasseApurado? PagaPorOutraForma(int atendimentoId, string chave)
        => _comValor[atendimentoId].Where(x => DeCodigo(x.Item.Chave) != DeCodigo(chave)).Select(x => x.Apuracao).FirstOrDefault();

    /// <summary>
    /// A apuração viva que já pagou a guia ou a sessão de pacote, vista do mês <paramref name="apuracao"/> (nula com o mês
    /// aberto): outra que tem a chave ou, quando esta não a tem, a que pagou a sessão de outra forma. Nula quando o item é
    /// desta mesma apuração, ou de ninguém ainda.
    /// </summary>
    public RepasseApurado? JaPaga(int atendimentoId, string chave, RepasseApurado? apuracao)
        => PagaEmOutra(chave, apuracao)
           ?? (apuracao is null || ForaDa(apuracao, chave) ? PagaPorOutraForma(atendimentoId, chave) : null);

    private static bool DeCodigo(string chave) => chave.StartsWith(ItemRepasseApurado.PrefixoCodigo, StringComparison.Ordinal);

    /// <summary>
    /// A apuração pagou esta chave? Com itens, pelo item; sem itens (a antiga, passo 4), pelo dia do pagamento
    /// até o dia em que ela foi gravada.
    /// </summary>
    public static bool Cobre(RepasseApurado apuracao, string chave, DateOnly pagoEm)
        => apuracao.Itens.Count > 0
            ? TemItem(apuracao, chave)
            : pagoEm <= DateOnly.FromDateTime(apuracao.CriadoEm);

    /// <summary>O mês do profissional está aberto (sem apuração viva que encoste nele)?</summary>
    public bool MesAberto(int profissionalId, DateOnly mes)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        return DoMes(profissionalId, inicio, inicio.AddMonths(1).AddDays(-1)) is null;
    }

    /// <summary>
    /// O mês em que entra o pagamento que chegou depois da apuração (passo 3): o primeiro mês aberto do
    /// profissional a partir do mês do pagamento (nunca antes do mês da sessão). Devolve o 1º dia do mês.
    /// </summary>
    public DateOnly MesDeEntrada(int profissionalId, DateOnly diaDaSessao, DateOnly pagoEm)
    {
        var meses = Math.Max(pagoEm.Year * 12 + pagoEm.Month - 1, diaDaSessao.Year * 12 + diaDaSessao.Month - 1);
        var mes = new DateOnly(meses / 12, meses % 12 + 1, 1);
        // Uma volta por mês apurado em sequência; o limite só impede laço infinito num dado impossível.
        for (var i = 0; i < 1200 && !MesAberto(profissionalId, mes); i++) mes = mes.AddMonths(1);
        return mes;
    }

    /// <summary>
    /// O valor fixo desta sessão já foi pago em outra apuração viva? Por um item com valor, ou pela apuração
    /// antiga (sem itens) que cobre a sessão e já tinha um pagamento dela quando foi gravada.
    /// </summary>
    public bool FixoJaPago(int profissionalId, int atendimentoId, DateOnly dia,
        IEnumerable<LancamentoFinanceiro> pagamentosDaSessao, RepasseApurado? exceto)
    {
        foreach (var a in _vivas.Where(a => a.Id != exceto?.Id))
        {
            if (a.Itens.Count > 0)
            {
                if (a.Itens.Any(i => i.CanceladoEm is null && i.AtendimentoId == atendimentoId && i.Valor > 0m
                                     && !i.Chave.StartsWith(ItemRepasseApurado.PrefixoCodigo, StringComparison.Ordinal)))
                    return true;
            }
            else if (a.ProfissionalId == profissionalId && a.Inicio <= dia && dia <= a.Fim
                     && pagamentosDaSessao.Any(l => (l.DataPagamento ?? l.Data) <= DateOnly.FromDateTime(a.CriadoEm)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// De que dia em diante há sessão de mês anterior a mostrar neste mês: o início da apuração viva mais antiga antes dele
    /// (daí para trás nada foi apurado) ou, se mais antiga, a sessão que uma apuração deste mês pagou e cujo mês foi
    /// reaberto depois (D293). Nulo quando não há nenhuma.
    /// </summary>
    public DateOnly? SessoesAnterioresDesde(DateOnly inicio, DateOnly fim)
        => _vivas.Where(a => a.Inicio < inicio).Select(a => (DateOnly?)a.Inicio)
            .Concat(TodasDoMes(inicio, fim).SelectMany(a => a.Itens)
                .Where(i => i.CanceladoEm is null && i.DataAtendimento < inicio).Select(i => (DateOnly?)i.DataAtendimento))
            .Min();
}
