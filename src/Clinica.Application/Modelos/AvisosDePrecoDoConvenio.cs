using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// Os preços que FALTAM por convênio e tipo de guia (#15, 17/12/2026). Hoje só a Saúde Petrobras: a
/// clínica atende a Petrobras (Psiquiatria, Geriatria, Ginecologia e a Acupuntura faturada pela rotação)
/// e a tabela de preços dela está vazia. Sem preço NUNCA se inventa valor: a guia fica em "sem preço, a
/// apurar", fora do total da previsão, e a Mesa e a tela de preços dizem o que falta. Pura, com teste.
/// </summary>
public static class AvisosDePrecoDoConvenio
{
    public const string ConvenioPetrobras = "Petrobras";

    private static readonly (Especialidade Especialidade, string Nome)[] EspecialidadesDaConsulta =
    [
        (Especialidade.Psiquiatria, "Psiquiatria"),
        (Especialidade.Geriatria, "Geriatria"),
        (Especialidade.Ginecologia, "Ginecologia"),
    ];

    /// <summary>Uma frase por convênio e tipo de guia sem preço vigente hoje; vazio quando nada falta.</summary>
    public static IReadOnlyList<string> Montar(IEnumerable<PrecoConvenio> tabela, DateOnly hoje)
    {
        var ativos = tabela.Where(p => p.Ativo).ToList();
        var avisos = new List<string>();
        // D126: o nome do catálogo, o mesmo da lista Convênio, de Faltam na tabela, Prazos e Previsão.
        var nome = Clinica.Domain.Regras.CatalogoConvenios.Nome(ConvenioPetrobras);

        var semConsulta = EspecialidadesDaConsulta
            .Where(e => PrecoConvenioService.Escolher(ativos, ConvenioPetrobras, TipoCodigo.ConsultaEspecialidade, hoje, e.Especialidade) is null)
            .Select(e => e.Nome)
            .ToList();
        if (semConsulta.Count > 0)
            avisos.Add($"{nome} · Consulta de Especialidade ({string.Join(", ", semConsulta)}): preço não cadastrado "
                       + "(TUSS 10101012; a especialidade vai pelo CBO do profissional).");

        if (PrecoConvenioService.Escolher(ativos, ConvenioPetrobras, TipoCodigo.Acupuntura, hoje) is null)
            avisos.Add($"{nome} · Acupuntura: a apurar. Ela é faturada pela regra própria da {nome}, sem código TUSS próprio, "
                       + "e o preço não está cadastrado.");

        return avisos;
    }
}
