using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// Um cartão do passo 2 ("Qual papel?") da central de Documentos da Recepção, já com o que
/// falta e o que o clique faz.
/// </summary>
/// <param name="Folha">A folha do catálogo.</param>
/// <param name="Grupo">"Do atendimento", "Do dinheiro" ou "Da gestão" — a ordem do catálogo.</param>
/// <param name="AcaoRotulo">"Emitir", "Gerar PDF", "Colher assinatura…" ou "Ir para o Caixa".</param>
/// <param name="PodeGerar">O botão do passo 3 aceso.</param>
/// <param name="Pendencia">O que falta, já escrito. Vazio = nada falta.</param>
/// <param name="ExigePaciente">A folha é de uma pessoa (sete das nove).</param>
public sealed record CartaoDaCentral(
    FolhaCatalogo Folha,
    string Grupo,
    string AcaoRotulo,
    bool PodeGerar,
    string Pendencia,
    bool ExigePaciente);

/// <summary>Uma linha de "O que já saiu", já escrita.</summary>
public sealed record LinhaDaCentral(
    FolhaEmitida Folha,
    string Data,
    string Para,
    string Detalhe,
    string Situacao,
    string Link,
    bool LinkNoAr,
    bool PodeMexer);

/// <summary>
/// O que a central de Documentos da Recepção AFIRMA (out/2026 — a tela virou Blazor). Era
/// decidido dentro do <c>DocumentosViewModel</c> WPF, onde o <c>dotnet test</c> não alcança;
/// as frases e a disponibilidade são as MESMAS, palavra por palavra.
/// </summary>
public static class CentralDeDocumentosNaTela
{
    /// <summary>
    /// D122 (homologação 19/12/2026): o nome do PDF baixado de um papel financeiro — o MESMO na emissão e na 2ª via,
    /// com o rótulo do catálogo ("Orçamento-ORC 2026-0013.pdf"). Antes a emissão dava "Orcamento-…", sem ç.
    /// </summary>
    public static string NomeDoArquivo(string rotuloDaFolha, string numero) => $"{rotuloDaFolha}-{numero.Replace('/', '-')}.pdf";

    /// <summary>D122: o do orçamento (de pacote ou livre), pelo rótulo da folha "orcamento" do catálogo.</summary>
    public static string NomeDoArquivoDoOrcamento(string numero)
        => NomeDoArquivo(CentralDocumentosService.Folha("orcamento")?.Rotulo ?? "Orçamento", numero);

    /// <summary>
    /// A nota do passo "Qual papel" para quem não prescreve (homologação, dez/2026 — Recepção A4).
    /// Receita, atestado e pedido de exame pedem <see cref="Permissao.VerProntuario"/> para aparecer em
    /// "O que já saiu" (dado de saúde, LGPD); a nota antiga mandava a recepção procurar ali a 2ª via
    /// que ela nunca vê. Só promete a 2ª via a quem a lista de fato mostra.
    /// </summary>
    public static string NotaDosPapeisDeQuemAssina(bool veProntuario) => veProntuario
        ? "Receita, atestado e pedido de exame são de quem assina — saem pelo Consultório; aqui eles aparecem em \"O que já saiu\", para a 2ª via."
        : "Receita, atestado e pedido de exame são de quem assina — saem pelo Consultório, e a 2ª via deles é pedida a quem atendeu.";

    private static readonly CultureInfo Brasil = new("pt-BR");

    /// <summary>O nome curto de cada folha no topo da tela ("receita, atestado, declaração…").</summary>
    private static string NomeCurto(FolhaCatalogo f) => f.Chave switch
    {
        "receita" => "receita",
        "receita-controle-especial" => "receita de controle especial",
        "atestado" => "atestado",
        "laudo-medico" => "laudo",
        "comparecimento" => "declaração",
        "pedido-exame" => "pedido de exame",
        "relatorio-evolucao" => "relatório de evolução",
        "anamnese" => "anamnese",
        "termo-procedimento" => "termo",
        "recibo" => "recibo",
        "orcamento" => "orçamento",
        CentralDocumentosService.ChaveFechamentoPeriodo => "fechamento do período",
        _ => f.Rotulo.ToLowerInvariant()
    };

    /// <summary>
    /// O subtítulo da página, montado dos papéis que ESTE acesso alcança (homologação 11/12, R16-D1 e
    /// R29-D3). O texto fixo prometia "receita, atestado, declaração, termo, recibo, orçamento" e a
    /// recepção só via Declaração e Termo — procurava os outros e não achava.
    /// </summary>
    public static string Subtitulo(IReadOnlyList<CartaoDaCentral> cartoes)
    {
        var nomes = cartoes.Select(c => NomeCurto(c.Folha)).Distinct().ToList();
        if (nomes.Count == 0) return "Achar o que já saiu, com a 2ª via.";
        var lista = nomes.Count == 1 ? nomes[0] : $"{string.Join(", ", nomes.Take(nomes.Count - 1))} ou {nomes[^1]}";
        return $"Emitir {lista} — ou achar o que já saiu, com a 2ª via.";
    }

    /// <summary>
    /// "Seguir sem paciente" só aparece quando há ALGUM papel que não é de uma pessoa (recibo, fechamento)
    /// para este acesso (homologação 11/12, R16-D1). Para a recepção os dois cartões que sobravam
    /// pediam paciente: o botão levava a um passo sem saída, com tudo apagado.
    /// </summary>
    public static bool OfereceSeguirSemPaciente(IReadOnlyList<CartaoDaCentral> cartoes)
        => cartoes.Any(c => !c.ExigePaciente);

    /// <summary>A frase acima do "Seguir sem paciente", nomeando só o que este acesso tem.</summary>
    public static string FraseDoSemPaciente(IReadOnlyList<CartaoDaCentral> cartoes)
    {
        var nomes = cartoes.Where(c => !c.ExigePaciente).Select(c => NomeCurto(c.Folha)).Distinct().ToList();
        if (nomes.Count == 0) return string.Empty;
        var lista = nomes.Count == 1 ? nomes[0] : $"{string.Join(", ", nomes.Take(nomes.Count - 1))} ou {nomes[^1]}";
        var inicial = char.ToUpper(lista[0], Brasil) + lista[1..];
        return nomes.Count == 1 ? $"{inicial}? Esse não é de um paciente." : $"{inicial}? Esses não são de um paciente.";
    }

    /// <summary>Um papel que NÃO sai desta tela para este acesso, com a tela onde ele sai.</summary>
    /// <param name="Frase">"O recibo de um pagamento sai em Pagamentos."</param>
    /// <param name="Botao">O rótulo do link.</param>
    /// <param name="Chave">A chave de navegação da tela (a mesma do menu do app).</param>
    public sealed record OutraPorta(string Frase, string Botao, string Chave);

    /// <summary>
    /// Onde estão o recibo e o orçamento de quem não os tem aqui (homologação 11/12, R29-D3): a recepção
    /// emite recibo em Pagamentos e orçamento de pacote em Particular e pacotes — o bit dela é o de
    /// vender pacote, não o do Financeiro. Sem o link, ela procurava aqui e não achava.
    /// As chaves são as de <c>ChavesSuite.Pacotes</c> e <c>ModuloRecepcao.ChavePagamentos</c>.
    /// </summary>
    public static IReadOnlyList<OutraPorta> OutrasPortas(Permissao acessos, IReadOnlyList<CartaoDaCentral> cartoes)
    {
        var portas = new List<OutraPorta>();
        if (!Tem(acessos, Permissao.VenderPacote)) return portas;
        if (cartoes.All(c => c.Folha.Chave != "recibo"))
            portas.Add(new("O recibo de um pagamento sai em Pagamentos, na linha do que foi pago.", "Ir para Pagamentos", "pagamentos-recepcao"));
        if (cartoes.All(c => c.Folha.Chave != "orcamento"))
            portas.Add(new("O orçamento de pacote sai em Particular e pacotes › Orçamento…", "Ir para Pacotes", "pacotes"));
        return portas;
    }

    /// <summary>
    /// "Conferir pelo código" oferece a 2ª via só a quem ABRE esse tipo de papel (homologação R2,
    /// Clínico R2-D4): a recepção conferia um atestado, via o botão e, ao clicar, lia "o PDF não
    /// pôde ser gerado: Seu acesso não permite abrir atestado" — o bloqueio estava certo, a frase
    /// parecia pane. Mesma união de bits da 2ª via (<see cref="CentralDocumentosService.AcessoParaVer"/>).
    /// </summary>
    public static bool PodeTirarSegundaVia(TipoDocumentoClinico tipo, Permissao acessos)
        => (acessos & CentralDocumentosService.AcessoParaVer(tipo)) != Permissao.Nenhuma;

    /// <summary>O que a conferência diz no lugar do botão, a quem não abre o papel.</summary>
    public static string SemSegundaViaParaEsteAcesso(string rotulo)
        => $"A 2ª via de {rotulo.ToLower(Brasil)} sai com quem o emitiu — peça a quem atendeu. Seu acesso confere o código, mas não abre esse papel.";

    /// <summary>R1-D23: a confirmação que fica na tela depois do orçamento (o PDF só baixava).</summary>
    public static string OrcamentoEmitido(string numero) =>
        $"Orçamento {numero} emitido. Ele já está em \"O que já saiu\", de onde sai a 2ª via se o papel não imprimiu.";

    /// <summary>
    /// A 2ª via de um papel CANCELADO sai com a tarja "DOCUMENTO CANCELADO" (o PDF já marca) — e a
    /// tela DIZ isso (homologação R2, Clínico R6-D9: o clique abria o arquivo por trás e a tela não
    /// dizia nada, parecia botão morto).
    /// </summary>
    public const string RotuloDaViaCancelada = "Via cancelada";

    public static string FraseDaViaCancelada(string numero)
        => $"{numero} está CANCELADO — a via abriu marcada \"DOCUMENTO CANCELADO\" e não vale como documento.";

    /// <summary>A frase de quem sabe ver e não emitir.</summary>
    private static string SoVer(Permissao emitir, string verbo)
        => $"Seu acesso permite ver, não {verbo} ({PerfisAcesso.Rotular(emitir)}).";

    private static bool Tem(Permissao acessos, Permissao bit)
        => bit == Permissao.Nenhuma || (acessos & bit) == bit;

    /// <summary>
    /// Os cartões que ESTE acesso alcança (parcela 59 — o cartão que a pessoa não alcança SOME,
    /// não fica apagado: apagado anunciaria que o papel existe), com a disponibilidade de agora.
    /// </summary>
    /// <param name="acessos">As permissões EFETIVAS (sem login, todas).</param>
    /// <param name="temPaciente">Há paciente escolhido no passo 1.</param>
    /// <param name="caixaNesteAplicativo">O Caixa existe neste executável (o recibo navega até lá).</param>
    public static IReadOnlyList<CartaoDaCentral> Cartoes(
        Permissao acessos, bool temPaciente, bool caixaNesteAplicativo)
        => CentralDocumentosService.CatalogoPara(acessos)
            .Select(f => Cartao(f, acessos, temPaciente, caixaNesteAplicativo))
            .ToList();

    public static CartaoDaCentral Cartao(
        FolhaCatalogo f, Permissao acessos, bool temPaciente, bool caixaNesteAplicativo)
    {
        var podeEmitir = Tem(acessos, f.PermissaoEmitir);
        var grupo = f.Natureza switch
        {
            NaturezaFolha.Clinico => "Do atendimento",
            NaturezaFolha.Financeiro => "Do dinheiro",
            _ => "Da gestão"
        };
        var acao = f.Exigencia switch
        {
            ExigenciaFolha.Periodo => "Gerar PDF",
            ExigenciaFolha.LancamentoNoCaixa => "Ir para o Caixa",
            // O clique NAVEGA para a coleta, e o rótulo diz isso: "Emitir" prometeria que o
            // termo saiu.
            ExigenciaFolha.TermoParaAssinar => "Colher assinatura…",
            _ => "Emitir"
        };

        bool pode;
        string pendencia;
        switch (f.Exigencia)
        {
            case ExigenciaFolha.Paciente:
            case ExigenciaFolha.PacienteComProntuario:
                pode = temPaciente && podeEmitir;
                pendencia = !temPaciente ? "Escolha o paciente para liberar."
                    : podeEmitir ? string.Empty : SoVer(f.PermissaoEmitir, "emitir");
                break;

            case ExigenciaFolha.LancamentoNoCaixa:
                // O recibo comprova dinheiro que JÁ entrou e aponta para o lançamento — nasce
                // no Caixa, e daqui sairiam dois recibos do mesmo pagamento.
                pode = caixaNesteAplicativo;
                pendencia = caixaNesteAplicativo
                    ? "Nasce do lançamento no caixa, para não sair recibo em duplicidade."
                    : "O módulo Financeiro não está aberto neste aplicativo.";
                break;

            case ExigenciaFolha.TermoParaAssinar:
                pode = temPaciente && podeEmitir;
                pendencia = !temPaciente ? "Escolha o paciente para liberar."
                    : podeEmitir ? string.Empty : SoVer(f.PermissaoEmitir, "colher");
                break;

            default: // Periodo
                pode = podeEmitir;
                pendencia = podeEmitir
                    ? "Usa o período da aba “O que já saiu”."
                    : SoVer(f.PermissaoEmitir, "emitir");
                break;
        }

        return new CartaoDaCentral(f, grupo, acao, pode, pendencia,
            f.Exigencia is ExigenciaFolha.Paciente or ExigenciaFolha.PacienteComProntuario
                or ExigenciaFolha.TermoParaAssinar);
    }

    /// <summary>
    /// "Tem horário hoje às 14:00" — vazio quando não tem, e vazio é a resposta certa: inventar
    /// uma presença que a agenda não registra seria pior do que calar.
    /// </summary>
    public static string ContextoDeHoje(TimeOnly? horaDeHoje)
        => horaDeHoje is { } h ? $"tem horário hoje às {h.ToString("HH':'mm", CultureInfo.InvariantCulture)}" : string.Empty;

    /// <summary>
    /// O link está no ar HOJE. O dia do vencimento conta inteiro — quem publicou até 09/10
    /// espera que a receita abra no dia 09.
    /// </summary>
    public static bool NoAr(FolhaEmitida e, DateOnly hoje)
        => e.PublicadoAte is { } ate && ate >= hoje;

    /// <summary>
    /// Dá para mexer (cancelar, republicar) nesta linha: o acesso de EMITIR a folha dela. Folha
    /// fora do catálogo responde NÃO — papel cujo acesso ninguém declarou não vira botão aceso.
    /// </summary>
    public static bool PodeMexer(FolhaEmitida e, Permissao acessos)
        => CentralDocumentosService.Folha(e.Chave) is { } f && Tem(acessos, f.PermissaoEmitir);

    /// <summary>A linha de "O que já saiu", com as mesmas frases da tela WPF.</summary>
    public static LinhaDaCentral Linha(FolhaEmitida e, DateOnly hoje, Permissao acessos)
    {
        var noAr = NoAr(e, hoje);
        var detalhe = string.Join(" · ", new[]
            {
                e.Valor is { } v ? v.ToString("C2", Brasil) : null,
                e.Profissional,
                string.IsNullOrWhiteSpace(e.CriadoPor) ? null : $"por {e.CriadoPor}",
                // O código à vista: é por ele que a busca acha o papel que alguém trouxe na mão.
                string.IsNullOrWhiteSpace(e.CodigoVerificacao) ? null : $"conferência {e.CodigoVerificacao}"
            }.Where(x => !string.IsNullOrWhiteSpace(x)));

        return new LinhaDaCentral(
            e,
            e.Data.ToString("dd/MM/yyyy", Brasil),
            e.Paciente ?? "—",
            detalhe,
            // Cancelada aparece MARCADA, nunca sumindo.
            e.Cancelado ? $"CANCELADA — {e.MotivoCancelamento}" : $"código {e.CodigoVerificacao}",
            !e.JaTeveLink ? string.Empty
                : noAr ? $"link no ar até {e.PublicadoAte!.Value.ToString("dd/MM/yyyy", Brasil)}"
                : "link fora do ar",
            noAr,
            PodeMexer(e, acessos));
    }
    /// <summary>D175: a pergunta de quem é a folha montada, quando o login não tem profissional (recepção, direção).</summary>
    public const string DeQuemEAMontada = "De quem é este documento? Ele sai com o nome do profissional escolhido.";

    /// <summary>
    /// D175 (F10.12): o relatório de evolução e a anamnese montados pela central saíam como "balcão", sem o profissional,
    /// mesmo emitidos por ele. A folha sai no nome do <paramref name="profissionalId"/> — o da sessão, como a ficha do
    /// atendimento e o posto já fazem; sem profissional no login, a tela pergunta de quem é antes de chamar aqui.
    /// </summary>
    public static Task<DocumentoClinico> EmitirMontadaAsync(
        DocumentoClinicoService servico, TipoDocumentoClinico tipo, int pacienteId, int? profissionalId, string? operador)
        => tipo == TipoDocumentoClinico.RelatorioEvolucao
            ? servico.EmitirRelatorioEvolucaoAsync(pacienteId, profissionalId, operador: operador)
            : servico.EmitirAnamneseAsync(pacienteId, profissionalId, operador: operador);
}
