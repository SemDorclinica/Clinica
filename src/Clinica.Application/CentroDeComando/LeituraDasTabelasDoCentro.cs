using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// O que a previsão pela agenda precisa além da foto do mês: as tabelas de preço (particular e
/// convênio), os pacotes dos pacientes do mês e o nome de cada profissional. SÓ LEITURA, numa
/// porta própria do centro (como <see cref="ILeituraDoCentroDeComando"/>), para não mexer no
/// contrato do repositório que as outras áreas usam.
/// </summary>
public interface ILeituraDasTabelasDoCentro
{
    /// <summary>
    /// Tabelas ativas de preço, os pacotes (com os consumos, para o saldo) dos
    /// <paramref name="pacientes"/> e os profissionais (Id → nome curto ou nome).
    /// </summary>
    Task<TabelasDoCentro> LerAsync(IReadOnlyCollection<int> pacientes, CancellationToken ct = default);
}

/// <summary>A fotografia das tabelas, carregada sem rastreamento.</summary>
public sealed record TabelasDoCentro(
    IReadOnlyList<PrecoParticular> PrecosParticular,
    IReadOnlyList<PrecoConvenio> PrecosConvenio,
    IReadOnlyList<PacotePaciente> Pacotes,
    IReadOnlyDictionary<int, string> Profissionais)
{
    public static TabelasDoCentro Vazias { get; } = new([], [], [], new Dictionary<int, string>());
}
