using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// A leitura do centro de comando do Gerente (dez/2026). SÓ LEITURA: nenhum método grava, e a
/// implementação (Infrastructure/CentroDeComando) lê sem rastreamento. É uma porta própria, e não
/// um método novo no <c>IClinicaRepositorio</c>, para o centro não mexer no contrato que as outras
/// áreas usam (docs/gerente-centro-de-comando.md, "fronteira").
/// </summary>
public interface ILeituraDoCentroDeComando
{
    /// <summary>
    /// Tudo o que o mês precisa, numa leitura só e consistente: os horários do mês (todos os
    /// estados), as sessões do mês e as ligadas a esses horários, as fichas envolvidas, as
    /// entradas ligadas a essas sessões, as entradas realizadas no mês, os consumos de pacote e os
    /// fechamentos de repasse em aberto. <paramref name="fimExclusivo"/> é o 1º dia do mês seguinte.
    /// </summary>
    Task<FotoDoMes> LerAsync(DateOnly inicio, DateOnly fimExclusivo, CancellationToken ct = default);
}

/// <summary>
/// O que a leitura devolve. Entidades do domínio, carregadas sem rastreamento: o cálculo
/// (<see cref="VisaoExecutivaCalculo"/>) é puro sobre isto e não toca o banco.
/// </summary>
public sealed record FotoDoMes(
    DateOnly Inicio,
    DateOnly FimExclusivo,
    IReadOnlyList<Agendamento> Agendamentos,
    IReadOnlyList<Atendimento> Atendimentos,
    IReadOnlyDictionary<int, Paciente> Pacientes,
    IReadOnlyList<LancamentoFinanceiro> EntradasLigadas,
    IReadOnlyList<LancamentoFinanceiro> RecebidosNoPeriodo,
    IReadOnlyList<ConsumoPacote> Consumos,
    IReadOnlyList<RepasseFechamento> RepassesEmAberto)
{
    public static FotoDoMes Vazia(DateOnly inicio, DateOnly fimExclusivo) =>
        new(inicio, fimExclusivo, [], [], new Dictionary<int, Paciente>(), [], [], [], []);
}

/// <summary>
/// Os preços do dia, pelas tabelas DONAS (preço do particular e preço por convênio). Uma porta
/// para o cálculo ser testado sem banco; a implementação de produção é
/// <see cref="PrecosPelasTabelas"/>. Nulo = não há preço válido — nunca zero.
/// </summary>
public interface IPrecosDoCentro
{
    Task<decimal?> ParticularAsync(string? modalidadeCodigo, ModalidadeAtendimento familia, string? especialidadeCodigo,
        DateOnly dia, int? profissionalId, CancellationToken ct = default);

    Task<decimal?> ConvenioAsync(string? convenioCodigo, TipoCodigo tipo, DateOnly dia, Especialidade? especialidade,
        CancellationToken ct = default);
}

/// <summary>Os preços pelas tabelas da clínica — os mesmos serviços que o Caixa e a Conciliação usam.</summary>
public sealed class PrecosPelasTabelas(Servicos.PrecoParticularService particular, Servicos.PrecoConvenioService convenio)
    : IPrecosDoCentro
{
    public async Task<decimal?> ParticularAsync(string? modalidadeCodigo, ModalidadeAtendimento familia,
        string? especialidadeCodigo, DateOnly dia, int? profissionalId, CancellationToken ct = default)
        => (await particular.ResolverAsync(modalidadeCodigo, familia, especialidadeCodigo, dia, ct, profissionalId))?.Valor;

    public async Task<decimal?> ConvenioAsync(string? convenioCodigo, TipoCodigo tipo, DateOnly dia,
        Especialidade? especialidade, CancellationToken ct = default)
        => (await convenio.ResolverAsync(convenioCodigo, tipo, dia, especialidade, ct))?.Valor;
}
