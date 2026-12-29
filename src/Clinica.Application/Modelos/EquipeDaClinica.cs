using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

// ============================================================================================
// EQUIPE E REPASSE › PROFISSIONAIS (21/12/2026, nova Gestão): quem atende, onde, quando e quem está fora, numa lista só.
// Junta Profissionais e salas com Folgas e férias. A sala é filtro: o profissional não tem sala no cadastro, ela sai da
// agenda dos dias em volta de hoje. Pura, com teste.
// ============================================================================================

/// <summary>Um horário da agenda, só com o que diz em que sala o profissional atende.</summary>
public sealed record UsoDaSala(int ProfissionalId, int SalaId);

/// <summary>A linha do profissional: o cadastro, onde ele atende, o repasse resumido e as ausências do ano.</summary>
public sealed record ProfissionalNaLista(Profissional Cadastro, IReadOnlyList<Sala> Salas, string? Repasse, AusenciasDoProfissional? Ausencias)
{
    public int Id => Cadastro.Id;

    /// <summary>"Férias até 05/01" enquanto está fora; senão "Folga · 24/12/2026"; nulo sem nada marcado.</summary>
    public string? Ausencia => Ausencias switch
    {
        { EmCurso: { } e } => $"{FolgasDaEquipe.Rotulo(e.Natureza)} até {FolgasDaEquipe.UltimoDia(e.Inicio, e.Fim).ToString("dd/MM", EquipeDaClinicaNaTela.PtBr)}",
        { Proxima: { } p } => $"{FolgasDaEquipe.Rotulo(p.Natureza)} · {p.Periodo}",
        _ => null
    };

    public bool ForaAgora => Ausencias?.EmCurso is not null;

    /// <summary>"12 dias de férias e 2 de folga em 2026"; nulo quando não houve nenhum.</summary>
    public string? DiasNoAno(int ano)
    {
        if (Ausencias is not { DiasFora: > 0 } a) return null;
        var partes = new List<string>();
        if (a.DiasDeFerias > 0) partes.Add($"{EquipeDaClinicaNaTela.Dias(a.DiasDeFerias)} de férias");
        if (a.DiasDeFolga > 0) partes.Add($"{EquipeDaClinicaNaTela.Dias(a.DiasDeFolga)} de folga");
        if (a.DiasOutros > 0) partes.Add($"{EquipeDaClinicaNaTela.Dias(a.DiasOutros)} por outro motivo");
        return $"{string.Join(", ", partes)} em {ano}";
    }
}

/// <summary>A tela inteira. <see cref="Fechamentos"/>: o que está fechado de hoje em diante, com as sessões marcadas dentro.</summary>
public sealed record PainelDosProfissionais(IReadOnlyList<ProfissionalNaLista> Profissionais, IReadOnlyList<Sala> Salas,
    IReadOnlyList<FechamentoNaLista> Fechamentos)
{
    public int Ativos => Profissionais.Count(p => p.Cadastro.Ativo);
    public int ForaHoje => Profissionais.Count(p => p.ForaAgora);
    public int SessoesARemarcar => Fechamentos.Sum(f => f.Marcados.Count);
}

public sealed record FechamentoNaLista(BloqueioAgenda Bloqueio, IReadOnlyList<Agendamento> Marcados);

public static class EquipeDaClinicaNaTela
{
    internal static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Quantos dias de agenda, para trás e para a frente, dizem em que sala o profissional atende.</summary>
    public const int DiasDaAgenda = 30;

    public static PainelDosProfissionais Montar(IReadOnlyList<Profissional> equipe, IReadOnlyList<Sala> salas, IEnumerable<UsoDaSala> uso,
        QuadroDeAusencias ausencias, IReadOnlyList<FechamentoNaLista> fechamentos, IReadOnlyList<LinhaDeValoresDoRepasse>? valores)
    {
        var porSala = uso.Distinct().ToLookup(u => u.ProfissionalId, u => u.SalaId);
        var porPessoa = ausencias.PorProfissional.ToDictionary(a => a.ProfissionalId);
        var repasse = valores?.ToDictionary(v => v.ProfissionalId);
        return new PainelDosProfissionais(
            equipe.OrderByDescending(p => p.Ativo).ThenBy(p => p.Ordem).ThenBy(p => p.Rotulo, StringComparer.Create(PtBr, true))
                .Select(p => new ProfissionalNaLista(p,
                    salas.Where(s => porSala[p.Id].Contains(s.Id)).ToList(),
                    repasse is null ? null : repasse.TryGetValue(p.Id, out var v) ? ResumoDoRepasse(v) : "sem valor",
                    porPessoa.GetValueOrDefault(p.Id)))
                .ToList(),
            salas.OrderByDescending(s => s.Ativa).ThenBy(s => s.Ordem).ThenBy(s => s.Nome, StringComparer.Create(PtBr, true)).ToList(),
            fechamentos.OrderBy(f => f.Bloqueio.Inicio).ToList());
    }

    /// <summary>"4 valores · 1 exceção", "regra antiga" ou "sem valor": o resumo que leva aos Valores do repasse.</summary>
    public static string ResumoDoRepasse(LinhaDeValoresDoRepasse linha)
    {
        var celulas = linha.Celulas.Concat(linha.Celulas.SelectMany(c => c.DasEspecialidades.Select(e => e.Celula))).ToList();
        var valores = celulas.Count(c => c.Regra is not null);
        var excecoes = celulas.Sum(c => c.Excecoes.Count);
        var partes = new List<string>();
        if (valores > 0) partes.Add(valores == 1 ? "1 valor" : $"{valores.ToString(PtBr)} valores");
        if (excecoes > 0) partes.Add(excecoes == 1 ? "1 exceção" : $"{excecoes.ToString(PtBr)} exceções");
        if (linha.RegrasAntigas.Count > 0) partes.Add("regra antiga");
        return partes.Count == 0 ? "sem valor" : string.Join(" · ", partes);
    }

    /// <summary>Com sala escolhida, quem atendeu ou tem horário nela nos dias lidos.</summary>
    public static bool AtendeNaSala(ProfissionalNaLista p, int? salaId) => salaId is null || p.Salas.Any(s => s.Id == salaId);

    internal static string Dias(int n) => n == 1 ? "1 dia" : $"{n.ToString(PtBr)} dias";
}
