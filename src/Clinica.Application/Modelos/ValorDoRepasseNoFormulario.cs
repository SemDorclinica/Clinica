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
    /// O que paga a consulta da especialidade SEM valor próprio (D225: a dica dizia "segue 40,00" quando a exceção da
    /// Petrobras pagava 80,00). Quem responde é a própria escolha da regra do repasse, a mesma da conta da linha
    /// (<see cref="ContaDoPrecoERepasse.Regra"/>), sobre as <paramref name="regras"/> com o que já está digitado: se a escolha
    /// mudar, a dica muda junto. O convênio só aparece quando paga diferente do padrão.
    /// </summary>
    public static EspecialidadeEmBranco EmBranco(int profissionalId, DateOnly dia, IReadOnlyList<RegraRepasse> regras,
        IEnumerable<(string Codigo, string Nome)> convenios)
    {
        const TipoCodigo tipo = TipoCodigo.ConsultaEspecialidade;
        var nomes = convenios.ToList();
        var padrao = RegraDoRepasse.EscolherRegra(regras, profissionalId, dia, [], tipo, null);
        var valorPadrao = padrao is null ? null : ValoresDoRepasseNaTela.Curto(padrao);
        var excecoes = regras
            .Where(r => r.ProfissionalId == profissionalId && !string.IsNullOrWhiteSpace(r.ConvenioCodigo))
            .Select(r => r.ConvenioCodigo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => (Nome: Nome(c), Regra: ContaDoPrecoERepasse.Regra(c, tipo, null, dia, regras, profissionalId)))
            .Where(x => x.Regra is not null && ValoresDoRepasseNaTela.Curto(x.Regra) != valorPadrao)
            .OrderBy(x => x.Nome, StringComparer.Create(PtBr, true))
            .Select(x => $"{x.Nome} {ValoresDoRepasseNaTela.Curto(x.Regra!)}")
            .ToList();
        // De onde vem o padrão: a coluna Consulta, a gravada antes da lista ou a regra antiga, sem tipo.
        var origem = padrao?.TipoGuia switch
        {
            tipo => $"o valor de {ValoresDoRepasseNaTela.QualquerEspecialidade}",
            null when padrao is not null => "a regra antiga",
            _ => "o valor padrão da consulta"
        };
        var segue = (valorPadrao, excecoes.Count) switch
        {
            (null, 0) => origem,
            (null, _) => $"os valores por convênio: {Lista(excecoes)}. Os outros ficam sem valor",
            (_, 0) => $"{origem} ({valorPadrao})",
            _ => $"{origem} ({valorPadrao}), menos nos convênios com valor próprio: {Lista(excecoes)}"
        };
        return new EspecialidadeEmBranco(
            $"Um valor por especialidade, para todos os convênios e o particular. Em branco, a consulta da especialidade segue {segue}.",
            // O campo é estreito: com exceção ele não promete um valor só, e a frase de cima diz quais são.
            valorPadrao is not null && excecoes.Count == 0 ? $"segue {valorPadrao}" : excecoes.Count > 0 ? "por convênio" : "segue a consulta");

        string Nome(string codigo) => ContaDoPrecoERepasse.EhParticular(codigo) ? RegraDoRepasse.NomeParticular
            : nomes.FirstOrDefault(c => string.Equals(c.Codigo, codigo, StringComparison.OrdinalIgnoreCase)).Nome ?? CatalogoConvenios.NomeOuCodigo(codigo);
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"Amil 65,00, Petrobras 80,00 e Sul América 72,00".</summary>
    private static string Lista(IReadOnlyList<string> itens)
        => itens.Count < 2 ? string.Concat(itens) : $"{string.Join(", ", itens.Take(itens.Count - 1))} e {itens[^1]}";
}
