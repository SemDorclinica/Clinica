using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// As campanhas da clínica (features 11 e a metade que faltava da 02): confirmação da
/// sessão, NPS pós-atendimento e recall de quem sumiu.
///
/// O serviço GERA e REGISTRA; quem envia é a tela, pelo WhatsApp do balcão. Não há
/// robô mandando mensagem sozinho de propósito: o número é o WhatsApp pessoal da
/// clínica, e disparo automático por ali é a receita certa para o número ser
/// bloqueado. O que a parcela automatiza é o TRABALHO — descobrir quem contatar,
/// escrever a mensagem e não deixar ninguém de fora — e não o clique.
///
/// A LINHA DA LGPD, que vale para as três campanhas:
/// confirmar a PRÓPRIA sessão marcada é transacional (o paciente pediu o horário; avisar
/// sobre ele não é marketing) e não exige consentimento. NPS e recall são comunicação
/// ativa da clínica e SÓ saem com <see cref="FinalidadeConsentimento.ComunicacaoEMarketing"/>
/// vigente. Quem não consentiu não é escondido: aparece contado no resultado da rodada,
/// para a clínica ir colher o consentimento no balcão.
/// </summary>
public sealed class CampanhaService
{
    private readonly IClinicaRepositorio _repo;

    /// <summary>Dias sem vir a partir dos quais o paciente entra no recall, por padrão.</summary>
    public const int DiasInatividadePadrao = 60;

    public CampanhaService(IClinicaRepositorio repo) => _repo = repo;

    // ==================== Confirmação de sessão (feature 02) ====================

    /// <summary>
    /// Gera os contatos de confirmação das sessões de um dia. Roda quantas vezes
    /// quiser: a origem (o próprio agendamento) impede a segunda rodada de duplicar.
    ///
    /// Só entram horários ainda EM PÉ — quem já foi atendido, cancelou ou faltou não
    /// tem o que confirmar.
    /// </summary>
    public async Task<ResultadoCampanha> GerarConfirmacoesAsync(
        DateOnly dia, CancellationToken ct = default)
    {
        var agendamentos = (await _repo.AgendamentosNoPeriodoAsync(
                dia.ToDateTime(TimeOnly.MinValue), dia.ToDateTime(TimeOnly.MaxValue), ct))
            .Where(a => a.Status == StatusAgendamento.Agendado)
            .ToList();

        var origens = agendamentos
            .Select(a => ContatoCampanha.OrigemDeAgendamento(a.Id))
            .ToList();
        var existentes = (await _repo.OrigensDeContatoAsync(
            TipoContato.ConfirmacaoSessao, origens, ct)).ToHashSet();

        // As contagens são em LINHAS da tela: o casal vira uma linha só (ConfirmacoesNaTela.Montar), então conta
        // uma vez (bateria leiga, 08/12: "as 6 sessões já estavam" com 5 linhas na lista).
        var chavesGeradas = new HashSet<string>();
        var chavesExistentes = new HashSet<string>();
        int semTelefone = 0;

        foreach (var agendamento in agendamentos)
        {
            var origem = ContatoCampanha.OrigemDeAgendamento(agendamento.Id);
            var chave = Modelos.CasalNaAgenda.ChaveDeContagem(agendamento);
            if (existentes.Contains(origem)) { chavesExistentes.Add(chave); continue; }

            // Sem telefone o contato ainda é criado: a recepção pode ligar, e a linha
            // fica na tela como pendência de cadastro em vez de desaparecer.
            if (!TemTelefone(agendamento.Paciente)) semTelefone++;

            await _repo.AdicionarContatoAsync(new ContatoCampanha
            {
                PacienteId = agendamento.PacienteId,
                Tipo = TipoContato.ConfirmacaoSessao,
                Origem = origem,
                AgendamentoId = agendamento.Id,
                Referencia = DateOnly.FromDateTime(agendamento.DataHora)
            }, ct);
            chavesGeradas.Add(chave);
        }

        if (chavesGeradas.Count > 0) await _repo.SalvarAsync(ct);

        // O casal com um lado novo e o outro já na rodada conta como novo (a linha dele mudou).
        chavesExistentes.ExceptWith(chavesGeradas);
        return new ResultadoCampanha(TipoContato.ConfirmacaoSessao, chavesGeradas.Count, chavesExistentes.Count, 0, semTelefone);
    }

    // ==================== NPS (feature 11) ====================

    /// <summary>
    /// Gera as pesquisas de satisfação dos atendimentos de um dia. Um contato por
    /// atendimento realizado, e só para quem consentiu receber comunicação.
    /// </summary>
    public async Task<ResultadoCampanha> GerarNpsAsync(
        DateOnly dia, CancellationToken ct = default)
    {
        var realizados = (await _repo.AgendamentosNoPeriodoAsync(
                dia.ToDateTime(TimeOnly.MinValue), dia.ToDateTime(TimeOnly.MaxValue), ct))
            .Where(a => a.Status == StatusAgendamento.Realizado && a.AtendimentoId is not null)
            .ToList();

        var origens = realizados
            .Select(a => ContatoCampanha.OrigemDeAtendimento(a.AtendimentoId!.Value))
            .ToList();
        var existentes = (await _repo.OrigensDeContatoAsync(TipoContato.Nps, origens, ct)).ToHashSet();

        var comConsentimento = (await _repo.PacientesComConsentimentoVigenteAsync(
            FinalidadeConsentimento.ComunicacaoEMarketing,
            realizados.Select(a => a.PacienteId).Distinct().ToList(),
            ct)).ToHashSet();

        int gerados = 0, jaExistiam = 0, semConsentimento = 0, semTelefone = 0;

        foreach (var agendamento in realizados)
        {
            var origem = ContatoCampanha.OrigemDeAtendimento(agendamento.AtendimentoId!.Value);
            if (existentes.Contains(origem)) { jaExistiam++; continue; }
            if (!comConsentimento.Contains(agendamento.PacienteId)) { semConsentimento++; continue; }
            if (!TemTelefone(agendamento.Paciente)) { semTelefone++; continue; }

            await _repo.AdicionarContatoAsync(new ContatoCampanha
            {
                PacienteId = agendamento.PacienteId,
                Tipo = TipoContato.Nps,
                Origem = origem,
                AgendamentoId = agendamento.Id,
                AtendimentoId = agendamento.AtendimentoId,
                Referencia = dia
            }, ct);
            gerados++;
        }

        if (gerados > 0) await _repo.SalvarAsync(ct);

        return new ResultadoCampanha(TipoContato.Nps, gerados, jaExistiam, semConsentimento, semTelefone);
    }

    /// <summary>Registra a nota que o paciente respondeu (0 a 10) e o comentário.</summary>
    public async Task<ContatoCampanha> RegistrarNotaAsync(
        int contatoId, int nota, string? comentario = null, CancellationToken ct = default)
    {
        if (!ContatoCampanha.NotaValida(nota))
            throw new ArgumentOutOfRangeException(nameof(nota),
                $"A nota do NPS vai de {ContatoCampanha.NotaMinima} a {ContatoCampanha.NotaMaxima}.");

        var contato = await _repo.ObterContatoAsync(contatoId, ct)
            ?? throw new InvalidOperationException("Contato não encontrado.");

        if (contato.Tipo != TipoContato.Nps)
            throw new InvalidOperationException("Só a pesquisa de NPS registra nota.");

        contato.Nota = nota;
        contato.Comentario = string.IsNullOrWhiteSpace(comentario) ? contato.Comentario : comentario.Trim();
        contato.Status = StatusContato.Respondido;
        contato.RespondidoEm = DateTime.Now;
        // Responder implica ter sido enviado — se a nota veio pelo telefone, o envio
        // pode nunca ter sido marcado, e sem isto a taxa de resposta passaria de 100%.
        contato.EnviadoEm ??= contato.RespondidoEm;

        await _repo.SalvarAsync(ct);
        return contato;
    }

    /// <summary>Resultado do NPS no período (pela data de referência do contato).</summary>
    public async Task<ResumoNps> NpsAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var contatos = await _repo.ContatosAsync(TipoContato.Nps, null, inicio, fim, ct);

        var respondidos = contatos.Where(c => c.Status == StatusContato.Respondido && c.Nota is not null).ToList();

        return new ResumoNps(
            Gerados: contatos.Count,
            Enviados: contatos.Count(c => c.EnviadoEm is not null),
            Respondidos: respondidos.Count,
            Promotores: respondidos.Count(c => c.Classe == ClasseNps.Promotor),
            Neutros: respondidos.Count(c => c.Classe == ClasseNps.Neutro),
            Detratores: respondidos.Count(c => c.Classe == ClasseNps.Detrator));
    }

    // ⚠️ AQUI MORAVA A RODADA DE RECALL (feature 11), e ela saiu em out/2026. O recall
    // passou a ser a FILA do Acompanhamento (`IAcompanhamentoPacienteService.
    // GerarRecallAsync`), que registra quem ligou, o resultado e o próximo contato — e que
    // já importa para o histórico os contatos de recall gravados por esta rodada. Duas
    // definições de "quem sumiu" divergiam na primeira correção; os contatos `Recall`
    // antigos continuam legíveis e enviáveis pela fila desta classe.
    // `DiasInatividadePadrao` fica: é o padrão da configuração que a fila nova lê.

    // ==================== Fila de contatos (comum aos três) ====================

    /// <summary>Contatos do período, filtrando por tipo e situação.</summary>
    public Task<IReadOnlyList<ContatoCampanha>> ContatosAsync(
        TipoContato? tipo, StatusContato? status, DateOnly inicio, DateOnly fim,
        CancellationToken ct = default)
        => _repo.ContatosAsync(tipo, status, inicio, fim, ct);

    /// <summary>
    /// Histórico de contatos de um paciente — o que a ficha mostra na aba de CRM.
    /// Fecha o ciclo: a campanha sai no Gerente e o resultado dela aparece no balcão,
    /// onde alguém vai atender essa pessoa e precisa saber o que já foi falado com ela.
    /// </summary>
    public Task<IReadOnlyList<ContatoCampanha>> DoPacienteAsync(
        int pacienteId, int limite = 20, CancellationToken ct = default)
        => _repo.ContatosDoPacienteAsync(pacienteId, limite, ct);

    /// <summary>Marca que a mensagem foi disparada. Só sai de Pendente — reenvio não reabre o fluxo.</summary>
    public async Task<ContatoCampanha> RegistrarEnvioAsync(
        int contatoId, string? operador = null, CanalContato canal = CanalContato.WhatsApp,
        CancellationToken ct = default)
    {
        var contato = await _repo.ObterContatoAsync(contatoId, ct)
            ?? throw new InvalidOperationException("Contato não encontrado.");

        void Enviar(ContatoCampanha c)
        {
            c.Canal = canal;
            c.EnviadoEm = DateTime.Now;
            c.EnviadoPor = operador;
            if (c.Status == StatusContato.Pendente) c.Status = StatusContato.Enviado;
        }
        Enviar(contato);
        await NoParAsync(contato, Enviar, ct);

        await _repo.SalvarAsync(ct);
        return contato;
    }

    /// <summary>Registra que o paciente respondeu (fora do NPS: confirmou, remarcou, agradeceu).</summary>
    public async Task<ContatoCampanha> RegistrarRespostaAsync(
        int contatoId, string? comentario = null, CancellationToken ct = default)
    {
        var contato = await _repo.ObterContatoAsync(contatoId, ct)
            ?? throw new InvalidOperationException("Contato não encontrado.");

        Responder(contato, comentario);
        await NoParAsync(contato, c => Responder(c, comentario), ct);
        await _repo.SalvarAsync(ct);
        return contato;
    }

    /// <summary>
    /// O CASAL (dez/2026, fatia 3): a confirmação é UMA por casal, e a resposta de qualquer um vale para os dois. O que
    /// se registra num contato de confirmação de um horário de casal se aplica ao contato do outro horário — o que já
    /// existe, ou um novo, se o outro ainda está marcado para a frente. Não salva: vai no MESMO SaveChanges.
    /// </summary>
    private async Task NoParAsync(ContatoCampanha contato, Action<ContatoCampanha> aplicar, CancellationToken ct)
    {
        if (contato.Tipo != TipoContato.ConfirmacaoSessao || contato.AgendamentoId is not { } agendamentoId) return;
        var horario = contato.Agendamento ?? await _repo.ObterAgendamentoAsync(agendamentoId, ct);
        if (horario?.CasalId is not { } casal) return;
        foreach (var outro in (await _repo.AgendamentosDoCasalAsync(casal, ct)).Where(a => a.Id != agendamentoId))
        {
            var doOutro = await _repo.ContatoDeConfirmacaoDoAgendamentoAsync(outro.Id, ct);
            if (doOutro is null)
            {
                if (outro.Status != StatusAgendamento.Agendado || outro.DataHora <= DateTime.Now) continue;
                doOutro = new ContatoCampanha
                {
                    PacienteId = outro.PacienteId,
                    Tipo = TipoContato.ConfirmacaoSessao,
                    Origem = ContatoCampanha.OrigemDeAgendamento(outro.Id),
                    AgendamentoId = outro.Id,
                    Referencia = DateOnly.FromDateTime(outro.DataHora)
                };
                await _repo.AdicionarContatoAsync(doOutro, ct);
            }
            if (!ReferenceEquals(doOutro, contato)) aplicar(doOutro);
        }
    }

    private static void Responder(ContatoCampanha contato, string? comentario)
    {
        var dito = string.IsNullOrWhiteSpace(comentario) ? null : comentario.Trim();
        // D253: a MESMA resposta outra vez (o clique duplo) não é resposta nova — a hora continua sendo a da primeira.
        if (contato is { Status: StatusContato.Respondido, RespondidoEm: not null } && (dito is null || dito == contato.Comentario)) return;
        // D253: sem aviso nenhum, o EnviadoEm é só a cópia da hora da resposta (D85) e acompanha a resposta nova. Parado na
        // primeira, a linha passava a dizer "WhatsApp enviado" de um aviso que nunca saiu.
        var nuncaAvisado = string.IsNullOrWhiteSpace(contato.EnviadoPor)
            && (contato.EnviadoEm is null || contato.EnviadoEm == contato.RespondidoEm);
        contato.Status = StatusContato.Respondido;
        contato.RespondidoEm = DateTime.Now;
        if (nuncaAvisado) contato.EnviadoEm = contato.RespondidoEm;
        if (dito is not null) contato.Comentario = dito;
    }

    // ==================== A confirmação de UM horário, sem depender da rodada (25/10) ====================

    /// <summary>
    /// A resposta do paciente a UM horário — "confirmo" ou "não vou" dita na conversa do WhatsApp ou ao telefone —
    /// gravada no contato de confirmação daquele horário, exista a rodada ou não. Antes, sem a rodada gerada em
    /// Confirmações, não havia onde gravar: a recepção ia a outra tela, e o "não vem" contado pelo paciente nem
    /// chegava ao painel do Gerente. A resposta é a MESMA da tela Confirmações (<see cref="RegistrarRespostaAsync"/>),
    /// e o aviso que ela gera continua decidido num lugar só (<see cref="AvisosDeConfirmacao.Decidir"/>).
    /// </summary>
    public async Task<ContatoCampanha> RegistrarRespostaDoHorarioAsync(int agendamentoId, string comentario, CancellationToken ct = default)
    {
        var contato = await ContatoDoHorarioAsync(agendamentoId, ct);
        Responder(contato, comentario);
        await NoParAsync(contato, c => Responder(c, comentario), ct);
        await _repo.SalvarAsync(ct);
        return contato;
    }

    /// <summary>
    /// O lembrete deste horário SAIU (o modelo de lembrete enviado pela conversa do WhatsApp da clínica): o horário conta
    /// como avisado, com quem mandou e quando — no ENVIO, nunca no clique que só abre a conversa (D11, 25/10: quem
    /// clicava em "Avisar" e desistia deixava "avisado" sem mensagem nenhuma). Falso, sem gravar nada, quando o paciente
    /// já respondeu ou o horário saiu da rodada: o lembrete repetido não apaga a resposta que ele deu.
    /// </summary>
    public async Task<bool> RegistrarLembreteDoHorarioAsync(int agendamentoId, string operador, CancellationToken ct = default)
    {
        var contato = await ContatoDoHorarioAsync(agendamentoId, ct);
        var situacao = RodadaDeConfirmacao.Classificar(contato.Status, contato.EnviadoEm, contato.Comentario);
        if (situacao is not (SituacaoConfirmacao.NaoAvisado or SituacaoConfirmacao.AvisadoSemResposta)) return false;
        void Lembrar(ContatoCampanha c)
        {
            if (RodadaDeConfirmacao.Classificar(c.Status, c.EnviadoEm, c.Comentario)
                is not (SituacaoConfirmacao.NaoAvisado or SituacaoConfirmacao.AvisadoSemResposta)) return;
            c.Canal = CanalContato.WhatsApp;
            c.EnviadoEm = DateTime.Now;
            c.EnviadoPor = operador;
            if (c.Status == StatusContato.Pendente) c.Status = StatusContato.Enviado;
        }
        Lembrar(contato);
        await NoParAsync(contato, Lembrar, ct);
        await _repo.SalvarAsync(ct);
        return true;
    }

    /// <summary>
    /// O contato de confirmação do horário: o que já existe (da rodada, do lembrete automático, de uma resposta
    /// anterior) ou um NOVO, com a mesma origem <c>AGD:{id}</c> e os mesmos campos que a ponte do CRM grava
    /// (<c>ClinicAgendaBridge</c>) — o índice único de (Tipo, Origem) continua impedindo o segundo. Novo só para
    /// horário ainda marcado e futuro: confirmar o que já passou ou saiu da agenda seria inventar a resposta.
    /// Não salva: quem chama grava o contato junto com a resposta, num <c>SaveChanges</c> só.
    /// </summary>
    private async Task<ContatoCampanha> ContatoDoHorarioAsync(int agendamentoId, CancellationToken ct)
    {
        if (await _repo.ContatoDeConfirmacaoDoAgendamentoAsync(agendamentoId, ct) is { } existente) return existente;
        var horario = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException("Horário não encontrado na agenda.");
        if (horario.Status != StatusAgendamento.Agendado || horario.DataHora <= DateTime.Now)
            throw new InvalidOperationException("Este horário não está mais marcado para a frente: não há confirmação a registrar.");
        var novo = new ContatoCampanha
        {
            PacienteId = horario.PacienteId,
            Tipo = TipoContato.ConfirmacaoSessao,
            Origem = ContatoCampanha.OrigemDeAgendamento(horario.Id),
            AgendamentoId = horario.Id,
            Referencia = DateOnly.FromDateTime(horario.DataHora)
        };
        await _repo.AdicionarContatoAsync(novo, ct);
        return novo;
    }

    /// <summary>
    /// A recepção ligou para quem pediu pelo WhatsApp para cancelar (ou avisou que não vem) e o
    /// paciente MANTEVE o horário (out/2026 — reverter o cancelamento evita perder a sessão). A
    /// resposta passa a ser "Confirmou": o selo vermelho sai da agenda e o aviso sai do sino. O
    /// que o paciente tinha pedido fica na trilha, com quem reverteu.
    /// </summary>
    public async Task ManterHorarioAsync(int agendamentoId, string operador, CancellationToken ct = default)
    {
        var contato = await _repo.ContatoDeConfirmacaoDoAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException("Este horário não tem resposta do paciente registrada.");
        var situacao = RodadaDeConfirmacao.Classificar(contato.Status, contato.EnviadoEm, contato.Comentario);
        if (situacao is not (SituacaoConfirmacao.PediuCancelar or SituacaoConfirmacao.PediuRemarcar))
            throw new InvalidOperationException("Este horário não tem pedido de cancelamento em aberto.");

        var pedido = contato.Comentario;
        static void Manter(ContatoCampanha c)
        {
            c.Status = StatusContato.Respondido;
            c.RespondidoEm = DateTime.Now;
            c.EnviadoEm ??= c.RespondidoEm;
            c.Comentario = RodadaDeConfirmacao.RespostaManteveHorario;
        }
        Manter(contato);
        await NoParAsync(contato, Manter, ct);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Acao = "PedidoDeCancelamentoRevertido",
            Operador = operador,
            PacienteId = contato.PacienteId,
            Detalhe = $"Agendamento {agendamentoId}: o paciente manteve o horário (tinha respondido: {pedido}).",
            DataHora = DateTime.Now
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Tira o contato da campanha sem enviar. Exige motivo: "não mandamos" sem
    /// explicação é indistinguível de esquecimento quando alguém for conferir depois.
    /// </summary>
    public async Task<ContatoCampanha> DispensarAsync(
        int contatoId, string motivo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException("Informe o motivo de dispensar o contato.", nameof(motivo));

        var contato = await _repo.ObterContatoAsync(contatoId, ct)
            ?? throw new InvalidOperationException("Contato não encontrado.");

        void Dispensar(ContatoCampanha c)
        {
            c.Status = StatusContato.Dispensado;
            c.Comentario = motivo.Trim();
            c.RespondidoEm ??= DateTime.Now;
        }
        Dispensar(contato);
        await NoParAsync(contato, Dispensar, ct);

        await _repo.SalvarAsync(ct);
        return contato;
    }

    // ==================== Rótulos ====================

    public static string Rotular(TipoContato tipo) => tipo switch
    {
        TipoContato.ConfirmacaoSessao => "Confirmação de sessão",
        TipoContato.Nps => "Pesquisa de satisfação (NPS)",
        TipoContato.Recall => "Recall",
        _ => tipo.ToString()
    };

    public static string Rotular(StatusContato status) => status switch
    {
        StatusContato.Pendente => "A enviar",
        StatusContato.Enviado => "Enviado",
        StatusContato.Respondido => "Respondido",
        StatusContato.Dispensado => "Dispensado",
        _ => status.ToString()
    };

    public static string Rotular(ClasseNps classe) => classe switch
    {
        ClasseNps.Detrator => "Detrator",
        ClasseNps.Neutro => "Neutro",
        ClasseNps.Promotor => "Promotor",
        _ => classe.ToString()
    };

    private static bool TemTelefone(Paciente? paciente) => TemTelefone(paciente?.Telefone);

    private static bool TemTelefone(string? telefone)
        => Telefone.Normalizar(telefone).Length is >= 10 and <= 13;
}
