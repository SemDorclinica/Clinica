using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;

namespace Clinica.Application.Servicos;

/// <summary>
/// A projeção de caixa dos próximos dias (out/2026, etapa "Dinheiro" do Gerente).
///
/// Não lê nada por conta própria: o que está em aberto é o do <see cref="ResumoDoDinheiro"/>, o mesmo de Contas › Hoje
/// (D258). A projeção lia as contas lançadas direto, e a conta lançada de um convênio entrava na semana dela enquanto
/// Contas e a Mesa contavam os atendimentos pela tabela: a mesma semana tinha dois valores. A montagem e as frases são
/// do <see cref="DinheiroNaTela"/>, puro.
/// </summary>
public sealed class ProjecaoDeCaixaService(ResumoDoDinheiro resumo)
{
    /// <summary>A projeção de hoje em diante. As contas fixas são lidas até <see cref="ResumoDoDinheiro.DiasDasFixas"/>, e o horizonte não passa disso.</summary>
    public async Task<ProjecaoDeCaixa> ProjetarAsync(
        DateOnly hoje, int dias = DinheiroNaTela.HorizontePadrao, CancellationToken ct = default)
        => DinheiroNaTela.Projetar(await resumo.EmAbertoAsync(hoje, ct), Math.Min(dias, ResumoDoDinheiro.DiasDasFixas));

    /// <summary>
    /// As contas fixas que o molde promete entre <paramref name="hoje"/> e <paramref name="ate"/> e que ainda não viraram
    /// lançamento (<c>VencimentosAte</c> + <c>OrigemDe</c>, os mesmos que a geração usa). O <see cref="ResumoDoDinheiro"/>
    /// e a previsão de recebimento (<see cref="LeituraDaPrevisaoService"/>) usam a mesma leitura.
    /// </summary>
    public static async Task<List<(Domain.Entities.LancamentoRecorrente Molde, DateOnly Vencimento)>> FixasNaoGeradasAsync(
        IClinicaRepositorio repo, DateOnly hoje, DateOnly ate, CancellationToken ct = default)
    {
        // As ocorrências que o molde promete dentro do horizonte e que ainda não viraram
        // lançamento. As que já viraram (inclusive canceladas e pagas) estão nas contas — ou
        // não vão acontecer —, e contá-las de novo dobraria o aluguel.
        var recorrentes = await repo.RecorrentesAsync(somenteAtivas: true, ct);
        var candidatas = recorrentes
            .SelectMany(r => r.VencimentosAte(ate).Where(v => v >= hoje).Select(v => (Molde: r, Vencimento: v)))
            .ToList();
        var existentes = candidatas.Count == 0
            ? new HashSet<string>()
            : (await repo.OrigensRecorrenciaExistentesAsync(
                candidatas.Select(c => c.Molde.OrigemDe(c.Vencimento)).Distinct().ToList(), ct)).ToHashSet();
        return candidatas.Where(c => !existentes.Contains(c.Molde.OrigemDe(c.Vencimento))).ToList();
    }
}
