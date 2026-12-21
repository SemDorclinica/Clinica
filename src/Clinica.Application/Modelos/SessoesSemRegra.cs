using System.Globalization;
using Clinica.Domain;

namespace Clinica.Application.Modelos;

/// <summary>
/// Sessões do mês de um convênio (e tipo) que o repasse não consegue pagar: nenhuma regra as alcança.
/// <see cref="PrimeiraSessao"/> é o dia da primeira delas, de onde a regra do atalho começa a valer (D83).
/// </summary>
public sealed record SessoesSemRegraDeConvenio(string ConvenioCodigo, string Convenio, TipoCodigo? Tipo, int Sessoes, DateOnly PrimeiraSessao);

/// <summary>Um médico com sessões sem regra no mês, por convênio e tipo.</summary>
public sealed record SessoesSemRegraDoMedico(int ProfissionalId, string Profissional, IReadOnlyList<SessoesSemRegraDeConvenio> Convenios);

/// <summary>
/// A conta da faixa "Sessões sem regra" da tela de Regras de repasse (Gestão, dez/2026). A fonte é o
/// repasse do mês pelo ATENDIMENTO (<see cref="LinhaDoRepasseDoMes.Itens"/>): cada item sem regra é uma
/// conta do item, e a sessão conta uma vez por grupo (médico, convênio e tipo), mesmo que tenha mais de
/// um código. Não fala de guia: a regra pergunta quanto o médico recebe por sessão. O item que só está na
/// lista pelo motivo (a sessão particular aguardando pagamento, D94) não conta como sem regra.
/// </summary>
public static class SessoesSemRegraNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static IReadOnlyList<SessoesSemRegraDoMedico> Agrupar(IEnumerable<LinhaDoRepasseDoMes> linhas)
        => linhas
            // A sessão sem profissional no horário não é regra que falta, é o horário (D38): fica na linha dela.
            .Where(l => !l.SemProfissional)
            .Select(l => new SessoesSemRegraDoMedico(l.ProfissionalId, l.Profissional,
                l.Itens.Where(i => i.Regra is null && i.Motivo is null)
                    .GroupBy(i => (i.ConvenioCodigo, i.Convenio, i.TipoCodigo))
                    .Select(g => new SessoesSemRegraDeConvenio(g.Key.ConvenioCodigo, g.Key.Convenio, g.Key.TipoCodigo,
                        g.Select(i => i.AtendimentoId).Distinct().Count(), g.Min(i => i.Data)))
                    .OrderBy(c => c.Convenio, StringComparer.Create(PtBr, true))
                    .ThenBy(c => c.Tipo?.ToString(), StringComparer.Ordinal)
                    .ToList()))
            .Where(m => m.Convenios.Count > 0)
            .OrderBy(m => m.Profissional, StringComparer.Create(PtBr, true))
            .ToList();

    /// <summary>"Amil · Consulta (3 sessões)". Sem tipo (particular), só o convênio.</summary>
    public static string Rotulo(SessoesSemRegraDeConvenio c)
        => $"{c.Convenio}{(c.Tipo is { } t ? $" · {RotulosEnum.De(t)}" : "")} "
           + $"({c.Sessoes.ToString(PtBr)} {(c.Sessoes == 1 ? "sessão" : "sessões")})";
}
