using Clinica.Application.Tablet;

namespace Clinica.Assinaturas.Api;

/// <summary>
/// O corpo JSON do erro do portal: <c>{ erro }</c>. D165: no conflito de versão da evolução vai também
/// <c>versaoAtual</c> — a evolução gravada agora noutro acesso —, para o posto mostrar a versão atual ao lado
/// do texto de quem tentou salvar, em vez de só dizer "confira a versão atual" sem onde conferir.
/// </summary>
public static class CorpoDoErroTablet
{
    public static object De(string erro, Exception e)
        => e is ConflitoClinicoTablet { VersaoAtual: { } atual } ? new { erro, versaoAtual = atual } : new { erro };
}
