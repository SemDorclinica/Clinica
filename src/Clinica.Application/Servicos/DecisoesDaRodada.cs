using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>Uma linha da rodada de pendências: a guia e a decisão que a pessoa tomou sobre ela.</summary>
public sealed class LinhaDaRodada
{
    public required int CodigoId { get; init; }
    public required string Descricao { get; init; }
    public required string Situacao { get; init; }
    public FormatoNumeroGuia Formato { get; init; } = FormatoNumeroGuia.SemValidacao;

    /// <summary>Preenchido = dar baixa com este número.</summary>
    public string? NumeroGuia { get; set; }

    /// <summary>Preenchida (e sem número) = registrar como não conformidade.</summary>
    public string? Justificativa { get; set; }

    /// <summary>
    /// Número e justificativa ao mesmo tempo (D5) — recusado antes de gravar. A linha da guia ANS
    /// fica de fora: o número nela já é recusado por <see cref="BaixaForaDoFormulario"/>.
    /// </summary>
    public bool NumeroEJustificativa => !BaixadaNoFormulario && !PedeGuiaAns
        && !string.IsNullOrWhiteSpace(NumeroGuia) && !string.IsNullOrWhiteSpace(Justificativa);

    /// <summary>
    /// A guia recebeu baixa pelo FORMULÁRIO DE BAIXA aberto de dentro do lote ou da rodada do
    /// painel (o botão "Abrir a guia" das linhas <see cref="PedeGuiaAns"/>, nov/2026). A linha
    /// continua na lista, marcada, para a pessoa ver o que já fez — e sai de toda conta: não é
    /// mais pendência sem decisão, e a justificativa que ela tinha NÃO é regravada (anotar "por
    /// que ainda não foi baixada" numa guia que acabou de ser baixada seria uma frase falsa).
    /// </summary>
    public bool BaixadaNoFormulario { get; set; }

    public bool SemDecisao => !BaixadaNoFormulario && string.IsNullOrWhiteSpace(NumeroGuia) && string.IsNullOrWhiteSpace(Justificativa);

    /// <summary>
    /// A baixa desta guia pede a conferência da guia ANS (guias da Saúde Petrobras, nov/2026),
    /// e isso só existe no formulário de baixa — uma guia por vez. Aqui (lote e rodada) ela NÃO é
    /// baixada: o número digitado é recusado antes de gravar. Na rodada, a decisão dela é a
    /// JUSTIFICATIVA (decisão da direção, 11/11/2026: "avisa sobre a pendência Petrobras com
    /// justificativa") — e essa justificativa é gravada como ANOTAÇÃO da pendência, não como não
    /// conformidade: a guia continua no painel, à espera da baixa pelo formulário. Marcá-la como
    /// não conformidade a tiraria do painel, que é justamente onde ela se resolve.
    /// </summary>
    public bool PedeGuiaAns { get; init; }

    /// <summary>
    /// A anotação que a guia já tinha quando a rodada abriu (só nas linhas <see cref="PedeGuiaAns"/>).
    /// Confirmar a MESMA justificativa não regrava nada: a data do "anotado em" tem de continuar
    /// dizendo desde quando o motivo vale, e não a última vez que alguém clicou em Concluir.
    /// </summary>
    public string? JustificativaJaAnotada { get; init; }

    /// <summary>Há número digitado numa linha que só pode ser baixada pelo formulário de baixa.</summary>
    public bool BaixaForaDoFormulario => PedeGuiaAns && !string.IsNullOrWhiteSpace(NumeroGuia);

    /// <summary>A crítica do número contra o formato DESTE convênio (nula = serve).</summary>
    public string? CriticaDoNumero => RegraNumeroGuia.Criticar(NumeroGuia, Formato);
}

/// <summary>
/// A rodada de pendências inteira — montar as linhas, o texto do topo, a conferência antes de
/// concluir e a APLICAÇÃO linha a linha — num lugar só (out/2026).
///
/// Ela morava na janela WPF e no fluxo que a abria. Com o Faturamento em Blazor passaram a ser
/// DUAS portas: a janela BLOQUEANTE da abertura do app (continua WPF — ela trava o sistema antes
/// de a área de trabalho existir, e um formulário dentro do navegador não trava nada) e o botão
/// "Rodar pendências" do painel. Duas cópias de "como se aplica a rodada" divergiriam na
/// primeira correção, e a que ficasse para trás baixaria uma guia que a outra recusaria.
/// </summary>
public static class DecisoesDaRodada
{
    /// <param name="abreAGuia">
    /// Verdadeiro nas telas que têm o botão "Abrir a guia" na própria linha (o lote e a rodada do
    /// PAINEL, em Blazor): a linha da Saúde Petrobras deixa de mandar a pessoa sair dali. Falso na
    /// janela bloqueante da abertura do app, que não tem o botão e continua dizendo onde resolver.
    /// </param>
    public static IReadOnlyList<LinhaDaRodada> Montar(IEnumerable<PendenciaCodigo> itens, bool abreAGuia = false)
        => itens.Select(i => new LinhaDaRodada
        {
            CodigoId = i.CodigoId,
            // Rótulo central, nunca o enum cru (parcela 41).
            Descricao = $"{i.PacienteNome} — {RotulosEnum.De(i.Tipo)} ({RotulosEnum.De(i.Ordem)})",
            Formato = CatalogoConvenios.FormatoDoNumeroDaGuia(i.ConvenioCodigo ?? i.Convenio.ToString()),
            PedeGuiaAns = GuiaAnsNaBaixa.Exige(i.Tipo, i.ConvenioCodigo, i.Convenio),
            // A justificativa já anotada volta preenchida: a rodada bloqueante relista a guia a cada
            // abertura enquanto a baixa não for dada, e ninguém deve redigitar o mesmo motivo todo dia.
            Justificativa = GuiaAnsNaBaixa.Exige(i.Tipo, i.ConvenioCodigo, i.Convenio) ? i.ObservacaoPendencia : null,
            JustificativaJaAnotada = GuiaAnsNaBaixa.Exige(i.Tipo, i.ConvenioCodigo, i.Convenio) ? i.ObservacaoPendencia : null,
            // Nome do CATÁLOGO, nunca o enum (parcela 50).
            Situacao = (i.DiasEmAtraso > 0
                ? $"{CatalogoConvenios.Nome(i.ConvenioCodigo, i.Convenio)} · atrasada há {Plural.Contar(i.DiasEmAtraso, "dia", "dias")}"
                : $"{CatalogoConvenios.Nome(i.ConvenioCodigo, i.Convenio)} · vence hoje")
                // A linha diz ONDE resolver: o campo do número daqui não serve para ela.
                + (GuiaAnsNaBaixa.Exige(i.Tipo, i.ConvenioCodigo, i.Convenio)
                    ? abreAGuia
                        ? " · a baixa pede a conferência da guia ANS"
                        : " · baixa só pelo \"Dar baixa\" do painel (guia ANS) — aqui, justifique por que ainda não foi baixada"
                    : string.Empty)
        }).ToList();

    /// <summary>A frase da rodada concluída sem nenhuma linha preenchida (D5).</summary>
    public const string NadaPreenchido =
        "Nada preenchido: informe o número da guia (baixa) ou uma justificativa (não conformidade) em ao menos uma guia, ou feche com Cancelar.";

    /// <summary>
    /// A recusa das linhas com número digitado que só podem ser baixadas pelo formulário de baixa
    /// (nula = nenhuma). Dita ANTES de processar, pelo mesmo motivo da crítica do formato: no meio
    /// da rodada ela deixaria parte decidida.
    /// </summary>
    public static string? ImpedimentoDaGuiaAns(IReadOnlyList<LinhaDaRodada> linhas, string verbo)
    {
        var fora = linhas.Where(l => l.BaixaForaDoFormulario && !l.BaixadaNoFormulario).ToList();
        return fora.Count == 0
            ? null
            : (fora.Count == 1
                  ? "1 guia da Saúde Petrobras pede a conferência da guia ANS e não pode ser baixada por aqui. "
                    + "Apague o número dessa linha e dê baixa nela pelo botão \"Dar baixa\" do "
                  : $"{fora.Count} guias da Saúde Petrobras pedem a conferência da guia ANS e não podem ser baixadas por aqui. "
                    + "Apague o número dessas linhas e dê baixa em cada uma pelo botão \"Dar baixa\" do ")
              + $"painel de pendências — {verbo}.\n\n"
              + string.Join("\n", fora.Select(l => $"• {l.Descricao}"));
    }

    /// <summary>
    /// A3 (homologação 11/12/2026): a data da baixa futura ou digitada errada só era recusada
    /// guia a guia, DEPOIS de o formulário fechar — e os números digitados se perdiam. Conferida
    /// antes de gravar, com o formulário aberto (nula = serve; só importa se há número digitado).
    /// </summary>
    public static string? ImpedimentoDaData(IReadOnlyList<LinhaDaRodada> linhas, DateOnly dataBaixa)
    {
        if (!linhas.Any(l => !l.BaixadaNoFormulario && !string.IsNullOrWhiteSpace(l.NumeroGuia))) return null;
        if (FaturamentoService.BaixaNoFuturo(dataBaixa)) return FaturamentoService.RecusaBaixaFutura + " Corrija a data — nada foi gravado.";
        return DatasDigitadas.Conferir(dataBaixa, "a data da baixa", DateOnly.FromDateTime(DateTime.Today)) is { } erro
            ? erro + " Corrija a data — nada foi gravado."
            : null;
    }

    public static string Resumo(int quantidade, RodadaPendenciasStatus status, bool bloqueante)
    {
        var extras = new List<string>();
        if (status.AplicaConsultas && status.ConsultasParaRevisar > 0)
            extras.Add($"{Plural.Contar(status.ConsultasParaRevisar, "consulta", "consultas")} a renovar");
        if (status.AplicaCarteirinhas && status.CarteirinhasParaRevisar > 0)
            extras.Add($"{Plural.Contar(status.CarteirinhasParaRevisar, "carteirinha", "carteirinhas")} a vencer");
        var lembrete = extras.Count > 0 ? $" Reveja também, no painel: {string.Join(" e ", extras)}." : string.Empty;

        return bloqueante
            ? (quantidade == 1 ? "Esta guia está pendente" : $"Estas {quantidade} guias estão pendentes") + $" há mais de {status.PrazoDias} dias sem resolução." +
              (quantidade == 1 ? " Decida para continuar" : " Decida cada uma para continuar") + " — dê baixa ou justifique como não conformidade." + lembrete
            : $"{Plural.Contar(quantidade, "guia pendente", "guias pendentes")}. Dê baixa no que puder e justifique o restante como não conformidade." + lembrete;
    }

    /// <summary>
    /// O que impede de concluir (nulo = pode concluir). Bloqueante: toda guia precisa de decisão.
    /// E o formato do número ANTES de processar — no modo bloqueante o sistema está travado, e
    /// uma recusa do serviço no meio deixaria parte decidida e a pessoa sem saber qual linha
    /// corrigir para voltar a trabalhar.
    /// </summary>
    public static string? ImpedimentoParaConcluir(IReadOnlyList<LinhaDaRodada> linhas, bool bloqueante)
    {
        // O número numa guia que pede a guia ANS vem ANTES da cobrança de decisão: senão a pessoa
        // leria "decida todas", digitaria o número ali e só então descobriria que ele não serve.
        if (ImpedimentoDaGuiaAns(linhas, "nada foi gravado") is { } guiaAns)
            return guiaAns;

        // D5 (homologação 11/12/2026): número E justificativa na mesma linha — a baixa vencia e a
        // justificativa sumia sem aviso. Quem escreveu as duas coisas tem de dizer qual vale.
        var duplas = linhas.Where(l => l.NumeroEJustificativa).ToList();
        if (duplas.Count > 0)
            return $"{Plural.Contar(duplas.Count, "guia tem", "guias têm")} número da guia E justificativa ao mesmo tempo. Deixe só um dos dois: "
                   + "o número (para dar baixa) ou a justificativa (para não conformidade). Nada foi gravado.\n\n"
                   + string.Join("\n", duplas.Select(l => $"• {l.Descricao}"));

        // D5: concluir sem preencher nada fechava em silêncio, como se algo tivesse sido feito.
        if (!bloqueante && linhas.All(l => l.SemDecisao))
            return NadaPreenchido;

        if (bloqueante && linhas.Any(l => l.SemDecisao))
            return "Enquanto a rodada estiver vencida, decida todas as guias: informe o número da guia " +
                   "(baixa) ou uma justificativa (não conformidade)."
                   + (linhas.Any(l => l.SemDecisao && l.PedeGuiaAns)
                       ? "\n\nNas guias da Saúde Petrobras, escreva a justificativa: a baixa delas é pelo botão "
                         + "\"Dar baixa\" do painel, e a guia continua lá depois desta rodada."
                       : string.Empty);

        var recusadas = linhas.Where(l => l.CriticaDoNumero is not null).ToList();
        if (recusadas.Count > 0)
            return $"{Plural.Contar(recusadas.Count, "guia", "guias")} com o número fora do formato do convênio. "
                   + "Corrija antes de concluir — nada foi gravado.\n\n"
                   + string.Join("\n", recusadas.Select(l => $"• {l.Descricao}: {l.CriticaDoNumero}"));
        return null;
    }

    /// <summary>
    /// Aplica linha a linha. UMA falha (número recusado, concorrência, permissão) não aborta as
    /// demais nem passa despercebida: vai para o log e para a lista devolvida, e o resto segue.
    /// Número preenchido = baixa (vence a justificativa); só justificativa = não conformidade.
    /// </summary>
    public static async Task<IReadOnlyList<string>> AplicarAsync(
        IReadOnlyList<LinhaDaRodada> linhas, DateOnly dataBaixa,
        FaturamentoService faturamento, RodadaPendenciasService rodada, CancellationToken ct = default,
        List<string>? avisos = null, ContagemDaRodada? contagem = null)
    {
        var falhas = new List<string>();
        // A linha já baixada pelo formulário (botão "Abrir a guia") não tem mais nada a aplicar.
        foreach (var l in linhas.Where(l => !l.BaixadaNoFormulario))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(l.NumeroGuia))
                {
                    SessaoUsuario.Atual.Exigir(Permissao.BaixarGuia, "dar baixa na guia");
                    var aviso = await faturamento.DarBaixaAsync(l.CodigoId, dataBaixa, l.NumeroGuia!.Trim(),
                        SessaoUsuario.Atual.Operador, "baixa na rodada de pendências", ct);
                    if (aviso is not null) avisos?.Add($"• {l.Descricao}: {aviso}");
                    if (contagem is not null) contagem.Baixadas++;
                }
                else if (!string.IsNullOrWhiteSpace(l.Justificativa) && l.PedeGuiaAns)
                {
                    // Consulta da Saúde Petrobras: a justificativa vira ANOTAÇÃO da pendência (a mesma do
                    // botão "Anotar" do painel, com a mesma permissão) e a guia continua pendente.
                    if (string.Equals(l.Justificativa!.Trim(), l.JustificativaJaAnotada?.Trim(), StringComparison.Ordinal))
                        continue;
                    SessaoUsuario.Atual.Exigir(Permissao.VerFaturamento, "anotar a pendência");
                    await faturamento.RegistrarObservacaoPendenciaAsync(l.CodigoId, l.Justificativa!.Trim(), SessaoUsuario.Atual.Operador, ct);
                    if (contagem is not null) contagem.Anotadas++;
                }
                else if (!string.IsNullOrWhiteSpace(l.Justificativa))
                {
                    SessaoUsuario.Atual.Exigir(Permissao.MarcarNaoConformidade, "registrar a não conformidade");
                    await rodada.MarcarNaoConformidadeAsync(l.CodigoId, l.Justificativa!.Trim(), SessaoUsuario.Atual.Operador, ct);
                    if (contagem is not null) contagem.NaoConformidades++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Diagnostico.Registrar($"Rodada de pendências — falha ao aplicar guia {l.CodigoId}", ex);
                falhas.Add($"• {l.Descricao}: {ex.Message}");
            }
        }
        return falhas;
    }

    /// <summary>
    /// A recusa do botão "Abrir a guia" (nula = pode abrir). É a SEGUNDA barreira — o botão já
    /// nasce apagado para quem não tem o bit —, e devolve frase em vez de lançar: exceção solta
    /// num evento derruba o circuito da tela.
    /// </summary>
    public static string? RecusaDeAbrirAGuia()
        => SessaoUsuario.Atual.Pode(Permissao.BaixarGuia)
            ? null
            : "Seu acesso não permite dar baixa na guia. Fale com a direção da clínica.";

    /// <summary>A frase de quem tem falhas (nula = tudo aplicado).</summary>
    /// <remarks>
    /// <paramref name="decididas"/> = quantas linhas tinham decisão (A3: "O restante foi processado"
    /// aparecia quando não havia restante). Sem ele, a frase antiga.
    /// </remarks>
    public static string? ResumoDasFalhas(IReadOnlyList<string> falhas, int? decididas = null, IReadOnlyList<string>? numerosRepetidos = null)
    {
        var repetidos = numerosRepetidos is { Count: > 0 }
            ? $"{Plural.Contar(numerosRepetidos.Count, "guia baixada", "guias baixadas")} com número que já está em outra guia — confira:\n\n" + string.Join("\n", numerosRepetidos)
            : null;
        if (falhas.Count == 0) return repetidos;
        var quais = Plural.Palavra(falhas.Count, "essa guia", "essas guias");
        var restante = decididas is { } d && d <= falhas.Count
            ? $"Nada foi gravado. Reveja {quais} no painel."
            : $"O restante foi processado. Reveja {quais} no painel.";
        var texto = $"{Plural.Contar(falhas.Count, "guia não pôde ser aplicada e continua pendente", "guias não puderam ser aplicadas e continuam pendentes")}:\n\n"
                    + string.Join("\n", falhas) + "\n\n" + restante;
        return repetidos is null ? texto : texto + "\n\n" + repetidos;
    }

    /// <summary>A rodada só faz sentido para quem consegue tomar ALGUMA das duas decisões.</summary>
    public static bool PodeDecidir()
        => SessaoUsuario.Atual.Pode(Permissao.BaixarGuia) || SessaoUsuario.Atual.Pode(Permissao.MarcarNaoConformidade);
}

/// <summary>
/// O que a rodada de fato gravou (D5): a notificação de quem conclui diz "2 baixadas, 1 em não
/// conformidade" em vez de só "concluída" — sem ela, a pessoa não sabe se o que digitou valeu.
/// </summary>
public sealed class ContagemDaRodada
{
    public int Baixadas { get; set; }
    public int NaoConformidades { get; set; }
    public int Anotadas { get; set; }

    /// <summary>A frase da notificação. <paramref name="baixadasPeloFormulario"/>: as que já tinham baixa pelo "Abrir a guia".</summary>
    public string Frase(int baixadasPeloFormulario = 0)
    {
        var partes = new List<string>();
        var baixadas = Baixadas + baixadasPeloFormulario;
        if (baixadas > 0) partes.Add(baixadas == 1 ? "1 guia baixada" : $"{baixadas} guias baixadas");
        if (NaoConformidades > 0) partes.Add(NaoConformidades == 1 ? "1 em não conformidade" : $"{NaoConformidades} em não conformidade");
        if (Anotadas > 0) partes.Add(Anotadas == 1 ? "1 pendência anotada" : $"{Anotadas} pendências anotadas");
        return partes.Count == 0
            ? "Rodada de pendências concluída. Nenhuma guia mudou."
            : $"Rodada de pendências concluída: {string.Join(", ", partes)}.";
    }
}
