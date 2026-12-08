using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O ATENDIMENTO DE INFERTILIDADE no agendamento (nov/2026 — pedido da direção: "cadastrar o
/// marido para consulta, atendimento de infertilidade, e sinalizar na guia de quem vai passar:
/// geriatria ou psiquiatria. Isso tem que estar sinalizado no sistema para a gente saber para
/// onde está lançando e ficar rastreável — já no agendamento").
///
/// O que esta classe decide: quais guias internas podem ser escolhidas, quando a escolha é
/// obrigatória e o que as telas ESCREVEM. É classificação INTERNA (controle, relatório,
/// separação de repasse): nada daqui entra em regra de guia do convênio — ver o aviso em
/// <see cref="Agendamento.InfertilidadeGuiaDe"/>.
/// </summary>
public static class InfertilidadeNaTela
{
    public const string Rotulo = "Infertilidade ou suplementação";

    /// <summary>
    /// A consulta é de INFERTILIDADE? É o tipo de atendimento (a especialidade da consulta) que
    /// pede a guia interna — uma porta só: quem escolhe "Infertilidade" no que foi pedido já
    /// disse o que é, e a tela só pergunta onde lançar.
    /// </summary>
    /// <remarks>
    /// Dez/2026 (direção, desenho do casal v2.3): quem decide é o CATÁLOGO — a marca "Pede a guia
    /// interna" do tipo de atendimento, em Configurações › Especialidades. Os dois códigos fixos
    /// (Infertilidade e Suplementação para gestante) só valem quando o catálogo não conhece o
    /// código (cache ainda vazio): a migration e o <c>ListarAsync</c> já os gravam marcados.
    /// </remarks>
    public static bool EhInfertilidade(bool ehConsulta, string? especialidadeCodigo)
    {
        if (!ehConsulta || string.IsNullOrWhiteSpace(especialidadeCodigo)) return false;
        if (CatalogoEspecialidades.Buscar(especialidadeCodigo) is { } entrada) return entrada.PedeGuiaInterna;
        return EhCodigoFixo(especialidadeCodigo);
    }

    private static bool EhCodigoFixo(string especialidadeCodigo)
        => string.Equals(especialidadeCodigo, Clinica.Application.Servicos.EspecialidadeCatalogoService.CodigoInfertilidade, StringComparison.OrdinalIgnoreCase)
           // dez/2026 (direção): a suplementação para gestante também diz em qual guia é lançada.
           || string.Equals(especialidadeCodigo, Clinica.Application.Servicos.EspecialidadeCatalogoService.CodigoSuplementacaoGestante, StringComparison.OrdinalIgnoreCase);
    public const string RotuloDaGuia = "Lançar na guia de";
    public const string Dica = "Controle interno: diz em qual guia este atendimento é lançado, para o relatório e o repasse.";

    /// <summary>
    /// As guias internas em que o atendimento pode ser lançado. Dez/2026 (direção): infertilidade
    /// e suplementação são lançadas na guia de GINECOLOGIA — ela vem primeiro e já vem escolhida.
    /// Geriatria e psiquiatria (as de nov/2026) continuam na lista. Códigos do catálogo.
    /// </summary>
    public static readonly IReadOnlyList<string> Guias =
        [nameof(Especialidade.Ginecologia), nameof(Especialidade.Geriatria), nameof(Especialidade.Psiquiatria)];

    /// <summary>A guia que já vem escolhida na tela: ginecologia.</summary>
    public const string GuiaPadrao = nameof(Especialidade.Ginecologia);

    /// <summary>
    /// A guia que a tela mostra ESCOLHIDA ao abrir. Dez/2026 (direção): a guia padrão do tipo de
    /// atendimento só vale para paciente MULHER; homem (e ficha sem paciente ainda) vê "Escolha
    /// a guia". Devolve <c>""</c> — NUNCA nulo — quando não há escolha: nulo é "não é
    /// infertilidade" em <see cref="Normalizar"/>, e gravaria o atendimento sem a guia.
    /// </summary>
    public static string GuiaInicial(string? especialidadeCodigo, Sexo? sexo)
    {
        if (sexo != Sexo.Feminino || string.IsNullOrWhiteSpace(especialidadeCodigo)) return string.Empty;
        var padrao = CatalogoEspecialidades.Buscar(especialidadeCodigo) is { } entrada
            ? entrada.GuiaInternaPadrao
            : EhCodigoFixo(especialidadeCodigo) ? GuiaPadrao : null;
        return Guias.FirstOrDefault(g => string.Equals(g, padrao?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
    }

    /// <summary>As opções do seletor, com o nome que a clínica deu a cada especialidade.</summary>
    public static IReadOnlyList<(string Codigo, string Nome)> Opcoes
        => Guias.Select(g => (g, CatalogoEspecialidades.Nome(g))).ToList();

    /// <summary>
    /// O que vai para a coluna: o código normalizado, ou nulo quando não é infertilidade.
    /// Marcou infertilidade e não disse a guia → recusa, com a frase que diz o que falta:
    /// o pedido é justamente saber PARA ONDE foi lançado.
    /// </summary>
    public static string? Normalizar(bool infertilidade, string? guiaDe)
    {
        if (!infertilidade) return null;
        var escolhida = Guias.FirstOrDefault(g => string.Equals(g, guiaDe?.Trim(), StringComparison.OrdinalIgnoreCase));
        return escolhida ?? throw new InvalidOperationException(RecusaSemGuia);
    }

    /// <summary>
    /// O rótulo do seletor, ACIMA dele como nos outros campos (QA do Design, dez/2026): "Classificar como" no particular,
    /// "Lançar na guia de" pelo plano. A dica embaixo diz que é a infertilidade e que é controle interno. Mora aqui, com
    /// teste: no Razor, o ".ToLowerInvariant()" depois de @( ) chegou a sair como TEXTO na tela (bateria da Jade).
    /// </summary>
    public static string Cabecalho(bool particular) => particular ? CasalNaTela.ClassificarComo : RotuloDaGuia;

    public static string RecusaSemGuia
        => $"Infertilidade ou suplementação: escolha em qual guia o atendimento é lançado ({string.Join(", ", Opcoes.Select(o => o.Nome))}).";

    /// <summary>
    /// "Lançado na guia de Ginecologia" — o selo da agenda; nulo quando não é. No PARTICULAR não há guia, e o selo
    /// diz "Classificado como Ginecologia" (QA do Design, dez/2026): é a mesma classificação, para relatório e repasse.
    /// </summary>
    public static string? Selo(string? guiaDe, bool particular = false)
        => string.IsNullOrWhiteSpace(guiaDe) ? null
            : particular ? $"Classificado como {CatalogoEspecialidades.Nome(guiaDe)}"
            : $"Lançado na guia de {CatalogoEspecialidades.Nome(guiaDe)}";

    /// <summary>A dica do selo: o que ele quer dizer, e que é interno.</summary>
    public static string? DicaDoSelo(string? guiaDe, bool particular = false)
        => string.IsNullOrWhiteSpace(guiaDe) ? null
            : particular ? $"Atendimento particular de infertilidade ou suplementação, classificado como {CatalogoEspecialidades.Nome(guiaDe)} — não há guia de convênio; é controle interno, para relatório e repasse."
            : $"Atendimento de infertilidade ou suplementação lançado na guia de {CatalogoEspecialidades.Nome(guiaDe)} — controle interno, para relatório e repasse.";
}
