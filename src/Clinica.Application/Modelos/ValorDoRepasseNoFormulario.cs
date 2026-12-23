using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que a consulta de uma especialidade em branco paga, dito duas vezes no formulário: a frase no topo da lista e o texto
/// de fundo do campo (<see cref="ValorDoRepasseNoFormulario.EmBranco"/>).
/// </summary>
public sealed record EspecialidadeEmBranco(string Aviso, string NoCampo);

/// <summary>
/// As frases do formulário do valor do repasse (<c>ValorDoRepasseForm</c>): o que ele recusa e o que ele explica sobre o
/// campo em branco. Ficam aqui, puras e com teste (<c>ValorDoRepasseNoFormularioTests</c>); o Razor só as mostra.
/// </summary>
public static class ValorDoRepasseNoFormulario
{
    /// <summary>
    /// A recusa do número que não se lê, pelo nome do campo (D214: saía "Informe o valor de valor padrão").
    /// <paramref name="deQuem"/> nulo é o valor padrão da célula; senão, o convênio ou a especialidade ("Petrobras",
    /// "Amil, Psiquiatria").
    /// </summary>
    public static string Recusa(string? deQuem, bool emPercentual)
    {
        var campo = (emPercentual ? "o percentual " : "o valor ") + (deQuem is null ? "padrão" : $"de {deQuem}");
        return emPercentual
            ? $"Informe {campo}, maior que 0 e até 100 (ex.: 35)."
            : $"Informe {campo} em reais e centavos (ex.: 80,00).";
    }

    /// <summary>
    /// A quem a gravada antes da lista ("Qualquer especialidade") vale. O tipo "consulta de especialidade" só sai da acupuntura
    /// que o convênio paga assim (<c>RegraPetrobras</c>); a consulta marcada com a especialidade é do tipo Consulta em todos os
    /// convênios (<c>RegraConsultaAvulsa</c>) e no particular.
    /// </summary>
    public const string DicaDaQualquerEspecialidade =
        "Gravado antes de haver a lista: vale só para a acupuntura que o convênio paga como consulta de especialidade (a da Petrobras), "
        + "sem valor próprio. A consulta com a especialidade, de convênio ou particular, segue o valor de Consulta. Apague o valor para tirá-lo.";

    /// <summary>
    /// O que paga a consulta da especialidade SEM valor próprio (D225: a dica dizia "segue 40,00" quando a exceção da
    /// Petrobras pagava 80,00). Quem responde é a própria escolha da regra do repasse, a mesma da conta da linha
    /// (<see cref="ContaDoPrecoERepasse.Regra"/>), sobre as <paramref name="regras"/> com o que já está digitado: se a escolha
    /// mudar, a dica muda junto. O convênio só aparece quando paga diferente do padrão.
    /// D239: com a gravada antes da lista, os dois tipos de consulta pagam por regras diferentes, e a dica diz os dois.
    /// </summary>
    public static EspecialidadeEmBranco EmBranco(int profissionalId, DateOnly dia, IReadOnlyList<RegraRepasse> regras,
        IEnumerable<(string Codigo, string Nome)> convenios)
    {
        var nomes = convenios.ToList();
        const string inicio = "Um valor por especialidade, para todos os convênios e o particular. Em branco, a ";
        var temQualquer = regras.Any(r => r.ProfissionalId == profissionalId && r.TipoGuia == TipoCodigo.ConsultaEspecialidade
                                          && string.IsNullOrWhiteSpace(r.EspecialidadeCodigo) && r.VigenteEm(dia));
        var (segue, unico, porConvenio) = Segue(TipoCodigo.ConsultaEspecialidade, comParticular: !temQualquer);
        if (!temQualquer)
            // O campo é estreito: com exceção ele não promete um valor só, e a frase de cima diz quais são.
            return new EspecialidadeEmBranco($"{inicio}consulta da especialidade segue {segue}.",
                unico is not null ? $"segue {unico}" : porConvenio ? "por convênio" : "segue a consulta");

        var consulta = Segue(TipoCodigo.Consulta, comParticular: true);
        return new EspecialidadeEmBranco(
            $"{inicio}acupuntura que o convênio paga como consulta de especialidade (a da Petrobras) segue {segue}. "
            + $"A consulta com a especialidade, de convênio ou particular, segue {consulta.Texto}.",
            unico is not null && unico == consulta.Unico ? $"segue {unico}" : "por convênio");

        // A frase do que um tipo de consulta paga, o valor quando ele é um só e se há convênio com valor próprio.
        (string Texto, string? Unico, bool PorConvenio) Segue(TipoCodigo tipo, bool comParticular)
        {
            var padrao = RegraDoRepasse.EscolherRegra(regras, profissionalId, dia, [], tipo, null);
            var valorPadrao = padrao is null ? null : ValoresDoRepasseNaTela.Curto(padrao);
            var excecoes = regras
                .Where(r => r.ProfissionalId == profissionalId && !string.IsNullOrWhiteSpace(r.ConvenioCodigo))
                .Select(r => r.ConvenioCodigo!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(c => comParticular || !ContaDoPrecoERepasse.EhParticular(c))
                .Select(c => (Nome: Nome(c), Regra: ContaDoPrecoERepasse.Regra(c, tipo, null, dia, regras, profissionalId)))
                .Where(x => x.Regra is not null && ValoresDoRepasseNaTela.Curto(x.Regra) != valorPadrao)
                .OrderBy(x => x.Nome, StringComparer.Create(PtBr, true))
                .Select(x => $"{x.Nome} {ValoresDoRepasseNaTela.Curto(x.Regra!)}")
                .ToList();
            // De onde vem o padrão: a coluna Consulta, a gravada antes da lista ou a regra antiga, sem tipo.
            var origem = padrao?.TipoGuia switch
            {
                TipoCodigo.ConsultaEspecialidade => $"o valor de {ValoresDoRepasseNaTela.QualquerEspecialidade}",
                null when padrao is not null => "a regra antiga",
                _ => "o valor padrão da consulta"
            };
            var texto = (valorPadrao, excecoes.Count) switch
            {
                (null, 0) => origem,
                (null, _) => $"os valores por convênio: {Lista(excecoes)}. Os outros ficam sem valor",
                (_, 0) => $"{origem} ({valorPadrao})",
                _ => $"{origem} ({valorPadrao}), menos nos convênios com valor próprio: {Lista(excecoes)}"
            };
            return (texto, excecoes.Count == 0 ? valorPadrao : null, excecoes.Count > 0);
        }

        string Nome(string codigo) => ContaDoPrecoERepasse.EhParticular(codigo) ? RegraDoRepasse.NomeParticular
            : nomes.FirstOrDefault(c => string.Equals(c.Codigo, codigo, StringComparison.OrdinalIgnoreCase)).Nome ?? CatalogoConvenios.NomeOuCodigo(codigo);
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"Amil 65,00, Petrobras 80,00 e Sul América 72,00".</summary>
    private static string Lista(IReadOnlyList<string> itens)
        => itens.Count < 2 ? string.Concat(itens) : $"{string.Join(", ", itens.Take(itens.Count - 1))} e {itens[^1]}";
}
