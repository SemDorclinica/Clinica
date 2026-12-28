using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>O que a página Registros mostra de cada vez.</summary>
public enum TipoDeRegistro { Alteracoes, Documentos, Prontuarios }

/// <summary>
/// REGISTROS (21/12/2026): a página única de "quem fez o quê", "o que foi emitido" e "o que está guardado". Antes eram
/// três abas, com três permissões e três períodos. Aqui mora o que ela decide: quais filtros a pessoa vê (os MESMOS
/// bits das telas de antes) e o período que vale para as listas. Pura, com teste.
/// </summary>
public static class RegistrosDaClinica
{
    public static readonly IReadOnlyList<(TipoDeRegistro Tipo, string Rotulo, Permissao Requer)> Tipos =
    [
        (TipoDeRegistro.Alteracoes, "Alterações", Permissao.VerAuditoria),
        (TipoDeRegistro.Documentos, "Documentos emitidos", Permissao.VerDocumentos),
        (TipoDeRegistro.Prontuarios, "Prontuários", Permissao.VerAuditoria)
    ];

    /// <summary>Os filtros que esta pessoa alcança, na ordem da tela.</summary>
    public static IReadOnlyList<(TipoDeRegistro Tipo, string Rotulo)> Visiveis(Func<Permissao, bool> pode)
        => Tipos.Where(t => pode(t.Requer)).Select(t => (t.Tipo, t.Rotulo)).ToList();

    /// <summary>A guarda não tem período: ela responde por paciente e pela clínica inteira.</summary>
    public static bool UsaPeriodo(TipoDeRegistro tipo) => tipo != TipoDeRegistro.Prontuarios;

    /// <summary>O período de abertura: os últimos 30 dias.</summary>
    public static (DateOnly De, DateOnly Ate) Padrao(DateOnly hoje) => (hoje.AddDays(-29), hoje);

    /// <summary>
    /// A data que o campo mandou. Digitar o ano passa por 0002, 0020 e 0202 antes de 2026, e cada passo recarregaria a
    /// lista desde a Idade Média: ano anterior a 2000 é digitação em andamento e mantém o filtro que valia.
    /// </summary>
    public static DateOnly? DataDoFiltro(string? texto, DateOnly? atual)
        => !DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? null
            : d.Year < 2000 ? atual : d;

    /// <summary>
    /// As duas pontas preenchidas: em branco vale o padrão; "De" depois de "Até" é lido na ordem certa (a mesma regra da
    /// trilha de auditoria), nunca como período vazio.
    /// </summary>
    public static (DateOnly Inicio, DateOnly Fim) Intervalo(DateOnly? de, DateOnly? ate, DateOnly hoje)
    {
        var fim = ate ?? (de > hoje ? de.Value : hoje);
        var inicio = de ?? fim.AddDays(-29);
        return inicio <= fim ? (inicio, fim) : (fim, inicio);
    }
}
