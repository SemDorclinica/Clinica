using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a RECEPÇÃO faz com um papel que já saiu (decisão do dono, Rodada 2, 12/12/2026 —
/// itens R16-A3 e R17-A3 da homologação).
///
/// <list type="bullet">
/// <item><b>R16-A3</b> — a recepção cancela só o papel que ELA emitiu. Papel emitido por outro
/// usuário (a declaração que a médica emitiu em nome dela, por exemplo) ou assinado
/// digitalmente por outra pessoa é cancelado pelo gerente.</item>
/// <item><b>R17-A3</b> — a recepção VÊ e tira a 2ª via do orçamento que ela emitiu (pela tela
/// de Pacotes), mesmo sem o financeiro. Cancelar orçamento é do gerente.</item>
/// </list>
///
/// Por que é o PERFIL Recepção, e não um bit: a decisão foi sobre a função "recepção", e o
/// bit que a recepção tem para cancelar (<see cref="Permissao.EditarPaciente"/>) é o mesmo de
/// outros perfis. Cortar pelo bit tiraria capacidade de quem não estava em questão — o
/// profissional que cancela o próprio atestado, o financeiro que cancela o recibo. O
/// gerente não entra na regra (cancela tudo, como antes).
///
/// ⚠️ A regra mora AQUI e vale nas DUAS barreiras: a tela usa <see cref="RecusaCancelar"/>
/// para desligar o item do menu com a frase, e os serviços de cancelamento chamam
/// <see cref="ExigirCancelarClinico"/> e <see cref="ExigirCancelarFinanceiro"/>. Sem sessão
/// autenticada (testes, tablet) a regra não se aplica — quem decide ali é o bit.
/// </summary>
public static class PapeisDaRecepcao
{
    public const string EmitidoPorOutraPessoa =
        "Este papel foi emitido por outra pessoa. Quem cancela é o gerente — a recepção "
        + "cancela só o que ela mesma emitiu.";

    public const string AssinadoPorOutraPessoa =
        "Este papel foi assinado por outra pessoa. Quem cancela é o gerente.";

    public const string OrcamentoEDoGerente =
        "Cancelar orçamento é do gerente. A recepção vê e tira a 2ª via do orçamento que "
        + "emitiu.";

    /// <summary>A regra vale para esta sessão? Só a recepção logada.</summary>
    public static bool ValePara(SessaoUsuario sessao)
        => sessao.Autenticado && sessao.Perfil == PerfilAcesso.Recepcao;

    /// <summary>Foi esta pessoa que emitiu? Compara o login gravado na emissão, sem caixa.</summary>
    public static bool Emitiu(SessaoUsuario sessao, string? criadoPor)
        => sessao.Autenticado
           && !string.IsNullOrWhiteSpace(criadoPor)
           && string.Equals(criadoPor.Trim(), sessao.Login.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>É um orçamento? (pela chave do catálogo, a mesma que decide o acesso)</summary>
    public static bool EhOrcamento(FolhaEmitida folha)
        => CentralDocumentosService.Folha(folha.Chave)?.TipoFinanceiro == TipoDocumentoFinanceiro.Orcamento;

    /// <summary>
    /// Papel clínico: por que esta sessão NÃO cancela — <c>null</c> quando a regra deixa
    /// (o bit do tipo continua sendo conferido à parte, como sempre).
    /// </summary>
    public static string? RecusaCancelarClinico(
        SessaoUsuario sessao, string? criadoPor, bool assinado, int? assinadoPorUsuarioId)
    {
        if (!ValePara(sessao)) return null;
        if (!Emitiu(sessao, criadoPor)) return EmitidoPorOutraPessoa;
        if (assinado && assinadoPorUsuarioId != sessao.UsuarioId) return AssinadoPorOutraPessoa;
        return null;
    }

    /// <summary>Papel financeiro: a recepção não cancela orçamento.</summary>
    public static string? RecusaCancelarFinanceiro(SessaoUsuario sessao, TipoDocumentoFinanceiro tipo)
        => ValePara(sessao) && tipo == TipoDocumentoFinanceiro.Orcamento ? OrcamentoEDoGerente : null;

    /// <summary>A frase do item desligado no menu ⋯ da lista "o que já saiu".</summary>
    public static string? RecusaCancelar(SessaoUsuario sessao, FolhaEmitida folha)
    {
        if (folha.Cancelado) return null;
        return folha.Natureza switch
        {
            NaturezaFolha.Clinico => RecusaCancelarClinico(
                sessao, folha.CriadoPor, folha.Assinado, folha.AssinadoPorUsuarioId),
            NaturezaFolha.Financeiro when EhOrcamento(folha) =>
                RecusaCancelarFinanceiro(sessao, TipoDocumentoFinanceiro.Orcamento),
            _ => null
        };
    }

    /// <summary>A barreira do serviço — lança com a frase que a tela já mostrava.</summary>
    public static void ExigirCancelarClinico(SessaoUsuario sessao, DocumentoClinico documento)
    {
        if (RecusaCancelarClinico(sessao, documento.CriadoPor, documento.AssinaturaTipo is not null,
                documento.AssinadoPorUsuarioId) is { } recusa)
            throw new InvalidOperationException(recusa);
    }

    /// <summary>A barreira do serviço financeiro.</summary>
    public static void ExigirCancelarFinanceiro(SessaoUsuario sessao, TipoDocumentoFinanceiro tipo)
    {
        if (RecusaCancelarFinanceiro(sessao, tipo) is { } recusa)
            throw new InvalidOperationException(recusa);
    }

    /// <summary>
    /// R17-A3: o login cujos ORÇAMENTOS a lista mostra mesmo sem "Ver financeiro" — o de
    /// quem pode orçar (<see cref="PacotesNaTela.QuemVende"/>). <c>null</c> para quem não
    /// orça: nada muda para ele.
    /// </summary>
    public static string? OrcamentosProprios(SessaoUsuario sessao)
        => sessao.Autenticado && sessao.PodeAlgum(PacotesNaTela.QuemVende) ? sessao.Login : null;

    /// <summary>
    /// A 2ª via do orçamento próprio: quem orça e emitiu este orçamento. Quem já vê o
    /// financeiro continua pela regra do catálogo.
    /// </summary>
    public static bool TiraSegundaViaDoProprio(SessaoUsuario sessao, FolhaEmitida folha)
        => EhOrcamento(folha) && OrcamentosProprios(sessao) is not null && Emitiu(sessao, folha.CriadoPor);
}
