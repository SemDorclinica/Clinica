using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// A conta da meta (dez/2026), pura: quanto já foi, quanto falta e quanto precisa por dia útil. Uma regra para a Visão
/// geral e para Indicadores e metas:
/// <list type="bullet">
/// <item>a porcentagem arredonda para BAIXO (99,9% é 99%: 100% só quando chegou);</item>
/// <item>a falta nunca é negativa;</item>
/// <item>o ritmo é a falta dividida pelos dias úteis que restam, contando hoje (segunda a sexta, sem feriado nacional);</item>
/// <item>a projeção é a do <see cref="MetaService"/>, que não projeta antes do dia 5.</item>
/// </list>
/// </summary>
public sealed record CalculoDaMeta(
    IndicadorMeta Indicador, decimal Alvo, decimal? Realizado, int? Percentual, decimal? Falta,
    int DiasUteisQueFaltam, decimal? RitmoPorDiaUtil, decimal? Projecao)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public bool Atingida => Realizado is { } r && r >= Alvo;

    /// <summary>No ritmo do mês, fecha abaixo do alvo.</summary>
    public bool EmRisco => !Atingida && Projecao is { } p && p < Alvo;

    /// <summary>De 0 a 1, para a barra (a barra não passa do fim).</summary>
    public double Fracao => Percentual is { } p ? Math.Clamp(p / 100d, 0, 1) : 0;

    public static CalculoDaMeta De(MetaApurada m, DateOnly hoje) => Calcular(m.Indicador, m.Ano, m.Mes, m.Alvo, m.Realizado, m.Projecao, hoje);

    public static CalculoDaMeta Calcular(
        IndicadorMeta indicador, int ano, int mes, decimal alvo, decimal? realizado, decimal? projecao, DateOnly hoje)
    {
        int? percentual = realizado is { } r
            ? alvo > 0m ? (int)Math.Min(9999m, Math.Floor(Math.Max(0m, r) / alvo * 100m)) : 100
            : null;
        decimal? falta = realizado is { } x ? Math.Max(0m, alvo - x) : null;
        var dias = DiasUteisQueFaltam(ano, mes, hoje);

        // Ocupação é uma média: "faltam 5 pontos, 1 por dia" não quer dizer nada.
        decimal? ritmo = indicador != IndicadorMeta.Ocupacao && falta is > 0m && dias > 0 ? falta.Value / dias : null;
        if (ritmo is { } v)
            ritmo = indicador == IndicadorMeta.Faturamento ? Math.Round(v, 2) : Math.Ceiling(v);
        return new CalculoDaMeta(indicador, alvo, realizado, percentual, falta, dias, ritmo, projecao);
    }

    /// <summary>
    /// Os dias úteis que restam no mês, contando hoje: segunda a sexta, sem os feriados nacionais. Mês que já acabou, zero;
    /// mês que ainda não começou, todos.
    /// </summary>
    public static int DiasUteisQueFaltam(int ano, int mes, DateOnly hoje)
    {
        var dia = new DateOnly(ano, mes, 1);
        var fim = dia.AddMonths(1).AddDays(-1);
        if (hoje > dia) dia = hoje;
        var dias = 0;
        for (; dia <= fim; dia = dia.AddDays(1))
            if (dia.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !FeriadosNacionais.Eh(dia)) dias++;
        return dias;
    }

    /// <summary>"faltam R$ 12.300,00 · R$ 1.757,14 por dia útil (7 dias)", ou "meta batida", ou por que não há número.</summary>
    public string Frase()
    {
        if (Realizado is null) return "ainda não foi possível medir";
        if (Atingida) return "meta batida";
        var falta = Falta!.Value;
        if (Indicador == IndicadorMeta.Ocupacao)
            return $"faltam {falta.ToString("0.#", PtBr)} pontos";
        var texto = $"faltam {MetasNaTela.Formatar(Indicador, falta)}";
        if (RitmoPorDiaUtil is not { } r) return texto;
        var dias = DiasUteisQueFaltam == 1 ? "1 dia útil" : $"{DiasUteisQueFaltam} dias úteis";
        return $"{texto} · {MetasNaTela.Formatar(Indicador, r)} por dia útil ({dias})";
    }

    /// <summary>O selo: batida, em risco, no ritmo, ou nada quando ainda é cedo para dizer.</summary>
    public (string Texto, TomDaMeta Tom)? Selo() =>
        Realizado is null ? null
        : Atingida ? ("batida", TomDaMeta.Sucesso)
        : EmRisco ? ("em risco", TomDaMeta.Aviso)
        : Projecao is not null && DiasUteisQueFaltam > 0 ? ("no ritmo", TomDaMeta.Sucesso)
        : null;
}
