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
