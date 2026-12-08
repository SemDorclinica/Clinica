namespace Clinica.Domain.Entities;

/// <summary>
/// Catálogo de especialidades de consulta selecionáveis na consulta avulsa (dado, não código).
/// Inclui as embutidas (semeadas) e permite adicionar novas — a especialidade é um rótulo que
/// discrimina a consulta nos relatórios. A rotação da Petrobras continua usando apenas as
/// especialidades embutidas dela (Psiquiatria/Geriatria/Ginecologia), que não podem ser excluídas.
/// </summary>
public class EspecialidadeCadastro
{
    /// <summary>Código único (chave). Para as embutidas, é o nome do enum (ex.: "ClinicaDaDor").</summary>
    public string Codigo { get; set; } = string.Empty;

    /// <summary>Nome exibido nas telas e relatórios.</summary>
    public string Nome { get; set; } = string.Empty;

    /// <summary>Disponível para novos lançamentos. Inativa some das listas; o histórico é preservado.</summary>
    public bool Ativo { get; set; } = true;

    /// <summary>
    /// Este tipo de atendimento pede a GUIA INTERNA (em qual guia é lançado — controle interno,
    /// relatório e repasse). Dez/2026 (direção): deixou de ser código fixo e virou dado do
    /// catálogo; Infertilidade e Suplementação para gestante já vêm marcadas pela migration.
    /// </summary>
    public bool PedeGuiaInterna { get; set; }

    /// <summary>
    /// A guia interna que já vem escolhida para PACIENTE MULHER (código do catálogo, ex.:
    /// "Ginecologia"). Nulo = a tela pede "Escolha a guia". Homem sempre escolhe.
    /// </summary>
    public string? GuiaInternaPadrao { get; set; }

    /// <summary>
    /// Este tipo de atendimento pode ser marcado para o CASAL (uma entrada só, no titular).
    /// A coluna chega agora; a tela só mostra a opção quando a fatia do casal entrar.
    /// </summary>
    public bool AceitaCasal { get; set; }
}
