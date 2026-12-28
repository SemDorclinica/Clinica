namespace Clinica.Desktop.Shell.Modulos;

/// <summary>
/// As telas que saíram do SISTEMA INTEIRO (não só da Gestão v2, como as de
/// <see cref="NavegacaoGerenteV2.Substituidas"/>): a chave antiga, de um favorito, de uma preferência ou de um link
/// guardado, abre a tela que ficou com o assunto. Nenhum menu, aba ou busca oferece uma chave daqui.
/// Quem lê isto também é o <c>tools/gerar-catalogo-gestao-web.py</c>, que a grava nos dois catálogos da gestão web.
/// </summary>
public static class TelasRetiradas
{
    public static readonly IReadOnlyDictionary<string, string> Destinos = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // 22/12/2026: a Fila 360 (o antigo Acompanhamento de pacientes) saiu — "não iremos mais usar"
        // (docs/fila-360.md). Abre as Confirmações, do mesmo Relacionamento da Recepção.
        { "retorno-pacientes", "agenda-confirmacoes" }
    };
}
