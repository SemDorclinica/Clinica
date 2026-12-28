using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// A ocupação de uma SALA no período (Indicadores, dez/2026). A base é a mesma do profissional: os dias em que a
/// sala teve agenda × a jornada padrão da clínica × a capacidade da sala (quantos atendimentos ela comporta de
/// uma vez). A clínica não cadastra jornada por sala, então a tela diz isso.
/// </summary>
public sealed record OcupacaoDaSala(
    int SalaId,
    string Nome,
    int Capacidade,
    int DiasComAgenda,
    int MinutosOcupados,
    int MinutosDisponiveis)
{
    /// <summary>A fração ocupada (pode passar de 1 quando a sala foi marcada além da capacidade). Nula sem base.</summary>
    public double? Ocupacao => MinutosDisponiveis > 0 ? (double)MinutosOcupados / MinutosDisponiveis : null;
}

/// <summary>As salas do período e os horários que não têm sala (contados à parte, nunca somados à ocupação).</summary>
public sealed record OcupacaoDasSalas(IReadOnlyList<OcupacaoDaSala> Salas, int HorariosSemSala);

public static class OcupacaoDasSalasNaTela
{
    /// <summary>
    /// Pura: agrupa os horários que ocupam a agenda por sala. Sala sem base de cálculo (sem dias) não entra.
    /// Ordem: a mais ocupada primeiro; empate pelo nome.
    /// </summary>
    public static OcupacaoDasSalas Montar(IReadOnlyList<Agendamento> horarios, IReadOnlyList<Sala> salas, int jornadaDiariaMinutos)
    {
        var ocupam = horarios.Where(a => a.OcupaAgenda).ToList();
        var porId = salas.ToDictionary(s => s.Id);

        var linhas = ocupam
            .Where(a => a.SalaId is not null)
            .GroupBy(a => a.SalaId!.Value)
            .Select(g =>
            {
                var sala = porId.GetValueOrDefault(g.Key);
                var capacidade = Math.Max(1, sala?.Capacidade ?? 1);
                var nome = sala?.Nome ?? g.Select(a => a.Sala?.Nome).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Sala";
                var dias = g.Select(a => DateOnly.FromDateTime(a.DataHora)).Distinct().Count();
                return new OcupacaoDaSala(
                    g.Key, nome, capacidade, dias,
                    CasalNaAgenda.MinutosOcupados(g),
                    dias * jornadaDiariaMinutos * capacidade);
            })
            .Where(l => l.MinutosDisponiveis > 0)
            .OrderByDescending(l => l.Ocupacao ?? 0)
            .ThenBy(l => l.Nome, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), true))
            .ToList();

        return new OcupacaoDasSalas(linhas, ocupam.Count(a => a.SalaId is null));
    }

    /// <summary>"62%" — ou "—" sem base (zero diria que a sala ficou vazia, e não que não se mediu).</summary>
    public static string Percentual(double? fracao)
        => fracao is { } f ? f.ToString("P0", new System.Globalization.CultureInfo("pt-BR")) : "—";

    /// <summary>A frase do rodapé: quantos horários ficaram sem sala e de fora da conta.</summary>
    public static string? SemSala(OcupacaoDasSalas o)
        => o.HorariosSemSala == 0 ? null
            : o.HorariosSemSala == 1
                ? "1 horário sem sala informada ficou fora desta conta."
                : $"{o.HorariosSemSala} horários sem sala informada ficaram fora desta conta.";
}
