namespace Clinica.Ui.Blazor.Telas.CentroDeComando;

public enum GrupoDoPainel { Indicadores, Favoritos, Atalhos }

/// <summary>Somente recursos autorizados, nunca registros ou dados de pacientes.</summary>
public sealed record OpcaoDoPainel(GrupoDoPainel Grupo, string Chave, string Rotulo, bool Padrao = false);

/// <summary>Chaves na ordem de apresentação. Lista vazia é uma escolha explícita.</summary>
public sealed record PreferenciasDoPainel(
    IReadOnlyList<string> Indicadores,
    IReadOnlyList<string> Favoritos,
    IReadOnlyList<string> Atalhos)
{
    internal IReadOnlyList<string> DoGrupo(GrupoDoPainel grupo) => grupo switch
    {
        GrupoDoPainel.Indicadores => Indicadores,
        GrupoDoPainel.Favoritos => Favoritos,
        GrupoDoPainel.Atalhos => Atalhos,
        _ => throw new ArgumentOutOfRangeException(nameof(grupo))
    };
}
