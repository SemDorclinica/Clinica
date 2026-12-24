using Clinica.Application.Formatacao;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que o formulário do horário acabou de GRAVAR (D251, homologação 23/12/2026): cada porta que o abre diz o
/// desfecho sem adivinhar de quem é nem reler o banco. <see cref="Antes"/> nulo é horário que nasceu agora.
/// </summary>
public sealed record HorarioGravado(string Paciente, DateTime Quando, DateTime? Antes, IReadOnlyList<string> Avisos)
{
    /// <summary>A data ou a hora mudou. Os segundos não contam: o importado pode tê-los, e o formulário grava HH:mm.</summary>
    public bool MudouDeHora => Antes is { } antes && (Quando - antes).Duration() >= TimeSpan.FromMinutes(1);
}

/// <summary>
/// O que o FORMULÁRIO DO HORÁRIO da agenda (out/2026 — era o <c>AgendamentoEdicaoViewModel</c>
/// do WPF, que saiu; hoje o <c>AgendamentoForm</c> Blazor) AFIRMA e DECIDE: o título por porta, a leitura da
/// hora e da duração, a ordem das recusas do Salvar, o aviso de horário sem dono na edição e a
/// capa do que o paciente já tem no dia. Mora aqui, e não no Razor, pela regra da casa: o que a
/// tela afirma precisa morar onde o <c>dotnet test</c> alcança.
/// </summary>
public static class AgendamentoNaTela
{
    public const string TituloNovo = "Novo horário";
    public const string TituloRemarcar = "Remarcar horário";

    /// <summary>O formulário do "Reabrir este horário" (D62, homologação 19/12/2026): era "Remarcar horário".</summary>
    public const string TituloReabrir = "Reabrir horário";

    /// <summary>
    /// O aviso do fim do Remarcar pela janela do horário (D62): era só "Agenda atualizada.", e o lápis do Dia
    /// dizia de quem era o horário. Agora as duas portas dizem de quem e para quando.
    /// </summary>
    public static string AvisoRemarcado(string? paciente, DateTime? novo, IReadOnlyList<string> avisos, bool reaberto = false)
    {
        // Homologação da 108: o horário que a recepção REABRIU não foi remarcado; o aviso diz o verbo do botão.
        var frase = $"Horário{(string.IsNullOrWhiteSpace(paciente) ? "" : $" de {paciente}")}"
            + (novo is { } q ? $" {(reaberto ? "reaberto" : "remarcado")} para {q:dd/MM/yyyy} às {q:HH:mm}" : reaberto ? " reaberto" : " atualizado");
        return avisos.Count == 0 ? frase + "." : $"{frase} — {string.Join(" ", avisos)}";
    }

    /// <summary>
    /// A frase do fim do Salvar, a mesma em toda porta (lápis do Dia, janela do horário, Grade, lista de espera e
    /// WhatsApp). D251: mudou a data ou a hora, "remarcado para"; mudou só quem atende, a sala ou a observação,
    /// "atualizado"; horário que nasceu agora, "marcado para".
    /// </summary>
    public static string AvisoDoHorario(HorarioGravado g, bool reaberto = false)
    {
        if (g.Antes is not null) return AvisoRemarcado(g.Paciente, reaberto || g.MudouDeHora ? g.Quando : null, g.Avisos, reaberto);
        var frase = $"Horário de {g.Paciente} marcado para {g.Quando:dd/MM/yyyy} às {g.Quando:HH:mm}";
        return g.Avisos.Count == 0 ? frase + "." : $"{frase} — {string.Join(" ", g.Avisos)}";
    }

    /// <summary>
    /// O título vem da PORTA: horário novo usa o título de quem abriu ("Chamar Fulano da lista
    /// de espera") ou "Novo horário"; horário que já existe usa o da edição ("Editar o horário",
    /// pela lista do dia) ou "Remarcar horário", pela grade. Rótulo fixo mente numa das duas
    /// portas — a lição de <c>RotulosDeAbrir</c>.
    /// </summary>
    public static string Titulo(bool edicao, string? tituloDaPorta, string? tituloDaEdicao)
        => edicao
            ? (string.IsNullOrWhiteSpace(tituloDaEdicao) ? TituloRemarcar : tituloDaEdicao!)
            : (string.IsNullOrWhiteSpace(tituloDaPorta) ? TituloNovo : tituloDaPorta!);

    /// <summary>A hora digitada ("HH:mm") — a MESMA leitura do formulário WPF (<c>TimeOnly.TryParse</c>).</summary>
    public static bool TentarLerHora(string? hora, out TimeOnly lida)
        => TimeOnly.TryParse(hora?.Trim(), out lida);

    /// <summary>Dia + hora digitada; falso quando a hora não é legível.</summary>
    public static bool TentarMontarDataHora(DateOnly data, string? hora, out DateTime dataHora)
    {
        dataHora = default;
        if (!TentarLerHora(hora, out var h)) return false;
        dataHora = data.ToDateTime(h);
        return true;
    }

    /// <summary>A duração digitada: vazio ou inválido = nulo (o padrão do profissional).</summary>
    public static int? DuracaoInformada(string? duracao) => AtendimentoDoBalcaoNaTela.DuracaoInformada(duracao?.Trim());

    public const string DicaDuracao = "Vazio = padrão do profissional.";

    public const string RecusaSemPaciente = "Escolha o paciente.";
    public const string RecusaSemModalidade = "Escolha a modalidade.";
    public const string RecusaSemEspecialidade = "Consulta precisa de especialidade.";
    public const string RecusaHora = "Horário inválido. Use HH:mm (ex.: 14:30).";
    public const string RecusaDuracao = "A duração precisa ser um número de minutos maior que zero.";

    /// <summary>
    /// A metade VISÍVEL da recusa do <c>AgendaService.AgendarAsync</c> (parcela 95): horário
    /// MARCADO precisa de dono. A frase é a do formulário WPF.
    /// </summary>
    public const string RecusaSemProfissional =
        "Escolha quem vai atender: sem profissional o horário não aparece na agenda de ninguém e fica fora do repasse.";

    /// <summary>
    /// "Recebido agora, no balcão" vem marcado? Só ao MARCAR no balcão. Na edição não se presume
    /// pagamento novo, e no CHAMAR da lista de espera a conversa é quase sempre por telefone
    /// (homologação 11/12/2026, R15-A3: vinha marcado e exigia valor e forma de pagamento).
    /// </summary>
    public static bool ReceberAgoraDePartida(bool edicao, bool podeReceber, bool daListaDeEspera)
        => !edicao && podeReceber && !daListaDeEspera;

    /// <summary>
    /// As recusas do Salvar, na ORDEM do formulário WPF — a primeira que falhar é a que a
    /// pessoa lê. Nulo = pode gravar. O encaixe e a EDIÇÃO passam sem profissional: o encaixe é
    /// o paciente no balcão, e mover um horário não escolhe quem atende (os importados podem não
    /// ter ninguém).
    /// </summary>
    public static string? RecusaAoSalvar(bool temPaciente, bool temModalidade, bool ehConsulta,
        bool temEspecialidade, DateOnly data, string? hora, string? duracao,
        bool edicao, bool encaixe, bool temProfissional)
    {
        if (!temPaciente) return RecusaSemPaciente;
        if (!temModalidade) return RecusaSemModalidade;
        if (ehConsulta && !temEspecialidade) return RecusaSemEspecialidade;
        if (!TentarMontarDataHora(data, hora, out _)) return RecusaHora;
        if (!string.IsNullOrWhiteSpace(duracao)
            && (!int.TryParse(duracao.Trim(), out var minutos) || minutos <= 0))
            return RecusaDuracao;
        if (LimitesDaMarcacao.RecusaDaDuracao(DuracaoInformada(duracao)) is { } longa) return longa;
        if (!encaixe && !edicao && !temProfissional) return RecusaSemProfissional;
        return null;
    }

    /// <summary>
    /// EDITANDO um horário que ficou sem dono: AVISO (marcar recusa; editar não pode, os
    /// importados nasceram assim). Só DEPOIS de o horário ter sido lido — antes disso o aviso
    /// piscaria em toda edição, inclusive nos horários que TÊM dono.
    /// </summary>
    public static bool AvisarSemProfissional(bool edicao, bool horarioCarregado, bool temProfissional)
        => edicao && horarioCarregado && !temProfissional;

    public const string AvisoSemProfissionalNaEdicao =
        "Sem profissional este horário não aparece na agenda de quem atende nem entra no repasse.";

    /// <summary>
    /// A permissão do Salvar. Com a chave "guia no agendamento" ligada, CRIAR horário cria o
    /// atendimento e as guias — o ato que <c>LancarAtendimento</c> nomeia; editar não cria
    /// atendimento e fica só com <c>EditarAgenda</c>. Os bits somados são um E.
    /// </summary>
    public static Permissao PermissaoParaSalvar(bool edicao, bool chaveGuiaNoAgendamento)
        => !edicao && chaveGuiaNoAgendamento
            ? Permissao.EditarAgenda | Permissao.LancarAtendimento
            : Permissao.EditarAgenda;

    public static string AtoDoSalvar(bool edicao, bool chaveGuiaNoAgendamento)
        => !edicao && chaveGuiaNoAgendamento ? "marcar e registrar o atendimento" : "mexer na agenda";

    /// <summary>A recusa da ficha sem convênio com a chave ligada (parcela 92) — a frase do WPF.</summary>
    public static string RecusaSemConvenio(string paciente)
        => $"{paciente} está sem convênio, e com o registro na marcação ligado marcar já registra o atendimento. "
           + "Escolha o convênio do paciente para marcar — ou marque este horário como Particular, se ele paga do bolso.";

    /// <summary>
    /// A CAPA do que o paciente já tem no dia escolhido (parcela 70), pelo MESMO ponto único do
    /// Novo atendimento (<c>CapasDoDiaAsync</c>). O verbo é MARCAR: esta é a porta de marcação.
    /// </summary>
    public static string? AvisoJaLancado(IReadOnlyList<CapaDoDia> capas, DateOnly data)
        => capas.Count == 0
            ? null
            : $"Já lançado em {data:dd/MM}: "
              + string.Join(" · ", capas.Select(c => $"{NumeroDoAtendimento.Escrever(c.Numero)} ({c.Descricao})"))
              + ". Marcar de novo cria OUTRO atendimento.";

    public const string ElegibilidadeNaoConferida = "Não foi possível conferir carteirinha e cota agora.";

    /// <summary>
    /// A conferência de choque não respondeu. Nada impede marcar (set/2026), mas a lista de
    /// avisos não pode se passar por "horário livre": é o terceiro estado, escrito.
    /// </summary>
    public const string ConflitosNaoConferidos =
        "Não foi possível conferir quem já está neste horário agora — nada impede marcar, mas os avisos podem estar incompletos.";

    /// <summary>
    /// O rótulo do profissional no combo. O que está INATIVO só entra na lista quando já é o
    /// dono do horário em edição — "quem não edita, PRESERVA": tirá-lo do combo faria o Salvar
    /// gravar o horário sem dono.
    /// </summary>
    public static string RotuloProfissional(Profissional p) => p.Ativo ? p.Rotulo : $"{p.Rotulo} (inativo)";

    public static string RotuloSala(Sala s) => s.Ativa ? s.Nome : $"{s.Nome} (inativa)";
}

/// <summary>
/// O formulário de ENTRADA NA LISTA DE ESPERA (out/2026 — o <c>ListaEsperaEdicaoViewModel</c>
/// do WPF, agora <c>ListaEsperaForm</c> Blazor): os turnos oferecidos e as frases da tela.
/// </summary>
public static class ListaEsperaNaTela
{
    public const string Titulo = "Entrar na lista de espera";

    public const string Subtitulo =
        "Quanto mais preferências você registrar, mais fácil achar quem serve para o horário que vagar.";

    public const string DicaProfissional = "Em branco = qualquer um (chama mais rápido).";

    public const string RecusaSemPaciente = "Escolha o paciente.";

    /// <summary>Os turnos, na ordem do formulário, com o rótulo de <see cref="RotulosEnum"/> (nunca o enum cru).</summary>
    public static IReadOnlyList<(PeriodoPreferido Valor, string Nome)> Periodos { get; } =
    [
        (PeriodoPreferido.Qualquer, RotulosEnum.De(PeriodoPreferido.Qualquer)),
        (PeriodoPreferido.Manha, RotulosEnum.De(PeriodoPreferido.Manha)),
        (PeriodoPreferido.Tarde, RotulosEnum.De(PeriodoPreferido.Tarde))
    ];

    public const string Desfecho = "Paciente entrou na lista de espera.";

    /// <summary>
    /// "Quem chamar?" sem ninguém que sirva (R15-D1): a resposta fica ESCRITA na janela do horário — antes era uma
    /// notificação de 4 s e a janela fechava junto, e a recepção via só a janela sumir.
    /// </summary>
    public static string NinguemServe(DateTime horario)
        => $"Ninguém da lista de espera serve para {horario.ToString("dd/MM HH:mm", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} "
           + "(turno, janela de datas ou profissional pedido).";

    /// <summary>
    /// O dia em que o "Chamar" abre (R23-D2): o paciente pediu "14/12 a 31/12" e o formulário abria em hoje, fora
    /// da janela. Abre no dia da agenda de trás, a não ser que a janela comece depois dele: aí, no primeiro dia da janela.
    /// (Janela já vencida não chega aqui: o pedido some da lista.)
    /// </summary>
    public static DateOnly DiaParaChamar(DateOnly diaDaAgenda, DateOnly? disponivelDe)
        => disponivelDe is { } de && diaDaAgenda < de ? de : diaDaAgenda;

    /// <summary>
    /// Recusa que vem da LISTA (outra aba já chamou ou tirou o paciente — R23-D3): além do aviso no pé do formulário,
    /// ela sobe como aviso flutuante, porque o pé fica abaixo da área visível e o botão parecia não fazer nada.
    /// </summary>
    public static bool EhRecusaDaLista(string? mensagem)
        => mensagem is ListaEsperaService.RecusaJaChamado or ListaEsperaService.RecusaJaSaiu;
}
