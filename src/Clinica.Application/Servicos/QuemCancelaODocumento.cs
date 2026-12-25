using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Quem cancela um documento clínico já emitido, e quem o assina (homologação do PR 108,
/// 19/12/2026 — D26 e D27): cancela quem o emitiu, o profissional do documento ou a chefia.
///
/// <para>
/// É o princípio 2 de <c>docs/permissoes-por-perfil.md</c>: o ato apaga o trabalho de outra
/// pessoa, então é da chefia. O bit do tipo (<see cref="CentralDocumentosService.AcessoParaEmitir"/>)
/// continua sendo conferido à parte: esta regra só diz DE QUEM é o documento.
/// </para>
/// <list type="bullet">
/// <item>O gerente (a direção, inclusive o médico que também é gerente geral) cancela tudo, como antes.</item>
/// <item>A recepção segue a regra dela (<see cref="PapeisDaRecepcao.RecusaCancelarClinico"/>): só o que ela emitiu.</item>
/// <item>Os outros perfis cancelam o que emitiram (o login gravado na emissão) e o documento em
/// nome deles (o profissional vinculado ao login), como a receita que o gerente emitiu para a médica.</item>
/// </list>
///
/// ⚠️ Vale nas DUAS barreiras: a tela lê <see cref="Recusa(SessaoUsuario, string?, int?, bool, int?)"/>
/// para desligar o item do menu com a frase, e <see cref="DocumentoClinicoService.CancelarAsync"/>
/// chama <see cref="Exigir"/>. Sem sessão autenticada (testes, tablet) a regra não se aplica —
/// quem decide ali é o bit.
/// </summary>
public static class QuemCancelaODocumento
{
    public const string EmitidoPorOutraPessoa =
        "Este documento foi emitido por outra pessoa. Quem cancela é quem o emitiu ou o gerente.";

    /// <summary>Por que esta sessão NÃO cancela o documento — <c>null</c> quando a regra deixa.</summary>
    public static string? Recusa(
        SessaoUsuario sessao, string? criadoPor, int? profissionalId, bool assinado, int? assinadoPorUsuarioId)
    {
        if (!sessao.Autenticado || sessao.Perfil == PerfilAcesso.Gerente) return null;
        if (PapeisDaRecepcao.ValePara(sessao))
            return PapeisDaRecepcao.RecusaCancelarClinico(sessao, criadoPor, assinado, assinadoPorUsuarioId);
        if (PapeisDaRecepcao.Emitiu(sessao, criadoPor) || EDoProfissional(sessao, profissionalId)) return null;
        return EmitidoPorOutraPessoa;
    }

    public static string? Recusa(SessaoUsuario sessao, DocumentoClinico documento)
        => Recusa(sessao, documento.CriadoPor, documento.ProfissionalId,
            documento.AssinaturaTipo is not null, documento.AssinadoPorUsuarioId);

    /// <summary>A barreira do serviço — lança com a frase que a tela já mostrava.</summary>
    public static void Exigir(SessaoUsuario sessao, DocumentoClinico documento)
    {
        if (Recusa(sessao, documento) is { } recusa)
            throw new InvalidOperationException(recusa);
    }

    /// <summary>
    /// D27: o Assinar só aparece para o profissional do documento — a assinatura é dele, e o
    /// servidor recusaria depois. Vale também para o gerente: ele cancela, mas não assina por outro.
    /// </summary>
    public static bool Assina(SessaoUsuario sessao, int? profissionalId) => EDoProfissional(sessao, profissionalId);

    /// <summary>
    /// D173: o menu do documento oferece Cancelar só a quem o serviço deixa cancelar — o bit do
    /// tipo e esta regra, juntos. É o que o aplicativo Windows (<c>DocumentoNaTela</c>) e a
    /// gestão web leem, para o menu não oferecer o que a recusa desfaria depois do motivo digitado.
    /// </summary>
    public static bool OfereceCancelar(
        SessaoUsuario sessao, TipoDocumentoClinico tipo, bool cancelado,
        string? criadoPor, int? profissionalId, bool assinado, int? assinadoPorUsuarioId)
        => !cancelado && sessao.PodeAlgum(CentralDocumentosService.AcessoParaEmitir(tipo))
           && Recusa(sessao, criadoPor, profissionalId, assinado, assinadoPorUsuarioId) is null;

    /// <summary>
    /// D173: Assinar só aparece no documento que ainda se assina, para quem tem o bit do tipo e
    /// é o profissional do documento (D27).
    /// </summary>
    public static bool OfereceAssinar(
        SessaoUsuario sessao, TipoDocumentoClinico tipo, bool cancelado, bool assinado, int? profissionalId)
        => Clinica.Application.Modelos.AssinaturaDeDocumentoNaTela.PodeAssinar(tipo, cancelado, assinado)
           && sessao.PodeAlgum(CentralDocumentosService.AcessoParaEmitir(tipo))
           && Assina(sessao, profissionalId);

    private static bool EDoProfissional(SessaoUsuario sessao, int? profissionalId)
        => sessao.Autenticado && sessao.ProfissionalId is { } meu && meu == profissionalId;
}
