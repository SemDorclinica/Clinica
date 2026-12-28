using System.Globalization;
using Clinica.Crm.Contracts;
using Clinica.Domain;

namespace Clinica.Application.Servicos;

/// <summary>
/// Uma opção da saudação, como filtro da lista: o nome que o paciente escolheu no WhatsApp ("Clínica Mater Yang") e a
/// etiqueta que a escolha dele põe na conversa (<c>setor-…</c>, o <see cref="AppGreetingOption.LabelId"/>).
/// </summary>
public sealed record OpcaoDoFiltro(string Rotulo, string EtiquetaId);

/// <summary>
/// O filtro da lista, UM por vez, como os do WhatsApp: todas as conversas abertas, só as não lidas ou só as de uma opção
/// da saudação. <see cref="Opcao"/> é a etiqueta da opção.
/// </summary>
public sealed record FiltroDaCaixa(bool SoNaoLidas = false, string? Opcao = null)
{
    public static readonly FiltroDaCaixa Todas = new();
    public static readonly FiltroDaCaixa NaoLidas = new(SoNaoLidas: true);
    public static FiltroDaCaixa DaOpcao(string etiquetaId) => new(Opcao: etiquetaId);
}

/// <summary>Os números do seletor (Todas, Não lidas) e de cada opção da saudação, sempre sobre a caixa inteira.</summary>
public sealed record ContagemDaCaixa(int Todas, int NaoLidas, IReadOnlyDictionary<string, int> PorOpcao)
{
    public int DaOpcao(string etiquetaId) => PorOpcao.TryGetValue(etiquetaId, out var n) ? n : 0;
}

/// <summary>
/// A CAIXA ÚNICA DO WHATSAPP (dez/2026, proposta "Conversas do WhatsApp" aprovada pelo dono). Uma secretária atende o
/// WhatsApp inteiro: não há dono da conversa, fila nem transferência. A lista é UMA, como no WhatsApp:
/// <list type="bullet">
/// <item><b>Na caixa</b> fica toda conversa aberta e não resolvida (<see cref="EstaNaCaixa"/>), a mais recente no topo.
/// A janela de 24 h não separa nada: o aviso aparece só ao enviar.</item>
/// <item><b>Os filtros</b> são Todas, Não lidas e as opções da saudação (<see cref="Opcoes"/>): a escolha do paciente põe a
/// etiqueta da opção na conversa, e é por ela que o filtro acha. Quem não escolheu fica só em Todas (e em Não lidas
/// até a recepção abrir).</item>
/// <item><b>Resolver</b> tira a conversa da caixa; a busca ainda a acha, com "Resolvida dd/MM". Mensagem nova do paciente a
/// devolve ao topo sozinha (regra do CRM).</item>
/// </list>
/// </summary>
public static partial class ConversasNaTela
{
    /// <summary>A conversa está na caixa: aberta e não resolvida. Fechada por inatividade ou resolvida, só a busca acha.</summary>
    public static bool EstaNaCaixa(AppConversationSummary c) => !c.Closed && !Resolvida(c.InboxState, c.ResolvedAt);

    /// <summary>A conversa aberta foi marcada como resolvida (o botão do cabeçalho vira "Reabrir").</summary>
    public static bool EstaResolvida(AppConversation c) => Resolvida(c.InboxState, c.ResolvedAt);

    /// <summary>
    /// A situação vem do CRM (<c>InboxState</c>: resolved, window-closed ou attend); num CRM antigo, sem ela, vale a marca
    /// <c>ResolvedAt</c>. A janela fechada não tira ninguém da caixa.
    /// </summary>
    private static bool Resolvida(string? doCrm, DateTimeOffset? resolvidaEm) => doCrm switch
    {
        "resolved" => true,
        "window-closed" or "attend" => false,
        _ => resolvidaEm is not null
    };

    /// <summary>
    /// As opções da saudação que viram filtro: só com a saudação LIGADA e só as que têm etiqueta, na ordem da mensagem.
    /// Sem saudação (desligada, ou um CRM antigo sem opções), a lista fica com Todas e Não lidas.
    /// </summary>
    public static IReadOnlyList<OpcaoDoFiltro> Opcoes(AppGreeting? saudacao)
        => saudacao is { Enabled: true, Options: { } opcoes }
            ? opcoes.Where(o => !string.IsNullOrWhiteSpace(o.LabelId) && !string.IsNullOrWhiteSpace(o.Label))
                .DistinctBy(o => o.LabelId.Trim(), StringComparer.Ordinal)
                .Select(o => new OpcaoDoFiltro(o.Label.Trim(), o.LabelId.Trim())).ToList()
            : [];

    /// <summary>A opção que o paciente escolheu: a primeira, na ordem da saudação, cuja etiqueta está na conversa.</summary>
    public static OpcaoDoFiltro? OpcaoDa(string[]? etiquetas, IReadOnlyList<OpcaoDoFiltro> opcoes)
        => etiquetas is { Length: > 0 } e ? opcoes.FirstOrDefault(o => e.Contains(o.EtiquetaId, StringComparer.Ordinal)) : null;

    /// <summary>O texto da opção na linha e no cabeçalho. Sem opções configuradas, nada; com elas, "Sem opção escolhida".</summary>
    public static string? TextoDaOpcao(string[]? etiquetas, IReadOnlyList<OpcaoDoFiltro> opcoes)
        => opcoes.Count == 0 ? null : OpcaoDa(etiquetas, opcoes)?.Rotulo ?? SemOpcao;

    public const string SemOpcao = "Sem opção escolhida";

    /// <summary>
    /// A lista da tela. Sem busca: a caixa, no filtro escolhido. Com busca, entram também as resolvidas e as fechadas por
    /// inatividade (é assim que o histórico volta), ainda no filtro escolhido. A busca acha pelo nome da conversa ou da
    /// ficha (sem caixa nem acento), pelos dígitos do telefone (a partir de <see cref="DigitosParaBuscarTelefone"/>) e pela
    /// ÚLTIMA mensagem da conversa (a prévia do CRM, que já pula a mensagem automática). A mais recente no topo.
    /// </summary>
    public static IReadOnlyList<AppConversationSummary> Filtrar(IEnumerable<AppConversationSummary> conversas,
        FiltroDaCaixa filtro, string? busca = null)
    {
        var termo = busca?.Trim() ?? "";
        var digitos = Telefone.Normalizar(termo);
        return conversas
            .Where(c => (termo.Length > 0 || EstaNaCaixa(c))
                && (!filtro.SoNaoLidas || c.Unread > 0)
                && (filtro.Opcao is not { } opcao || c.Labels is { } e && e.Contains(opcao, StringComparer.Ordinal))
                && (termo.Length == 0 || Contem(c.Name, termo) || Contem(c.PatientName, termo) || Contem(c.Preview, termo)
                    || digitos.Length >= DigitosParaBuscarTelefone && Telefone.Normalizar(c.Contact).Contains(digitos, StringComparison.Ordinal)))
            .OrderByDescending(c => c.UpdatedAt.UtcTicks).ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Os números do seletor e das opções: todos sobre a caixa, como no WhatsApp (o filtro ligado não os muda).</summary>
    public static ContagemDaCaixa Contar(IEnumerable<AppConversationSummary> conversas, IReadOnlyList<OpcaoDoFiltro> opcoes)
    {
        var caixa = conversas.Where(EstaNaCaixa).ToList();
        var porOpcao = opcoes.ToDictionary(o => o.EtiquetaId,
            o => caixa.Count(c => c.Labels is { } e && e.Contains(o.EtiquetaId, StringComparer.Ordinal)), StringComparer.Ordinal);
        return new(caixa.Count, caixa.Count(c => c.Unread > 0), porOpcao);
    }

    /// <summary>O número no seletor e na opção: nada quando é zero, e "99+" acima de 99 (o botão não cresce).</summary>
    public static string? NumeroDoFiltro(int n) => n switch
    {
        <= 0 => null,
        > 99 => "99+",
        _ => n.ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>O vazio da lista: a busca que não achou, o filtro sem ninguém ou a caixa vazia.</summary>
    public static (string Titulo, string Texto) Vazio(FiltroDaCaixa filtro, string? rotuloDaOpcao, bool comBusca)
        => comBusca ? ("Nenhuma conversa encontrada", "Confira o nome, o telefone ou uma palavra da última mensagem.")
            : filtro.SoNaoLidas ? ("Tudo lido", "Nenhuma conversa com mensagem por abrir.")
            : filtro.Opcao is not null ? ($"Nenhuma conversa em {rotuloDaOpcao ?? "esta opção"}", "Quando um paciente escolher esta opção, a conversa aparece aqui.")
            : ("Nenhuma conversa aberta", "As conversas aparecem aqui assim que chegam. As resolvidas, a busca acha.");

    /// <summary>
    /// Há quanto o paciente espera resposta, para o rodapé da linha ("27 min"): na caixa, fora do menu da saudação, a ÚLTIMA
    /// fala é dele (a mensagem automática não conta como resposta: a prévia do CRM a pula) e a recepção já abriu a conversa
    /// (a não lida já se destaca pelo número). Menos de um minuto, nada.
    /// </summary>
    public static string? Aguardando(AppConversationSummary c, DateTimeOffset agora)
    {
        if (!EstaNaCaixa(c) || c.AwaitingMenu || c.Unread > 0 || !PacienteJaEscreveu(c.LastIncoming)
            || !string.Equals(c.PreviewDirection, "in", StringComparison.OrdinalIgnoreCase))
            return null;
        var espera = agora - c.LastIncoming;
        return espera < TimeSpan.FromMinutes(1) ? null : Duracao(espera);
    }

    /// <summary>
    /// A etiqueta da conversa que a BUSCA trouxe de fora da caixa (Design, dez/2026): "Resolvido" (check) ou "Agendado" (calendário),
    /// verde, ou "Encerrada" (neutra, sem ícone) para a fechada por inatividade. Sem data na etiqueta: quem e quando vão na dica
    /// ("Resolvido por Flavia em 16/12 às 18:11"), que o leitor de tela também lê. Na caixa, nada.
    /// </summary>
    public static SeloDoWhatsApp? ForaDaCaixa(AppConversationSummary c, DateTimeOffset agora, IReadOnlyDictionary<string, string>? agentes = null)
    {
        if (EstaNaCaixa(c)) return null;
        var resolvida = Resolvida(c.InboxState, c.ResolvedAt);
        var quando = resolvida ? c.ResolvedAt ?? c.ClosedAt : c.ClosedAt;
        var em = quando is { } q ? " em " + DiaEHora(q.ToOffset(agora.Offset), agora) : "";
        if (!resolvida) return new("Encerrada", "neutro", null, "Encerrada por inatividade" + em);
        var agendada = string.Equals(c.ResolvedReason, "scheduled", StringComparison.OrdinalIgnoreCase);
        string? quem = null;
        if (c.ResolvedBy is { } id) agentes?.TryGetValue(id, out quem);
        var por = string.IsNullOrWhiteSpace(quem) ? "" : " por " + PrimeiroNome(quem);
        return agendada
            ? new("Agendado", "sucesso", "calendario", $"Agendado{por}{em}")
            : new("Resolvido", "sucesso", "check", $"Resolvido{por}{em}");
    }

    private static string PrimeiroNome(string nome) => nome.Trim().Split(' ', 2)[0];

    /// <summary>"16/12 às 18:11"; de outro ano, "16/12/2025 às 18:11".</summary>
    private static string DiaEHora(DateTimeOffset d, DateTimeOffset agora)
        => $"{DiaCurto(d, agora)} às {d.ToString("HH:mm", PtBr)}";

    /// <summary>"28/11"; de outro ano, "28/11/2025".</summary>
    private static string DiaCurto(DateTimeOffset d, DateTimeOffset agora)
        => d.ToString(d.Year == agora.Year ? "dd/MM" : "dd/MM/yyyy", PtBr);

    /// <summary>
    /// A nota interna é um recado de situação ("resolvido", "agendado")? A recepção usava a nota como marcação, e a nota só guarda
    /// texto: a tela oferece o clique que resolve de verdade. Mesma regra do CRM (SituacaoDaConversa.DaNota): "não resolvido" não conta.
    /// </summary>
    public static bool NotaDizResolvido(string? texto)
    {
        var d = (texto ?? "").ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var t = System.Text.RegularExpressions.Regex.Replace(
            new string(d.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()), @"\s+", " ").Trim(' ', '.', '!', ',', ';');
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"\bnao (foi )?(resolvid|resovlid)")) return false;
        return System.Text.RegularExpressions.Regex.IsMatch(t, @"\b(resolvid|resovlid|agendad)");
    }

    /// <summary>
    /// Um envio ainda a caminho (o relógio no balão): o CRM recusa resolver até ele sair ("Aguarde o envio em andamento"),
    /// então o Resolver espera desligado em vez de dar um erro.
    /// </summary>
    public static bool EnvioEmAndamento(AppConversation c) => c.Messages.Any(m => m.Status == "sending");

    /// <summary>
    /// As etiquetas da faixa sob o cabeçalho: as da conversa menos as das opções da saudação (a opção já aparece sob o nome).
    /// Sem nenhuma, a faixa não aparece.
    /// </summary>
    public static IReadOnlyList<AppLabel> EtiquetasAlemDaOpcao(IEnumerable<string>? ids, IReadOnlyList<AppLabel> daClinica,
        IReadOnlyList<OpcaoDoFiltro> opcoes)
        => EtiquetasDa(ids, daClinica).Where(e => !opcoes.Any(o => string.Equals(o.EtiquetaId, e.Id, StringComparison.Ordinal))).ToList();

    /// <summary>
    /// O aviso de depois de resolver, com o Desfazer ao lado: o que aconteceu primeiro e inteiro ("Conversa resolvida"), o nome
    /// embaixo — no celular é o nome que cede, com reticências, e nunca o "resolvida" nem o Desfazer (QA da Design, dez/2026).
    /// </summary>
    public static (string Titulo, string Nome) AvisoDaResolvida(AppConversation c) => ("Conversa resolvida", NomeDaConversa(c));

    /// <summary>
    /// O centro sem conversa aberta: quantas a caixa tem. A conta é a da caixa inteira, não a do filtro; com filtro ou busca
    /// ligados, o "no total" diz isso, senão "12 conversas abertas" ao lado de uma lista de 3 parece conta errada (QA da
    /// Design, dez/2026).
    /// </summary>
    public static (string Titulo, string Texto) SemConversaAberta(int abertas, bool comFiltro = false)
    {
        var n = abertas.ToString(CultureInfo.InvariantCulture);
        return ("Escolha uma conversa", (abertas, comFiltro) switch
        {
            ( <= 0, _) => "Nenhuma conversa aberta",
            (1, false) => "1 conversa aberta",
            (1, true) => "1 aberta no total",
            (_, false) => $"{n} conversas abertas",
            (_, true) => $"{n} abertas no total"
        });
    }
}
