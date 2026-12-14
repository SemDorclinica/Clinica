namespace Clinica.Application.CentroDeComando;

public enum TipoDaBusca { Funcao, Profissional, Guia, Recebimento, Paciente }

// Id é a chave do profissional, CodigoFaturamento, RecebimentoConvenio ou paciente.
// A navegação nunca carrega texto de pesquisa nem dados da ficha.
public sealed record DestinoDaBusca(TipoDaBusca Tipo, string Chave, int Id = 0);
public sealed record ItemDaBusca(DestinoDaBusca Destino, string Titulo, string Contexto);
public sealed record GrupoDaBusca(TipoDaBusca Tipo, IReadOnlyList<ItemDaBusca> Itens, bool Mais);
public sealed record ResultadoDaBusca(IReadOnlyList<GrupoDaBusca> Grupos, bool PodeEscolherPaciente);

public interface IBuscaUniversal
{
    Task<ResultadoDaBusca> BuscarAsync(string termo, Func<string, bool> temTela,
        string? escolhaPrivada = null, TipoDaBusca? somente = null, int pagina = 0,
        IReadOnlyList<string>? favoritos = null, CancellationToken ct = default);
    Task<bool> ConferirAsync(DestinoDaBusca destino, Func<string, bool> temTela,
        string? escolhaPrivada = null, CancellationToken ct = default);
}
