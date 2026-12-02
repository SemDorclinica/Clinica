using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Formatacao;

/// <summary>
/// O que o formulário de CONCILIAÇÃO DA AGENDA afirma e decide (out/2026, migrado do
/// <c>ConciliacaoAgendaViewModel</c> WPF; o mapa é <c>docs/conciliacao-da-agenda.md</c>).
///
/// A pergunta tem TRÊS respostas — faltou · aconteceu e ninguém lançou · aconteceu e já foi
/// lançada por fora —, e a guarda que vale por toda a tela é a do meio: com sessão no dia, o
/// botão de LANÇAR fica apagado COM a frase ao lado (lançar criaria um segundo jogo de guias
/// para a mesma sessão; botão cinza sem explicação vira "o sistema travou", parcela 41).
///
/// Ela não decide nada sozinha: ausência de clique não é prova de falta.
/// </summary>
public static class ConciliacaoAgendaNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"Foi falta": o bit EXATO do <c>Exigir</c> do VM WPF.</summary>
    public const Permissao BitFalta = Permissao.EditarAgenda;

    /// <summary>
    /// "Aconteceu — lançar" e "Já foi lançada — encerrar": os DOIS bits juntos (o <c>Exigir</c>
    /// do VM WPF com bits somados é um E, não um OU).
    /// </summary>
    public const Permissao BitsLancarOuEncerrar = Permissao.EditarAgenda | Permissao.LancarAtendimento;

    public const string Titulo = "Conferir atendimentos";

    /// <summary>Curto (QA do Design, dez/2026): o porquê de resolver mora na documentação, não no topo da tela.</summary>
    public const string Subtitulo = "Horários que passaram sem desfecho. Um clique resolve cada um.";

    public const string FalhaTitulo = "A conciliação não pôde ser lida";

    public const string FalhaDetalhe =
        "Não foi possível levantar a conciliação agora. A lista NÃO está vazia por não haver pendência — ela não pôde ser lida.";

    /// <summary>
    /// O selo da linha com sessão no dia. Desde dez/2026 a linha mostra "Aconteceu — lançar" OU "Já foi lançada —
    /// encerrar", nunca os dois (regra 6, sem botão para o que não cabe): o selo diz por que o botão é o de encerrar.
    /// </summary>
    public const string SeloJaLancada = "Sessão já lançada no dia";

    public const string TituloOrfaos = "Marcados como realizados, sem atendimento";

    public const string TextoOrfaos =
        "Estes horários dizem “Finalizado” e não apontam para atendimento nenhum: não há guia, e o repasse do profissional não conta a sessão. Não há ação automática — anote o caso e confira com quem atendeu.";

    public const string Vazio = "Nada pendurado entre a agenda e os atendimentos.";

    /// <summary>
    /// O período em dias INCLUÍDOS: <see cref="ConciliacaoDaAgenda.Ate"/> é exclusivo (o dia-limite ainda está na
    /// carência), então a frase termina na véspera dele (dez/2026; antes dizia o dia que não entra).
    /// </summary>
    public static string Periodo(ConciliacaoDaAgenda c) => $"De {Data(c.Desde)} a {Data(c.Ate.AddDays(-1))}.";

    /// <summary>O resumo em selos (dez/2026, no lugar da frase longa): só os que têm o que contar.</summary>
    public static IReadOnlyList<string> SelosDoResumo(ConciliacaoDaAgenda c)
    {
        var selos = new List<string>();
        if (c.Parados.Count > 0) selos.Add(c.Parados.Count == 1 ? "1 parado" : $"{c.Parados.Count} parados");
        if (c.Orfaos.Count > 0)
            selos.Add(c.Orfaos.Count == 1 ? "1 realizado sem atendimento" : $"{c.Orfaos.Count} realizados sem atendimento");
        return selos;
    }

    public static string Cabecalho(DateTime quando, string paciente) => $"{DataHora(quando)} · {paciente}";

    public static string Origem(bool importado) => importado ? "Importado do sistema anterior" : "Marcado aqui";

    public static string Parado(int dias) => dias == 1 ? "parado há 1 dia" : $"parado há {dias} dias";

    /// <summary>Sem profissional no horário, o selo diz "—" — selo vazio não se lê.</summary>
    public static string Profissional(string? nome) => string.IsNullOrWhiteSpace(nome) ? "—" : nome;

    /// <summary>LANÇAR só sem sessão no dia — a guarda mais importante desta tela.</summary>
    public static bool PodeLancar(HorarioParado h, bool resolvida) => !h.TemSessaoNoDia && !resolvida;

    public static bool PodeMarcarFalta(bool resolvida) => !resolvida;

    /// <summary>ENCERRAR pela sessão lançada só COM sessão no dia, pela razão inversa do lançar.</summary>
    public static bool PodeSubstituir(HorarioParado h, bool resolvida) => h.TemSessaoNoDia && !resolvida;

    // ---------- As perguntas (diálogos) ----------

    public const string TituloFalta = "Marcar falta?";

    public static string PerguntaFalta(HorarioParado h)
        => $"{h.Paciente} — horário de {DataHora(h.DataHora)}.\n\n"
           + "Marcar como FALTA registra que o paciente não veio: entra nos indicadores "
           + "de falta e no histórico de relacionamento dele.\n\nConfirma?";

    public const string TituloLancar = "Lançar atendimento retroativo?";

    public static string PerguntaLancar(HorarioParado h)
        => $"{h.Paciente} — horário de {DataHora(h.DataHora)}.\n\n"
           + "O atendimento nasce datado do DIA DO HORÁRIO, não de hoje — é a data em "
           + "que a sessão aconteceu. As guias nascem com a data prevista daquele dia, "
           + "então já entram no painel de pendências do faturamento.\n\n"
           + "A modalidade usada é a prevista no horário. Se ela estiver errada, "
           + "corrija pela agenda antes.\n\nLançar mesmo assim?";

    public const string TituloQualSessao = "Qual sessão encerra este horário?";

    public static string PerguntaQualSessao(HorarioParado h)
        => $"{h.Paciente} tem {h.SessoesDoDia.Count} sessões lançadas em {Data(h.DataHora)}:\n\n"
           + string.Join("\n", h.SessoesDoDia.Select(s => "• " + s.Resumo))
           + $"\n\nDigite o número da sessão ({Numeros(h)}):";

    public const string TituloSubstituir = "Encerrar o horário pela sessão lançada?";

    public static string PerguntaSubstituir(HorarioParado h, SessaoLancadaNoDia sessao)
        => $"{h.Paciente} — horário de {DataHora(h.DataHora)}.\n\n"
           + $"O horário será encerrado apontando para a sessão {sessao.Resumo}. Ele sai da "
           + "ocupação, do dia do profissional e da conciliação — sem contar como "
           + "cancelamento nem como falta, porque a sessão aconteceu.\n\n"
           + "Se depois se descobrir que a sessão é OUTRA, o Remarcar da agenda reabre o "
           + "horário.\n\nConfirma?";

    // ---------- As recusas (a segunda barreira, escrita) ----------

    public static string JaTemSessao(HorarioParado h)
        => $"{h.Paciente} JÁ tem sessão lançada em {Data(h.DataHora)}. "
           + "Lançar de novo criaria um segundo jogo de guias para a mesma sessão.";

    public static string SemSessao(HorarioParado h)
        => $"{h.Paciente} NÃO tem sessão lançada em {Data(h.DataHora)}. "
           + "Sem sessão, a resposta é falta ou lançar retroativo.";

    public static string NumeroQueNaoExiste(HorarioParado h, string escolhido)
        => $"\"{escolhido}\" não é o número de nenhuma das sessões do dia ({Numeros(h)}).";

    /// <summary>
    /// A sessão que encerra o horário: a única, ou a digitada (sem diferença de caixa nem de
    /// espaço). Nulo = o número digitado não é de nenhuma — a tela diz quais são.
    /// </summary>
    public static SessaoLancadaNoDia? SessaoEscolhida(HorarioParado h, string? escolhido)
    {
        if (h.SessoesDoDia.Count == 1) return h.SessoesDoDia[0];
        if (escolhido is null) return null;
        return h.SessoesDoDia.FirstOrDefault(s =>
            string.Equals(s.Numero.Trim(), escolhido.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Convênio "a definir" (parcela 92): o lançamento é recusado até alguém escolher. Esta
    /// tela não abre a janela do shell; sem a ponte, ela diz ONDE se escolhe.
    /// </summary>
    public static string ConvenioADefinirSemPonte(string mensagem)
        => mensagem + " Escolha o convênio na ficha do paciente e volte para lançar.";

    public const string ConvenioNaoEscolhido =
        "O convênio não foi escolhido — o atendimento NÃO foi lançado. Sem convênio a sessão não gera guia.";

    // ---------- Os desfechos ----------

    /// <summary>
    /// Os avisos do serviço (guia já baixada que a falta não suspende, recado do 2º código)
    /// viajam no desfecho — descartá-los era o defeito da parcela 62 nesta porta.
    /// </summary>
    public static string DesfechoFalta(IReadOnlyList<string> avisos) => ComAvisos("Falta registrada.", avisos);

    public static string DesfechoLancamento(Atendimento atendimento, IReadOnlyList<string> avisos)
        => ComAvisos($"Atendimento nº {atendimento.Numero} lançado com {atendimento.Codigos.Count} código(s).", avisos);

    public static string DesfechoSubstituicao(SessaoLancadaNoDia sessao, IReadOnlyList<string> avisos)
        => ComAvisos($"Horário encerrado pela sessão nº {sessao.Numero}.", avisos);

    // ---------- Remarcou e Cancelou (dez/2026, "nenhum horário sem desfecho") ----------

    /// <summary>Remarcar e cancelar são do balcão (o mesmo bit da falta).</summary>
    public static bool PodeRemarcarOuCancelar(bool resolvida) => !resolvida;

    /// <summary>
    /// "Outro desfecho ▾" (QA do Design, dez/2026): a linha mostra os dois desfechos do dia a dia (lançar/encerrar e
    /// falta) e o menu guarda os outros dois. Sem o bit, o item aparece desabilitado com o motivo.
    /// </summary>
    public static IReadOnlyList<ItemDeMenu<OutroDesfecho>> OutrosDesfechos(bool podeEditarAgenda)
    {
        var motivo = podeEditarAgenda ? null : "Seu acesso não permite mexer na agenda.";
        return
        [
            new(OutroDesfecho.Remarcou, "Remarcou", "calendario", motivo),
            new(OutroDesfecho.Cancelou, "Cancelou…", "cancelar", motivo)
        ];
    }

    /// <summary>"Era 24/11 14:00": o quando antigo, sob o título do formulário de remarcação.</summary>
    public static string EraQuando(DateTime era) => "Era " + era.ToString("dd/MM HH:mm", PtBr);

    /// <summary>
    /// A remarcação aberta pelo desfecho "Remarcou" recusa a MESMA data e hora: salvar sem mudar fecharia o desfecho
    /// sem remarcar nada.
    /// </summary>
    public static string? RecusaDaRemarcacao(DateTime era, DateTime nova)
        => era == nova ? "Escolha a nova data ou hora." : null;

    // ---------- A conferência de UM profissional (o link do Repasses, dez/2026) ----------

    public static string SubtituloDoProfissional(FiltroDaConferencia f)
        => $"Horários de {f.Profissional} sem desfecho em {f.Competencia.ToString("MM/yyyy", PtBr)}. Um clique resolve cada um.";

    /// <summary>A carência que faz a conferência terminar onde a trava termina (ontem, ou o fim da competência).</summary>
    public static int CarenciaDoFiltro(FiltroDaConferencia f, DateOnly hoje)
        => Math.Max(0, hoje.DayNumber - DateOnly.FromDateTime(Periodo(f, hoje).Fim).DayNumber);

    /// <summary>A janela que faz a conferência começar onde a trava começa (o dia 1 da competência).</summary>
    public static int JanelaDoFiltro(FiltroDaConferencia f, DateOnly hoje)
        => Math.Max(1, hoje.DayNumber - DateOnly.FromDateTime(Periodo(f, hoje).Inicio).DayNumber);

    /// <summary>Só os horários do profissional; os órfãos (realizados sem atendimento) não travam o repasse e saem.</summary>
    public static ConciliacaoDaAgenda DoProfissional(ConciliacaoDaAgenda c, FiltroDaConferencia f)
        => c with { Parados = c.Parados.Where(p => p.ProfissionalId == f.ProfissionalId).ToList(), Orfaos = [] };

    private static (DateTime Inicio, DateTime Fim) Periodo(FiltroDaConferencia f, DateOnly hoje)
        => Modelos.TravaDoRepasse.Periodo(f.Competencia, f.Competencia.AddMonths(1).AddDays(-1), hoje.ToDateTime(TimeOnly.MinValue));

    /// <summary>O título do formulário de remarcação aberto a partir da conferência.</summary>
    public static string TituloDaRemarcacao(HorarioParado h) => $"Remarcar o horário de {DataHora(h.DataHora)}";

    public const string TituloCancelar = "Quem cancelou?";

    /// <summary>As duas respostas, na ordem do <see cref="QuemDaOpcao"/>.</summary>
    public static IReadOnlyList<string> OpcoesQuemCancelou { get; } = ["O paciente cancelou", "A clínica cancelou"];

    public static string PerguntaQuemCancelou(HorarioParado h)
        => $"O horário de {DataHora(h.DataHora)} de {h.Paciente} foi cancelado por quem?";

    /// <summary>A opção escolhida vira o valor gravado (<see cref="QuemCancelou"/>); fora da lista, nulo.</summary>
    public static string? QuemDaOpcao(int? opcao) => opcao switch
    {
        0 => QuemCancelou.Paciente,
        1 => QuemCancelou.Clinica,
        _ => null
    };

    public const string TituloMotivo = "Motivo do cancelamento";

    public static string PerguntaMotivo(string quem)
        => $"Cancelado {QuemCancelou.Rotulo(quem)}. Qual foi o motivo? (vai para o horário e para a trilha)";

    public static string DesfechoCancelamento(string quem, string motivo, IReadOnlyList<string> avisos)
        => ComAvisos($"Cancelado {QuemCancelou.Rotulo(quem)}: {motivo}.", avisos);

    public static string DesfechoRemarcacao(IReadOnlyList<string> avisos)
        => ComAvisos("Remarcado. O dia antigo guarda o rastro, ligado ao horário novo.", avisos);

    private static string ComAvisos(string frase, IReadOnlyList<string> avisos)
        => avisos.Count > 0 ? frase + " " + string.Join(" ", avisos) : frase;

    private static string Numeros(HorarioParado h) => string.Join(" ou ", h.SessoesDoDia.Select(s => s.Numero));

    private static string Data(DateOnly d) => d.ToString("dd/MM/yyyy", PtBr);

    private static string Data(DateTime d) => d.ToString("dd/MM/yyyy", PtBr);

    private static string DataHora(DateTime d) => d.ToString("dd/MM/yyyy HH:mm", PtBr);
}

/// <summary>Os desfechos do menu "Outro desfecho ▾" da conferência.</summary>
public enum OutroDesfecho { Remarcou, Cancelou }

/// <summary>A conferência de um profissional numa competência (o 1º dia do mês).</summary>
public sealed record FiltroDaConferencia(int ProfissionalId, string Profissional, DateOnly Competencia);
