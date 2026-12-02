namespace Clinica.Application.Grd;

/// <summary>O arquivo lido, antes de importar: o que a tela mostra para a pessoa confirmar o convênio.</summary>
public sealed record GrdPrevista(string Formato, string Descricao, string NomeArquivo, string? Lote, DateOnly? DataFechamento,
    decimal ValorTotal, int Guias, string? ConvenioSugerido, int? JaImportadaId, string? JaImportadaQuando);

/// <summary>Uma GRD já importada, para a lista.</summary>
public sealed record GrdResumo(int Id, string Convenio, string NomeArquivo, string? Lote, DateOnly? DataFechamento,
    decimal ValorTotal, int Guias, DateTime ImportadaEm, string ImportadaPor);

/// <summary>
/// A GRD com a conferência feita agora. <paramref name="Provas"/>: para as guias "cobradas sem atendimento",
/// o que o sistema tem do dia (evolução, horário) — a prova que permite lançar. Chave: o Id da guia na GRD.
/// </summary>
public sealed record GrdConferida(GrdResumo Grd, ConferenciaGrd Conferencia, IReadOnlyDictionary<int, ProvaNoSistema> Provas);

/// <summary>A prova que o sistema tem para lançar uma guia cobrada sem atendimento.</summary>
public sealed record ProvaNoSistema(ProvaGrd Prova, string Texto);

public sealed record ResultadoBaixasGrd(int Baixadas, IReadOnlyList<string> Falhas);

/// <summary>
/// O "Conferir GRD" para as telas (a implementação mora na Infrastructure, com o banco): importar,
/// listar, conferir, dar baixa nas prontas, corrigir a senha e lançar a guia cobrada sem atendimento.
/// </summary>
public interface IConferenciaGrdService
{
    Task<GrdPrevista> PreverAsync(string nomeArquivo, byte[] conteudo, CancellationToken ct = default);
    Task<int> ImportarAsync(string nomeArquivo, byte[] conteudo, string convenioCodigo, string? operador, CancellationToken ct = default);
    Task<IReadOnlyList<GrdResumo>> ListarAsync(CancellationToken ct = default);
    Task<GrdConferida> ConferirAsync(int grdId, CancellationToken ct = default);
    Task<ResultadoBaixasGrd> DarBaixaNasProntasAsync(int grdId, string? operador, DateOnly dataBaixa, CancellationToken ct = default);
    Task CorrigirSenhaAsync(int grdId, int guiaDaGrdId, string? operador, CancellationToken ct = default);
    Task<AnaliseRegularizacaoGrd> PreverLancamentoAsync(int grdId, int guiaDaGrdId, string modalidade, string? especialidade,
        ProvaGrd prova, CancellationToken ct = default);
    Task<ResultadoRegularizacaoGrd> LancarEDarBaixaAsync(int grdId, int guiaDaGrdId, string modalidade, string? especialidade,
        ProvaGrd prova, string? operador, DateOnly dataBaixa, CancellationToken ct = default);
}
