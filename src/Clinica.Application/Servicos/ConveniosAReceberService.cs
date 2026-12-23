using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Convênios › A receber (nova Gestão, 21/12/2026). Lê o mês e os onze anteriores de uma vez. O pagamento continua entrando por <see cref="DemonstrativosService.RegistrarPagamentoAsync"/>,
/// e a leitura dos atendimentos é a dele: o número é o mesmo dos Demonstrativos, da Previsão e da Mesa.
///
/// A glosa mora num lugar só, a tabela GlosaDoConvenioNoMes, gravada pelo <see cref="FechamentoDoMesService"/>: marcada aqui,
/// aparece em Contas a pagar/receber, e o contrário também. Não é lançamento de dinheiro, e não muda o repasse.
/// </summary>
public sealed class ConveniosAReceberService(IClinicaRepositorio repo, DemonstrativosService demonstrativos, ParametrosService parametros,
    FechamentoDoMesService fechamento)
{
    /// <summary>O tamanho da coluna do motivo.</summary>
    public const int TamanhoDoMotivo = 300;

    public async Task<PainelDoAReceber> PainelAsync(DateOnly mes, DateOnly hoje, CancellationToken ct = default)
    {
        var doMes = ConveniosAReceberNaTela.Primeiro(mes);
        var inicio = doMes.AddMonths(1 - ConveniosAReceberNaTela.MesesLidos);
        var fim = doMes.AddMonths(1).AddDays(-1);
        // Leituras em FILA no mesmo DbContext.
        var atendimentos = await demonstrativos.AtendimentosDoPeriodoAsync(inicio, fim, ct);
        var pagamentos = (await repo.PagamentosDeConvenioPorCompetenciaAsync(inicio, fim, ct))
            .Where(PrevisaoDeRecebimentoService.EhPagamentoDoConvenio)
            .Select(l => new PagamentoDoConvenio(l.Id, l.ConvenioCodigo!, l.Data, l.DataPagamento, l.Valor, l.DocumentoReferencia, l.CriadoPor))
            .ToList();
        var prazos = await parametros.PrazosDePagamentoAsync(ct);
        var glosas = await repo.GlosasDoConvenioAsync(inicio, doMes, ct);
        return ConveniosAReceberNaTela.Montar(doMes, hoje, atendimentos, pagamentos, prazos, glosas);
    }

    /// <summary>Quem atendeu cada atendimento do mês, pelo horário mais recente ligado a ele (como na Previsão e no repasse).</summary>
    public async Task<IReadOnlyDictionary<int, string>> QuemAtendeuAsync(DateOnly mes, CancellationToken ct = default)
    {
        var inicio = ConveniosAReceberNaTela.Primeiro(mes);
        return (await repo.AgendamentosNoPeriodoParaLeituraAsync(
                inicio.ToDateTime(TimeOnly.MinValue), inicio.AddMonths(1).AddDays(-1).ToDateTime(TimeOnly.MaxValue), ct))
            .Select(h => (Id: h.AtendimentoId ?? h.AtendimentoSubstitutoId, Horario: h))
            .Where(x => x.Id is not null && x.Horario.Profissional is not null)
            .GroupBy(x => x.Id!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Horario.Id).First().Horario.Profissional!.Rotulo);
    }

    /// <summary>
    /// "Glosa": tira do a receber o que o convênio não vai pagar daquele mês. O valor é o que está em aberto AGORA, relido
    /// aqui: a tela pode estar velha. Quem grava é o <see cref="FechamentoDoMesService"/>, o mesmo de Contas a pagar/receber.
    /// </summary>
    public async Task<GlosaDoConvenioNoMes> MarcarGlosaAsync(string convenio, DateOnly mes, string motivo, DateOnly hoje,
        string? operador, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.EditarFinanceiro, "marcar a glosa do convênio");
        motivo = motivo?.Trim() ?? "";
        if (motivo.Length == 0) throw new InvalidOperationException("Escreva o motivo.");
        if (motivo.Length > TamanhoDoMotivo) throw new InvalidOperationException($"O motivo tem no máximo {TamanhoDoMotivo} letras.");
        var chave = ConveniosAReceberNaTela.ChaveDe(convenio, mes);
        var linha = (await PainelAsync(mes, hoje, ct)).DoMes.FirstOrDefault(l => string.Equals(l.Chave, chave, StringComparison.OrdinalIgnoreCase));
        if (linha is null || linha.Aberto <= 0m) throw new InvalidOperationException("Não há diferença em aberto neste mês. Atualize a tela.");
        // Sem prazo cadastrado a tela não cobra a decisão, mas quem está registrando o pagamento pode tomá-la.
        if (!linha.PodeDecidir && linha.Situacao != SituacaoDoAReceber.SemPrazo) throw new InvalidOperationException("O convênio ainda está no prazo e não pagou nada: não há diferença a decidir.");
        return await fechamento.MarcarGlosaAsync(linha.ConvenioCodigo, linha.Mes, linha.Aberto, motivo, operador, hoje, ct);
    }

    /// <summary>Desfaz a glosa: a diferença volta para o a receber.</summary>
    public Task DesfazerGlosaAsync(int glosaId, string? operador, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.EditarFinanceiro, "desfazer a glosa do convênio");
        return fechamento.DesfazerGlosaAsync(glosaId, operador, ct);
    }
}
