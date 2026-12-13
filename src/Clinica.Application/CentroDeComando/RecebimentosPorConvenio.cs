using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

// ============================================================================================
// RECEBIMENTO POR CONVÊNIO (centro de comando, dez/2026). O gerente registra o DEPÓSITO da
// operadora — convênio, data, competência opcional, valor, descontos e comprovante — e o
// painel compara Produzido x Recebido x Descontos. A sobra é "diferença a investigar":
// pode ser guia não enviada, glosa, atraso ou depósito de outra competência. Não é dívida e
// a tela nunca a chama assim. O depósito NUNCA é rateado entre atendimentos.
// ============================================================================================

/// <summary>O que o gerente digita para registrar um depósito.</summary>
public sealed record NovoRecebimentoConvenio(
    string ConvenioCodigo,
    DateOnly DataRecebimento,
    DateOnly? Competencia,
    decimal Valor,
    decimal Descontos,
    string? ComprovanteReferencia = null,
    string? ComprovanteArquivoNome = null,
    byte[]? ComprovanteArquivo = null,
    string? Observacao = null,
    string? JustificativaDuplicidade = null);

/// <summary>Um depósito já registrado, como a tela o mostra.</summary>
public sealed record RecebimentoRegistrado(
    int Id,
    string ConvenioCodigo,
    string ConvenioNome,
    DateOnly DataRecebimento,
    DateOnly? Competencia,
    decimal Valor,
    decimal Descontos,
    string? ComprovanteReferencia,
    string? ComprovanteArquivoNome,
    string? Observacao,
    string RegistradoPor,
    DateTime RegistradoEm,
    string? JustificativaDuplicidade);

/// <summary>Onde a duplicidade foi vista.</summary>
public enum OrigemDuplicidade { RecebimentoRegistrado, LancamentoNoFinanceiro, BaixasDoDiaNoFinanceiro }

/// <summary>Um registro que parece ser o MESMO dinheiro.</summary>
public sealed record PossivelDuplicidade(OrigemDuplicidade Origem, DateOnly Data, decimal Valor, string Descricao);

/// <summary>
/// O registro foi recusado porque o mesmo dinheiro parece já estar lançado. Registrar mesmo
/// assim exige justificativa escrita (fica gravada no recebimento e na auditoria).
/// </summary>
public sealed class DuplicidadeDeRecebimentoException(IReadOnlyList<PossivelDuplicidade> candidatos)
    : InvalidOperationException(
        "Este depósito parece já estar registrado. Confira a lista e, se for mesmo outro depósito, escreva a justificativa.")
{
    public IReadOnlyList<PossivelDuplicidade> Candidatos { get; } = candidatos;
}

/// <summary>O produzido de um convênio numa competência (base das guias das sessões do mês).</summary>
public sealed record ProduzidoDoConvenio(string ConvenioCodigo, string ConvenioNome, int Guias, decimal Produzido, int GuiasSemValor);

/// <summary>Uma linha do painel: Produzido x Recebido x Descontos = Diferença a investigar.</summary>
public sealed record LinhaRecebimentoConvenio(
    string ConvenioCodigo,
    string ConvenioNome,
    int Guias,
    decimal Produzido,
    int GuiasSemValor,
    decimal Recebido,
    decimal Descontos,
    int Depositos)
{
    public decimal DiferencaAInvestigar => Produzido - Recebido - Descontos;
}

public sealed record PainelRecebimentosConvenio(
    DateOnly Competencia,
    IReadOnlyList<LinhaRecebimentoConvenio> Linhas,
    IReadOnlyList<RecebimentoRegistrado> DaCompetencia,
    IReadOnlyList<RecebimentoRegistrado> SemIdentificacao)
{
    public decimal Produzido => Linhas.Sum(l => l.Produzido);
    public decimal Recebido => Linhas.Sum(l => l.Recebido);
    public decimal Descontos => Linhas.Sum(l => l.Descontos);
    public decimal DiferencaAInvestigar => Produzido - Recebido - Descontos;
    public decimal RecebidoSemIdentificacao => SemIdentificacao.Sum(r => r.Valor);
}

public static class PainelDeRecebimentos
{
    /// <summary>
    /// Junta o produzido e os depósitos DA COMPETÊNCIA por convênio. Depósito sem competência
    /// fica de fora das linhas (vai para "sem identificação"): somá-lo a um mês por palpite
    /// esconderia exatamente a diferença que o painel existe para mostrar.
    /// </summary>
    public static PainelRecebimentosConvenio Montar(
        DateOnly competencia,
        IReadOnlyList<ProduzidoDoConvenio> produzido,
        IReadOnlyList<RecebimentoRegistrado> daCompetencia,
        IReadOnlyList<RecebimentoRegistrado> semIdentificacao)
    {
        var codigos = produzido.Select(p => p.ConvenioCodigo)
            .Concat(daCompetencia.Select(r => r.ConvenioCodigo))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var linhas = codigos.Select(c =>
            {
                var p = produzido.FirstOrDefault(x => string.Equals(x.ConvenioCodigo, c, StringComparison.OrdinalIgnoreCase));
                var r = daCompetencia.Where(x => string.Equals(x.ConvenioCodigo, c, StringComparison.OrdinalIgnoreCase)).ToList();
                return new LinhaRecebimentoConvenio(c, p?.ConvenioNome ?? r[0].ConvenioNome,
                    p?.Guias ?? 0, p?.Produzido ?? 0m, p?.GuiasSemValor ?? 0,
                    r.Sum(x => x.Valor), r.Sum(x => x.Descontos), r.Count);
            })
            .OrderBy(l => l.ConvenioNome, StringComparer.CurrentCulture)
            .ToList();
        return new PainelRecebimentosConvenio(competencia, linhas, daCompetencia, semIdentificacao);
    }

    /// <summary>Só o perfil Gerente registra (pedido do dono); com sessão autenticada de outro perfil, recusa.</summary>
    public static void ExigirGerente(SessaoUsuario sessao, string acao)
    {
        sessao.Exigir(Permissao.EditarFinanceiro, acao);
        if (sessao.Autenticado && sessao.Perfil != PerfilAcesso.Gerente)
            throw new InvalidOperationException($"Só o perfil Gerente pode {acao}.");
    }
}

public interface IPreviaRepasseProducaoService
{
    /// <summary>A prévia do mês pelo produzido. Só leitura.</summary>
    Task<ResultadoPreviaProducao> PreviaAsync(DateOnly competencia, CancellationToken ct = default);
}

public interface IRecebimentoConvenioService
{
    /// <summary>Convênios que geram guia, para o seletor do formulário.</summary>
    IReadOnlyList<(string Codigo, string Nome)> Convenios();

    /// <summary>O que parece ser o mesmo dinheiro: registros daqui e lançamentos do Financeiro (só leitura).</summary>
    Task<IReadOnlyList<PossivelDuplicidade>> ConferirDuplicidadeAsync(NovoRecebimentoConvenio pedido, CancellationToken ct = default);

    /// <summary>Registra o depósito. Com possível duplicidade e sem justificativa, lança <see cref="DuplicidadeDeRecebimentoException"/>.</summary>
    Task<RecebimentoRegistrado> RegistrarAsync(NovoRecebimentoConvenio pedido, CancellationToken ct = default);

    /// <summary>Cancela (não apaga) um registro, com motivo.</summary>
    Task CancelarAsync(int recebimentoId, string motivo, CancellationToken ct = default);

    /// <summary>O comprovante anexado, se houver.</summary>
    Task<(string Nome, byte[] Conteudo)?> ComprovanteAsync(int recebimentoId, CancellationToken ct = default);

    /// <summary>Produzido x Recebido x Descontos da competência, e os depósitos sem identificação do mês.</summary>
    Task<PainelRecebimentosConvenio> PainelAsync(DateOnly competencia, CancellationToken ct = default);
}
