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
/// A apuração ANTIGA, gravada antes da tabela <c>ItensRepasseApurado</c>, não tem itens: ela cobre as sessões
/// de <see cref="RepasseApurado.Inicio"/> a <see cref="RepasseApurado.Fim"/> e os pagamentos até o dia do
/// <see cref="RepasseApurado.CriadoEm"/> (passo 4). O mesmo dia conta como coberto: na dúvida, não paga duas vezes.
/// </summary>
public sealed class CoberturaDoRepasse
{
    private readonly IReadOnlyList<RepasseApurado> _vivas;
    private readonly Dictionary<string, RepasseApurado> _porChave = new(StringComparer.Ordinal);

    /// <param name="vivas">As apurações não canceladas, com os itens carregados.</param>
    public CoberturaDoRepasse(IReadOnlyList<RepasseApurado> vivas)
    {
        _vivas = vivas;
        foreach (var a in vivas)
            foreach (var i in a.Itens.Where(i => i.CanceladoEm is null))
                _porChave.TryAdd(i.Chave, a);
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

    /// <summary>O início da apuração viva mais antiga que começa antes do dia: daí para trás nada foi apurado.</summary>
    public DateOnly? InicioMaisAntigoAntesDe(DateOnly dia)
        => _vivas.Where(a => a.Inicio < dia).Select(a => (DateOnly?)a.Inicio).Min();
}
