using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Ui.Blazor.Hospedagem;

/// <summary>
/// O que a central de Documentos (Blazor, out/2026) pede ao aplicativo e que continua WPF: os
/// atos do documento clínico já emitido (a coleta do termo virou formulário Blazor em out/2026 —
/// <see cref="ColetaDeTermoNaPagina"/>; e o "Assinar" das telas Blazor passa por
/// <see cref="IAssinaturaNaTela"/>)
/// (<c>AcoesDoDocumento</c> — 2ª via, assinar com e-CPF, enviar, renovar o link, tirar do ar,
/// cancelar).
///
/// O papel ESCRITO (receita, atestado, laudo, declaração, pedido de exame), a NOVA VERSÃO do
/// laudo e o orçamento livre deixaram de ser janela WPF (out/2026): são formulários Blazor que a
/// tela abre dentro dela mesma — e por isso não passam mais por aqui.
///
/// Reescrever qualquer um deles aqui seria a segunda definição — e assinar é a área
/// congelada do SafeID. A implementação WPF (<c>DocumentosNoAplicativoWpf</c>) chama EXATAMENTE
/// o que o <c>DocumentosViewModel</c> chamava; onde ela não existe (a prévia, os testes) vale
/// <see cref="DocumentosDaRecepcaoIndisponiveis"/>, e a tela DIZ que a ação é do aplicativo.
///
/// A primeira barreira de permissão é da tela; janela e ato conferem de novo, como sempre.
/// </summary>
public interface IDocumentosDaRecepcao
{
    /// <summary>Falso onde as janelas não existem: a tela avisa em vez de abrir nada.</summary>
    bool Disponivel { get; }

    /// <summary>O Caixa está aberto neste aplicativo — o recibo nasce de um lançamento dele.</summary>
    bool CaixaNesteAplicativo { get; }


    /// <summary>Os atos que a linha oferece — a mesma resolução das outras portas (estado E bit do tipo).</summary>
    AtosDoDocumento Atos(DocumentoEmitido doc);

    /// <summary>
    /// Executa um dos atos sobre o documento clínico. A <see cref="AtoDoDocumento.NovaVersao"/> não
    /// chega aqui: a tela a abre no <c>DocumentoForm</c>.
    /// <para>
    /// As perguntas dos atos destrutivos são da TELA, em HTML (<c>Dialogos</c>), e chegam prontas:
    /// <see cref="AtoDoDocumento.Cancelar"/> recebe o <paramref name="motivo"/> (obrigatório — nulo ou em
    /// branco é desistência e não grava) e <see cref="AtoDoDocumento.TirarDoAr"/> já foi confirmado. Sem
    /// motivo, a ponte que ainda pergunta por conta própria (a da Gestão web) faz a pergunta dela.
    /// </para>
    /// </summary>
    Task<ResultadoDoAto> ExecutarAsync(AtoDoDocumento ato, DocumentoEmitido doc, string? motivo = null);
}

/// <summary>
/// Um documento CLÍNICO já emitido, como os atos precisam vê-lo. Quem emitiu, o profissional e
/// quem assinou (D26 e D27, 19/12/2026) são o que <see cref="QuemCancelaODocumento"/> lê para
/// decidir o Cancelar e o Assinar; opcionais, para nenhum chamador existente precisar mudar.
/// </summary>
public sealed record DocumentoEmitido(
    int DocumentoId, int? PacienteId, string Numero, TipoDocumentoClinico Tipo, string Rotulo,
    bool Cancelado, bool Assinado, bool LinkNoAr, bool JaTeveLink,
    string? CriadoPor = null, int? ProfissionalId = null, int? AssinadoPorUsuarioId = null)
{
    /// <summary>A linha da lista, quando ela é de um documento clínico do catálogo.</summary>
    public static DocumentoEmitido? De(FolhaEmitida e, DateOnly hoje)
    {
        if (e.Natureza != NaturezaFolha.Clinico) return null;
        if (CentralDocumentosService.Folha(e.Chave)?.TipoClinico is not { } tipo) return null;
        return new DocumentoEmitido(e.DocumentoId, e.PacienteId, e.Numero, tipo, e.FolhaRotulo,
            e.Cancelado, e.Assinado, e.PublicadoAte is { } ate && ate >= hoje, e.JaTeveLink,
            e.CriadoPor, e.ProfissionalId, e.AssinadoPorUsuarioId);
    }

    /// <summary>O documento recém-emitido (montada do prontuário), para a 2ª via sem esperar a lista.</summary>
    public static DocumentoEmitido De(DocumentoClinico d, string rotulo, DateOnly hoje) => new(
        d.Id, d.PacienteId, d.Numero, d.Tipo, rotulo, d.Cancelado, d.AssinadoEletronicamente,
        d.LinkNoAr(hoje), !string.IsNullOrWhiteSpace(d.TokenPublicacao),
        d.CriadoPor, d.ProfissionalId, d.AssinadoPorUsuarioId);

    /// <summary>Por que esta sessão não cancela o documento (D26) — nulo quando a regra deixa.</summary>
    public string? RecusaCancelar(SessaoUsuario sessao)
        => QuemCancelaODocumento.Recusa(sessao, CriadoPor, ProfissionalId, Assinado, AssinadoPorUsuarioId);

    /// <summary>
    /// D172: "Alterar (emitir nova versão)" CANCELA o anterior, então só aparece para quem o
    /// cancela (o estado, o bit do tipo e a regra do D26) — a mesma pergunta do serviço.
    /// </summary>
    public bool OfereceNovaVersao(SessaoUsuario sessao)
        => TipoDocumentoInfo.PermiteNovaVersao(Tipo) && PacienteId is not null
           && QuemCancelaODocumento.OfereceCancelar(sessao, Tipo, Cancelado, CriadoPor, ProfissionalId, Assinado, AssinadoPorUsuarioId);
}

public enum AtoDoDocumento { SegundaVia, NovaVersao, Assinar, Enviar, RenovarLink, TirarDoAr, Cancelar }

/// <summary>Os atos que a linha oferece, na ordem do menu "⋯".</summary>
public sealed record AtosDoDocumento(
    bool NovaVersao, bool Assinar, bool Enviar, bool RenovarLink, bool TirarDoAr, bool Cancelar)
{
    /// <summary>A 2ª via está SEMPRE no menu — "⋯" que abre vazio é o botão que não faz nada.</summary>
    public IEnumerable<AtoDoDocumento> NoMenu()
    {
        yield return AtoDoDocumento.SegundaVia;
        if (NovaVersao) yield return AtoDoDocumento.NovaVersao;
        if (Assinar) yield return AtoDoDocumento.Assinar;
        if (Enviar) yield return AtoDoDocumento.Enviar;
        if (RenovarLink) yield return AtoDoDocumento.RenovarLink;
        if (TirarDoAr) yield return AtoDoDocumento.TirarDoAr;
        if (Cancelar) yield return AtoDoDocumento.Cancelar;
    }

    /// <summary>Os rótulos do menu — os MESMOS do <c>MenuDoDocumento</c> do shell.</summary>
    public static string Rotulo(AtoDoDocumento a) => a switch
    {
        AtoDoDocumento.SegundaVia => "Imprimir a 2ª via",
        AtoDoDocumento.NovaVersao => "Alterar (emitir nova versão)…",
        AtoDoDocumento.Assinar => "Assinar (SafeID ou A1)…",
        AtoDoDocumento.Enviar => "Enviar ao paciente…",
        AtoDoDocumento.RenovarLink => "Renovar o link",
        AtoDoDocumento.TirarDoAr => "Tirar do ar",
        _ => "Cancelar o documento…"
    };
}

/// <summary>
/// O que o ato fez. <c>Mudou</c> = a lista precisa ser relida; <c>Silencioso</c> = a pessoa
/// desistiu num diálogo e a tela não mexe em mensagem nenhuma.
/// </summary>
public sealed record ResultadoDoAto(bool Mudou = false, string? Frase = null, bool EhErro = false, bool Silencioso = false)
{
    public static readonly ResultadoDoAto Indisponivel = new(Frase:
        "Esta ação é do aplicativo da Recepção — abra o Documentos no aplicativo instalado.", EhErro: true);

    /// <summary>
    /// A lista precisa ser relida: o ato mudou algo OU foi recusado (homologação 11/12, R25-D1). A
    /// recusa quase sempre quer dizer que OUTRA aba mudou o documento antes ("Este documento já foi
    /// cancelado.") — reler mostra a situação nova em vez de deixar a linha dizendo "Válida".
    /// </summary>
    public bool PedeReler => Mudou || EhErro;
}

/// <summary>Onde não há janelas WPF (a prévia, os testes): tudo responde "não disponível", e a tela diz.</summary>
public sealed class DocumentosDaRecepcaoIndisponiveis : IDocumentosDaRecepcao
{
    public static readonly DocumentosDaRecepcaoIndisponiveis Instancia = new();

    public bool Disponivel => false;

    /// <summary>Verdadeiro: quem responde se o Caixa existe é o <c>Host.NavegarAsync</c>, que a prévia já simula.</summary>
    public bool CaixaNesteAplicativo => true;


    /// <summary>
    /// A nova versão do laudo (Blazor, a tela a abre) e o cancelamento são oferecidos — pelo
    /// estado E pelo bit do tipo, a mesma resolução do <c>DocumentoNaTela</c> do shell; o
    /// cancelamento, também por quem é o documento (D26).
    /// </summary>
    public AtosDoDocumento Atos(DocumentoEmitido doc)
    {
        var pode = SessaoUsuario.Atual.PodeAlgum(CentralDocumentosService.AcessoParaEmitir(doc.Tipo));
        return new(doc.OfereceNovaVersao(SessaoUsuario.Atual),
            false, false, false, false, !doc.Cancelado && pode && doc.RecusaCancelar(SessaoUsuario.Atual) is null);
    }

    public Task<ResultadoDoAto> ExecutarAsync(AtoDoDocumento ato, DocumentoEmitido doc, string? motivo = null) => Task.FromResult(ResultadoDoAto.Indisponivel);
}
