using System.Text.Json;
using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Guarda o que a direção adiou ou dispensou na pauta da Visão geral (dez/2026), sem tabela nova: uma configuração da
/// clínica com a lista das decisões em vigor. A lista é curta por construção, porque cada gravação tira as vencidas. Quem
/// decidiu, o quê e por quê ficam na trilha de auditoria, gravados junto com a decisão. A regra é da
/// <see cref="RegraDaPauta"/>, pura.
///
/// A lista é uma só para a clínica: cada gravação relê o registro com a trava da gestão na mão e só mexe no item dela.
/// Sem isso, duas pessoas decidindo ao mesmo tempo perderiam a decisão de quem gravou primeiro, em silêncio.
/// </summary>
public sealed class PautaDaDirecaoService(IClinicaRepositorio repo)
{
    public const string Chave = "PautaDaDirecaoV1";

    /// <summary>
    /// As decisões gravadas. Registro ilegível vira lista vazia e vai ao log: o pior que acontece é um item adiado voltar
    /// à vista, nunca um problema ficar escondido.
    /// </summary>
    public async Task<IReadOnlyList<DecisaoDaPauta>> LerAsync(CancellationToken ct = default)
    {
        var json = await repo.ObterConfiguracaoAsync(Chave, ct);
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<DecisaoDaPauta?>>(json) ?? []).OfType<DecisaoDaPauta>().ToList();
        }
        catch (JsonException ex)
        {
            Diagnostico.Registrar("Pauta da direção — as decisões gravadas não puderam ser lidas", ex);
            return [];
        }
    }

    public async Task AdiarAsync(ItemDaPauta item, DateOnly ate, DateOnly hoje, string operador, CancellationToken ct = default)
    {
        if (RegraDaPauta.ErroDaData(ate, hoje) is { } erro) throw new InvalidOperationException(erro);
        await GravarAsync(Nova(item, hoje, operador) with { AdiadoAte = ate }, "PautaAdiada", hoje, ct);
    }

    public async Task DispensarAsync(ItemDaPauta item, string motivo, DateOnly hoje, string operador, CancellationToken ct = default)
    {
        if (RegraDaPauta.ErroDoMotivo(motivo) is { } erro) throw new InvalidOperationException(erro);
        await GravarAsync(Nova(item, hoje, operador) with { Motivo = motivo.Trim() }, "PautaDispensada", hoje, ct);
    }

    /// <summary>Desfaz a decisão: o item volta à pauta agora.</summary>
    public async Task TrazerDeVoltaAsync(ItemDaPauta item, DateOnly hoje, string operador, CancellationToken ct = default)
    {
        await MudarAsync(
            atuais => atuais.Any(d => d.Chave == item.Chave) ? RegraDaPauta.Sem(atuais, item.Chave, hoje) : null,
            "PautaTrazidaDeVolta", item.Titulo, operador, ct);
    }

    private static DecisaoDaPauta Nova(ItemDaPauta item, DateOnly hoje, string operador)
        => new(item.Chave, item.Titulo, RegraDaPauta.Retrato(item, hoje), item.Gravidade, hoje, operador);

    private Task GravarAsync(DecisaoDaPauta decisao, string acao, DateOnly hoje, CancellationToken ct)
        => MudarAsync(atuais => RegraDaPauta.Com(atuais, decisao, hoje), acao,
            $"{decisao.Titulo}: {RegraDaPauta.Frase(decisao)}", decisao.Quem, ct);

    /// <summary>
    /// Lê, muda e grava numa transação só, com a trava da gestão. <paramref name="mudar"/> recebe o que está gravado AGORA;
    /// nulo é "não há o que mudar", e nada é escrito.
    /// </summary>
    private Task MudarAsync(Func<IReadOnlyList<DecisaoDaPauta>, IReadOnlyList<DecisaoDaPauta>?> mudar,
        string acao, string detalhe, string operador, CancellationToken ct)
        => repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            // O repositório guarda as configurações por alguns segundos, e gravar as esquece: a leitura abaixo vem do banco.
            await repo.SalvarAsync(ct);
            if (mudar(await LerAsync(ct)) is not { } novas) return false;
            await repo.SalvarConfiguracaoAsync(Chave, JsonSerializer.Serialize(novas), ct);
            await repo.RegistrarAuditoriaAsync(new EventoAuditoria { Operador = operador, Acao = acao, Detalhe = detalhe }, ct);
            await repo.SalvarAsync(ct);
            return true;
        }, ct);
}
