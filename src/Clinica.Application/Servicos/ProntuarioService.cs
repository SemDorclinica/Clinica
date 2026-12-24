using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Prontuário: a evolução clínica de cada sessão, com a escala de dor EVA medida antes
/// e depois.
///
/// A regra que dá sentido ao resto: a EVA vale em PAR. Uma medida solta não diz se o
/// tratamento funcionou, e por isso só as sessões com o par completo entram na
/// <see cref="EvolucaoDaDorAsync"/> — deixar uma medida pela metade puxar o gráfico
/// faria a linha oscilar por falta de dado, não por dor.
/// </summary>
public sealed class ProntuarioService
{
    private readonly IClinicaRepositorio _repo;

    /// <summary>Teto de um anexo, em bytes (10 MB). Foto de celular passa longe disso.</summary>
    public const int TamanhoMaximoAnexo = 10 * 1024 * 1024;

    public ProntuarioService(IClinicaRepositorio repo) => _repo = repo;

    /// <summary>Prontuário do paciente, da sessão mais recente para a mais antiga.</summary>
    public Task<IReadOnlyList<Evolucao>> DoPacienteAsync(int pacienteId, CancellationToken ct = default)
        => _repo.EvolucoesDoPacienteAsync(pacienteId, ct);

    public Task<Evolucao?> ObterAsync(int evolucaoId, CancellationToken ct = default)
        => _repo.ObterEvolucaoAsync(evolucaoId, ct);

    /// <summary>Vincula registro avulso à sessão após conferência, preservando texto, autoria e versão.</summary>
    public async Task VincularAoHorarioAsync(int evolucaoId, int agendamentoId, string operador,
        CancellationToken ct = default)
    {
        var evo = await _repo.ObterEvolucaoAsync(evolucaoId, ct)
            ?? throw new InvalidOperationException("Registro não encontrado.");
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException("Horário não encontrado.");
        if (evo.CanceladaEm is not null || !ag.OcupaAgenda
            || evo.PacienteId != ag.PacienteId || evo.Data != DateOnly.FromDateTime(ag.DataHora))
            throw new InvalidOperationException("Escolha um registro vigente do mesmo paciente e dia.");
        if (evo.AgendamentoId == ag.Id) return;
        if (evo.AgendamentoId is not null || (evo.AtendimentoId is not null && evo.AtendimentoId != ag.AtendimentoId))
            throw new InvalidOperationException("Este registro já pertence a outra sessão.");
        var existentes = await _repo.VinculosEvolucoesNoPeriodoAsync(evo.Data, evo.Data, ct);
        if (existentes.Any(e => e.Id != evo.Id && (e.AgendamentoId == ag.Id
            || (ag.AtendimentoId != null && e.AtendimentoId == ag.AtendimentoId))))
            throw new InvalidOperationException("A sessão já possui evolução. Atualize a tela para consultá-la.");
        var vinculoAnterior = $"horário {evo.AgendamentoId?.ToString() ?? "não vinculado"}, atendimento {evo.AtendimentoId?.ToString() ?? "não vinculado"}";
        GuardarVersao(evo, operador, "Vínculo conferido com o horário da sessão; anterior: " + vinculoAnterior);
        evo.AgendamentoId = ag.Id;
        evo.AtendimentoId = ag.AtendimentoId;
        evo.AtualizadoEm = DateTime.Now;
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = operador, Acao = "EvolucaoVinculada", PacienteId = evo.PacienteId,
            Detalhe = $"Evolução {evo.Id}: {vinculoAnterior} → horário {ag.Id}; atendimento {ag.AtendimentoId}."
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Registra (ou atualiza) a evolução de uma sessão. Grava auditoria no mesmo
    /// SaveChanges: prontuário é documento clínico, e alteração sem rastro não presta.
    /// </summary>
    /// <param name="motivoDaCorrecao">
    /// Por que a sessão está sendo corrigida. Só vale ao ALTERAR uma já existente, e é
    /// opcional de propósito — ver <see cref="VersaoEvolucao.Motivo"/>: a evolução é
    /// escrita em várias passadas durante o atendimento, e exigir justificativa a cada
    /// Salvar produziria trinta "ajuste" por dia, que é rastro com aparência de controle
    /// e nenhum conteúdo. O que a lei exige — recuperar o que estava escrito — a versão
    /// entrega com ou sem ele.
    /// </param>
    public async Task<Evolucao> SalvarAsync(
        Evolucao dados, string? operador = null, string? motivoDaCorrecao = null,
        CancellationToken ct = default, MapaCorporal? mapa = null, DateTime? alteradaEmLida = null)
    {
        if (await _repo.ObterPacienteAsync(dados.PacienteId, ct) is null)
            throw new InvalidOperationException("Paciente não encontrado.");

        if (!Evolucao.EvaValida(dados.EvaAntes) || !Evolucao.EvaValida(dados.EvaDepois))
            throw new InvalidOperationException(
                $"A escala de dor vai de {Evolucao.EvaMinima} a {Evolucao.EvaMaxima}.");

        // Evolução vazia é ruído no prontuário: alguma coisa tem de ter sido registrada.
        // ⚠️ Os quatro campos da parcela 73 CONTAM (acrescentados na 74, 2ª rodada). Sem
        // eles, a consulta em que o médico registrou só a anamnese, o exame físico e a
        // hipótese — que é o caso normal da PRIMEIRA consulta, antes de haver conduta —
        // seria recusada como "evolução vazia", e a recusa nomeia campos que ele preencheu.
        if (mapa is not null) MapaCorporalService.ValidarConteudo(mapa.Pontos, mapa.Observacoes);
        if (!TemRegistro(dados) && (mapa is null || (mapa.Pontos.Count == 0 && string.IsNullOrWhiteSpace(mapa.Observacoes))))
            throw new InvalidOperationException(
                "Registre ao menos a dor (EVA) ou um dos campos da evolução.");

        // D132: o prontuário registra o que já aconteceu. Nem a data da evolução nem o horário a que
        // ela se prende podem ser de um dia que ainda não chegou, por nenhuma porta (a folha, o tablet,
        // a rotina do rascunho vencido). Confere antes de criar o registro.
        var horarioVinculado = dados.AgendamentoId is { } idDoHorario
            ? (await _repo.ObterAgendamentoAsync(idDoHorario, ct))?.DataHora : null;
        if (RegraDoDiaDaSessao.RecusaDaEvolucao(dados.Data, horarioVinculado, RegraDoDiaDaSessao.Agora()) is { } recusaDoDia)
            throw ErroFormularioTablet.Criar(recusaDoDia);

        Evolucao destino;
        VersaoEvolucao? anterior = null;
        var novo = dados.Id == 0;
        if (novo)
        {
            destino = new Evolucao
            {
                PacienteId = dados.PacienteId,
                CriadoEm = DateTime.Now,
                CriadoPor = operador
            };
            await _repo.AdicionarEvolucaoAsync(destino, ct);
        }
        else
        {
            destino = await _repo.ObterEvolucaoAsync(dados.Id, ct)
                ?? throw new InvalidOperationException("Evolução não encontrada.");

            if (destino.Cancelada)
                throw new InvalidOperationException(
                    "Esta sessão foi cancelada e não se edita. Registre uma sessão nova — "
                    + "editar a cancelada faria o prontuário desdizer o cancelamento.");

            // SESSÃO CONCLUÍDA SÓ SE CORRIGE PELO AUTOR (homologação 11/12/2026, R1-B1/R6-B2):
            // a gestão reescrevia a evolução e a EVA da médica, e o posto e o PDF mostravam o
            // texto novo sob o nome dela. A correção do próprio autor continua, com versão.
            await ExigirAutorSeConcluidaAsync(destino, dados.ProfissionalId, operador, ct);

            // DUAS ABAS (R7-A1): quem abriu a folha antes da última gravação não sobrescreve
            // por cima sem saber. Só confere quem diz o que leu (a gestão); o posto tem a chave
            // de idempotência dele.
            if (alteradaEmLida is { } lida && Marca(lida) != Marca(UltimaAlteracao(destino)))
                throw new InvalidOperationException(
                    "Esta sessão foi alterada em outra tela depois que você a abriu. "
                    + "Copie o que escreveu, atualize a página e confira antes de salvar.");

            // A METADE QUE FALTAVA (parcela 52): antes de sobrescrever, guarda o que o
            // registro dizia. Sem isto a auditoria gravava "EvolucaoAlterada" e o texto
            // anterior sumia — trilha que diz QUE mudou sem dizer O QUE mudou não responde
            // a única pergunta que se faz a um prontuário eletrônico numa perícia.
            //
            // D79/D136: a versão só entra se a gravação MUDAR o conteúdo. O clique duplo em "Salvar e
            // concluir" e o salvar sem mudança gravavam uma "correção" idêntica à versão atual, e o
            // histórico mostrava uma correção que não houve. A foto é tirada aqui e conferida no fim.
            anterior = Fotografar(destino, operador, motivoDaCorrecao);

            destino.AtualizadoEm = DateTime.Now;
        }

        // Abrir/concluir como gerente sem vínculo clínico não apaga o responsável original.
        var autor = destino.ProfissionalId;
        destino.ProfissionalId = dados.ProfissionalId ?? destino.ProfissionalId;
        var trocaDeAutor = autor is not null && destino.ProfissionalId != autor;

        // O VÍNCULO COM O HORÁRIO NÃO SE APAGA POR OMISSÃO. Nulo aqui quer dizer "o
        // chamador não sabe", nunca "desligue" — e há tela que edita a evolução sem
        // carregar estes dois campos. Apagá-los é caro e silencioso: o Consultório casa
        // sessão × evolução pelo AgendamentoId, então a sessão volta a aparecer como
        // "falta escrever" e o profissional escreve uma SEGUNDA evolução do mesmo
        // atendimento. Desligar de fato exigiria uma tela que peça isso — não existe.
        destino.AtendimentoId = dados.AtendimentoId ?? destino.AtendimentoId;
        destino.AgendamentoId = dados.AgendamentoId ?? destino.AgendamentoId;

        // A EVOLUÇÃO NASCE COM O NÚMERO DO ATENDIMENTO (set/2026, pedido da direção). O
        // chamador nem sempre o sabe: a tela do médico guarda o `AtendimentoId` de quando
        // ABRIU, e o atendimento pode ter nascido depois (o balcão concluiu, ou a marcação
        // o criou com a chave "guia no agendamento"). Quem sabe é o HORÁRIO — uma coluna,
        // lida só quando falta. O que ainda não existe é amarrado no instante em que
        // nasce, por `AgendaService.ConfirmarNucleoAsync`.
        if (destino.AtendimentoId is null && destino.AgendamentoId is { } agendamentoId)
            destino.AtendimentoId = await _repo.AtendimentoDoHorarioAsync(agendamentoId, ct);
        destino.Data = dados.Data;
        destino.EvaAntes = dados.EvaAntes;
        destino.EvaDepois = dados.EvaDepois;
        destino.QueixaPrincipal = Limpar(dados.QueixaPrincipal);

        // ⚠️ OS QUATRO DA PARCELA 73. Eles não estavam aqui, e o efeito era o pior possível:
        // criar a sessão gravava tudo (o objeto é novo), e a primeira EDIÇÃO — acrescentar
        // uma linha à evolução — apagava a anamnese, o exame físico, a hipótese e o CID. Sem
        // erro, sem aviso, e sem versão anterior que os guardasse.
        //
        // A lição para o próximo campo de prontuário: ele entra em TRÊS lugares no mesmo
        // commit — a cópia daqui, o GuardarVersao e a validação de "evolução vazia". Nenhum
        // dos três quebra o build quando é esquecido.
        destino.HistoriaDoencaAtual = Limpar(dados.HistoriaDoencaAtual);
        destino.ExameFisico = Limpar(dados.ExameFisico);
        destino.HipoteseDiagnostica = Limpar(dados.HipoteseDiagnostica);
        // R1-A9 (dez/2026): o CID que MUDA precisa ter a forma da CID-10; o que já estava gravado passa.
        if (Limpar(dados.CidSessao) != destino.CidSessao && !CatalogoCid.FormatoValido(dados.CidSessao))
            throw new InvalidOperationException(CatalogoCid.FraseFormatoInvalido);
        destino.CidSessao = Limpar(dados.CidSessao);

        destino.Conduta = Limpar(dados.Conduta);
        var textoEvolucao = Limpar(dados.TextoEvolucao);
        // Null vem de uma porta antiga que não edita estilos. Vazio é a remoção
        // explícita feita pelo editor rico, inclusive quando as palavras não mudaram.
        var formato = dados.TextoEvolucaoFormatado;
        if (formato is null && TextoFormatado.Linhas(textoEvolucao)
            == TextoFormatado.Linhas(Limpar(destino.TextoEvolucao)))
            formato = destino.TextoEvolucaoFormatado;
        destino.TextoEvolucaoFormatado = TextoFormatado.Normalizar(textoEvolucao, formato);
        destino.TextoEvolucao = textoEvolucao;
        destino.Orientacoes = Limpar(dados.Orientacoes);
        destino.PlanoTerapeutico = Limpar(dados.PlanoTerapeutico);
        destino.RetornoSugeridoEm = dados.RetornoSugeridoEm;
        destino.RetornoSugeridoNota = Limpar(dados.RetornoSugeridoNota);
        destino.Encaminhamento = Limpar(dados.Encaminhamento);

        // ⚠️ OS CAMPOS PERSONALIZADOS, e o "quem não edita PRESERVA" (set/2026).
        //
        // `null` quer dizer "esta tela não os edita" — é o caso da janela do BALCÃO, que
        // não os mostra; regravar sobre eles apagaria o que o médico escreveu, sem erro e
        // sem aviso (a armadilha da parcela 74). Lista VAZIA é outra coisa: é a tela que
        // os mostra e teve todos apagados, e aí apagar é o certo.
        if (dados.CamposPersonalizados is { } respostas && !ReferenceEquals(respostas, destino.CamposPersonalizados))
            AplicarCamposPersonalizados(destino, respostas);

        // D256 (homologação 23/12): gravar o MESMO conteúdo não passa o registro para o nome de quem gravou. O gerente que
        // concluía a sessão de outro sem tocar no texto virava o autor, com uma "correção" que não houve. O mapa conta como
        // conteúdo, e é lido antes de ser trocado.
        if (trocaDeAutor && (mapa is null || await MesmoMapaAsync(destino.Id, mapa, ct)))
        {
            var novoAutor = destino.ProfissionalId;
            destino.ProfissionalId = autor;
            if (!MesmoConteudo(anterior!, Fotografar(destino, operador, null))) destino.ProfissionalId = novoAutor;
        }

        if (mapa is not null)
            await new MapaCorporalService(_repo).PrepararGravacaoAsync(destino, mapa.Pontos,
                mapa.Observacoes, operador, mapa.ProtocoloOrigemId, ignorarNovoVazio: true, ct);

        // D79/D136: guarda a versão anterior só quando algo do conteúdo mudou.
        var semMudanca = anterior is not null && MesmoConteudo(anterior, Fotografar(destino, operador, null));
        if (anterior is not null && !semMudanca)
            destino.Versoes.Add(anterior);

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = novo ? "EvolucaoRegistrada" : "EvolucaoAlterada",
            Detalhe = $"Sessão de {destino.Data:dd/MM/yyyy}"
                      + (destino.TemParEva ? $" — EVA {destino.EvaAntes}→{destino.EvaDepois}" : string.Empty)
                      // A trilha diz que existe versão anterior guardada, e qual. Sem esta
                      // frase, quem lê a auditoria não sabe que dá para recuperar o texto.
                      + (novo ? string.Empty
                          : semMudanca ? " — salva sem mudança no conteúdo (nenhuma versão nova)"
                          : $" — versão anterior guardada (v{destino.Versoes.Count})")
                      + (string.IsNullOrWhiteSpace(motivoDaCorrecao)
                          ? string.Empty
                          : $" — motivo: {motivoDaCorrecao.Trim()}"),
            PacienteId = destino.PacienteId
        }, ct);

        await _repo.SalvarAsync(ct);
        return destino;
    }

    /// <summary>O instante da última gravação da sessão: o que a tela guarda ao abrir e devolve ao salvar (R7-A1).</summary>
    public static DateTime UltimaAlteracao(Evolucao e) => e.AtualizadoEm ?? e.CriadoEm;

    // Milissegundos: o Postgres guarda microssegundos e o .NET ticks; a tela compara o que LEU.
    private static long Marca(DateTime d) => d.Ticks / TimeSpan.TicksPerMillisecond;

    /// <summary>A frase da recusa de R1-B1 (pública para a tela e os testes falarem a mesma coisa).</summary>
    public const string FraseSoOAutorCorrige =
        "Esta sessão já foi concluída e só quem a escreveu pode corrigi-la. "
        + "Peça a correção ao profissional autor; ela fica registrada com o nome dele e a data.";

    /// <summary>
    /// Quem escreveu a sessão. Com profissional gravado, é ele (o login muda, a pessoa não);
    /// sem profissional (registro antigo ou avulso), é o login que a criou. Registro sem
    /// autoria nenhuma só aceita correção de quem tem vínculo com um profissional.
    /// </summary>
    public static bool EhAutor(Evolucao e, int? profissionalId, string? operador)
    {
        if (e.ProfissionalId is { } autor) return profissionalId == autor;
        if (!string.IsNullOrWhiteSpace(e.CriadoPor))
            return string.Equals(e.CriadoPor.Trim(), operador?.Trim(), StringComparison.OrdinalIgnoreCase);
        return profissionalId is not null;
    }

    /// <summary>
    /// A sessão está concluída: o horário encerrou o atendimento (fim gravado) ou já
    /// confirmou a presença; sem horário, é registro de dia anterior.
    /// </summary>
    public async Task<bool> SessaoConcluidaAsync(Evolucao e, CancellationToken ct = default)
    {
        if (e.AgendamentoId is { } id && await _repo.ObterAgendamentoAsync(id, ct) is { } ag)
            return ag.FimAtendimentoEm is not null || ag.Status != StatusAgendamento.Agendado;
        return e.Data < DateOnly.FromDateTime(DateTime.Today);
    }

    private async Task ExigirAutorSeConcluidaAsync(Evolucao atual, int? profissionalId, string? operador, CancellationToken ct)
    {
        if (EhAutor(atual, profissionalId, operador)) return;
        if (await SessaoConcluidaAsync(atual, ct))
            throw new InvalidOperationException(FraseSoOAutorCorrige);
    }

    /// <summary>
    /// Congela o conteúdo ATUAL da sessão como versão anterior, antes de ele ser
    /// sobrescrito pela correção.
    ///
    /// A numeração sai da contagem do que já existe, e não de um contador guardado na
    /// evolução: um campo a mais seria uma segunda verdade sobre a mesma coisa, e as duas
    /// divergiriam no primeiro caminho que gravasse a versão sem incrementar o contador.
    /// </summary>
    private static void GuardarVersao(Evolucao atual, string? operador, string? motivo)
        => atual.Versoes.Add(Fotografar(atual, operador, motivo));

    /// <summary>
    /// D79/D136: o conteúdo de duas fotos é o mesmo? Compara o que a versão guarda da sessão (os campos
    /// clínicos, o retorno, o encaminhamento, os campos personalizados e o profissional), nunca quando ou
    /// por quem foi substituída.
    /// </summary>
    internal static bool MesmoConteudo(VersaoEvolucao a, VersaoEvolucao b)
        => a.Data == b.Data && a.EvaAntes == b.EvaAntes && a.EvaDepois == b.EvaDepois
           && a.QueixaPrincipal == b.QueixaPrincipal && a.HistoriaDoencaAtual == b.HistoriaDoencaAtual
           && a.ExameFisico == b.ExameFisico && a.HipoteseDiagnostica == b.HipoteseDiagnostica
           && a.CidSessao == b.CidSessao && a.Conduta == b.Conduta && a.TextoEvolucao == b.TextoEvolucao
           && a.TextoEvolucaoFormatado == b.TextoEvolucaoFormatado && a.Orientacoes == b.Orientacoes
           && a.PlanoTerapeutico == b.PlanoTerapeutico && a.RetornoSugeridoEm == b.RetornoSugeridoEm
           && a.RetornoSugeridoNota == b.RetornoSugeridoNota && a.Encaminhamento == b.Encaminhamento
           && a.CamposPersonalizados == b.CamposPersonalizados && a.ProfissionalId == b.ProfissionalId;

    private async Task<bool> MesmoMapaAsync(int evolucaoId, MapaCorporal mapa, CancellationToken ct)
    {
        var gravado = await _repo.ObterMapaDaEvolucaoAsync(evolucaoId, ct);
        return MapaCorporalService.Fotografia(mapa.Pontos, mapa.Observacoes) == MapaCorporalService.Fotografia(
            gravado?.Pontos.OrderBy(p => p.Ordem).ThenBy(p => p.Id) ?? Enumerable.Empty<PontoMapa>(), gravado?.Observacoes);
    }

    private static VersaoEvolucao Fotografar(Evolucao atual, string? operador, string? motivo)
        => new()
        {
            EvolucaoId = atual.Id,
            Versao = atual.Versoes.Count + 1,
            Data = atual.Data,
            EvaAntes = atual.EvaAntes,
            EvaDepois = atual.EvaDepois,
            QueixaPrincipal = atual.QueixaPrincipal,
            HistoriaDoencaAtual = atual.HistoriaDoencaAtual,
            ExameFisico = atual.ExameFisico,
            HipoteseDiagnostica = atual.HipoteseDiagnostica,
            CidSessao = atual.CidSessao,
            Conduta = atual.Conduta,
            TextoEvolucao = atual.TextoEvolucao,
            TextoEvolucaoFormatado = atual.TextoEvolucaoFormatado,
            Orientacoes = atual.Orientacoes,
            PlanoTerapeutico = atual.PlanoTerapeutico,
            // Sem estas três, corrigir a sessão apagaria o retorno e o encaminhamento
            // ANTERIORES sem rastro — contra o art. 3º da Lei 13.787/2018.
            RetornoSugeridoEm = atual.RetornoSugeridoEm,
            RetornoSugeridoNota = atual.RetornoSugeridoNota,
            Encaminhamento = atual.Encaminhamento,
            // Sem esta linha, corrigir a sessão apagaria os campos personalizados
            // anteriores SEM RASTRO — e eles são a variante mais fácil de esquecer do
            // lugar 4 da auditoria de linha: não aparecem na entidade como propriedade.
            CamposPersonalizados = CampoPersonalizadoService.Resumir(atual.CamposPersonalizados),
            ProfissionalId = atual.ProfissionalId,
            SubstituidaEm = DateTime.Now,
            SubstituidaPor = operador,
            Motivo = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim()
        };

    /// <summary>
    /// Troca os valores dos campos personalizados da sessão pelos que a tela mandou.
    ///
    /// É uma SUBSTITUIÇÃO, não uma fusão: quem edita a sessão vê a folha inteira, e um
    /// campo apagado na tela tem de sumir do registro. O que já estava é guardado na
    /// versão anterior pelo <see cref="GuardarVersao"/>, que roda ANTES — a ordem é
    /// amarra, não estilo.
    /// </summary>
    private static void AplicarCamposPersonalizados(
        Evolucao destino, IReadOnlyList<ValorCampoPersonalizado> respostas)
    {
        destino.CamposPersonalizados.Clear();
        foreach (var r in respostas)
            destino.CamposPersonalizados.Add(new ValorCampoPersonalizado
            {
                EvolucaoId = destino.Id,
                Evolucao = destino,
                CampoId = r.CampoId,
                // Rótulo e tipo COPIADOS: renomear o campo não pode reescrever a sessão do
                // mês passado (a regra do protocolo, das escalas e das medidas).
                Rotulo = r.Rotulo,
                Tipo = r.Tipo,
                Valor = r.Valor
            });
    }

    /// <summary>Quantas correções cada sessão teve — para a lista marcar quais foram mexidas.</summary>
    public Task<IReadOnlyDictionary<int, int>> ContagemDeVersoesAsync(
        IReadOnlyCollection<int> evolucaoIds, CancellationToken ct = default)
        => _repo.ContagemDeVersoesAsync(evolucaoIds, ct);

    /// <summary>
    /// O que esta sessão já disse antes das correções, da versão mais antiga para a mais
    /// nova (parcela 52).
    ///
    /// Guardar a versão e não ter por onde lê-la seria o defeito recorrente do projeto na
    /// variante mais cara: aqui o leitor que falta é uma perícia.
    /// </summary>
    public Task<IReadOnlyList<VersaoEvolucao>> VersoesAsync(
        int evolucaoId, CancellationToken ct = default)
        => _repo.VersoesDaEvolucaoAsync(evolucaoId, ct);

    /// <summary>
    /// CANCELA uma sessão do prontuário. Não apaga (parcela 52).
    ///
    /// Até aqui este método chamava <c>Remove()</c> no banco, e levava os anexos junto.
    /// Isso contradizia frontalmente a Lei 13.787/2018 (art. 3º — integridade e
    /// autenticidade) e o prazo de guarda de 20 anos do art. 6º: não há como garantir
    /// retenção com um botão que destrói o registro. Contradizia também o resto deste
    /// projeto, que já cancelava com motivo no documento clínico, na não conformidade do
    /// faturamento e no descarte de problema — a regra existia e não tinha sido aplicada
    /// justamente onde mais importa.
    ///
    /// A sessão cancelada sai das listas e das contas, mas continua no prontuário,
    /// marcada e legível. O caso real que motivava a exclusão — a sessão lançada no
    /// paciente errado — fica melhor resolvido assim: some do tratamento de quem não a
    /// teve e continua provando o que aconteceu.
    /// </summary>
    public async Task CancelarAsync(
        int evolucaoId, string motivo, string? operador = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException(
                "Diga por que a sessão está sendo cancelada. Sem o motivo, quem ler o "
                + "prontuário amanhã não sabe se houve engano de paciente ou de digitação — "
                + "e cancelar sem justificativa é apagar com uma etapa a mais.");

        var evolucao = await _repo.ObterEvolucaoAsync(evolucaoId, ct)
            ?? throw new InvalidOperationException("Evolução não encontrada.");

        if (evolucao.Cancelada)
            throw new InvalidOperationException("Esta sessão já está cancelada.");

        evolucao.CanceladaEm = DateTime.Now;
        evolucao.MotivoCancelamento = motivo.Trim();
        evolucao.CanceladaPor = operador;

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "EvolucaoCancelada",
            Detalhe = $"Sessão de {evolucao.Data:dd/MM/yyyy} — {motivo.Trim()}",
            PacienteId = evolucao.PacienteId
        }, ct);

        await _repo.SalvarAsync(ct);
    }

    // ==================== Modelos de evolução (parcela 63) ====================

    /// <summary>
    /// Os modelos que este profissional enxerga: os DELE mais os da clínica.
    ///
    /// A sessão de acupuntura tem sempre a mesma forma, e era redigitada por inteiro toda
    /// vez — <c>ModeloDocumento</c> existia desde a parcela 3 e servia só aos papéis
    /// impressos, enquanto a evolução, que é o texto mais escrito do sistema, não tinha
    /// nada.
    /// </summary>
    public Task<IReadOnlyList<ModeloEvolucao>> ModelosAsync(
        int? profissionalId = null, CancellationToken ct = default)
        => _repo.ModelosEvolucaoAsync(profissionalId, ct);

    /// <summary>
    /// Grava um modelo. Nome repetido para o MESMO dono sobrescreve em vez de duplicar —
    /// é o que quem clica "salvar como modelo" pela segunda vez espera, e é a mesma regra
    /// do modelo de documento.
    /// </summary>
    public async Task<ModeloEvolucao> SalvarModeloAsync(
        ModeloEvolucao modelo, string? operador = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(modelo.Nome))
            throw new InvalidOperationException("Dê um nome ao modelo.");

        // Modelo vazio, aplicado, apagaria o que já estava escrito na sessão — e o
        // profissional não teria como saber que foi ele. Recusar na gravação é barato.
        if (!modelo.TemConteudo)
            throw new InvalidOperationException(
                "O modelo não tem nenhuma linha preenchida. Escreva ao menos um campo — "
                + "modelo vazio, aplicado, limparia a sessão em vez de preenchê-la.");

        modelo.Nome = modelo.Nome.Trim();

        var existente = await _repo.ObterModeloEvolucaoPorNomeAsync(
            modelo.ProfissionalId, modelo.Nome, ct);

        if (existente is not null && existente.Id != modelo.Id)
        {
            existente.QueixaPrincipal = modelo.QueixaPrincipal;
            existente.Conduta = modelo.Conduta;
            existente.TextoEvolucao = modelo.TextoEvolucao;
            existente.Orientacoes = modelo.Orientacoes;
            // ⚠️ Cópia campo a campo: o que não estiver nesta lista é APAGADO ao regravar um
            // modelo de mesmo nome — e a CRIAÇÃO continua funcionando, que é o que esconde o
            // defeito (lugar 3 da auditoria de linha).
            existente.HistoriaDoencaAtual = modelo.HistoriaDoencaAtual;
            existente.ExameFisico = modelo.ExameFisico;
            existente.HipoteseDiagnostica = modelo.HipoteseDiagnostica;
            existente.CidSessao = modelo.CidSessao;
            existente.PlanoTerapeutico = modelo.PlanoTerapeutico;
            existente.Ordem = modelo.Ordem;
            existente.Ativo = true;
            existente.AtualizadoEm = DateTime.Now;

            await _repo.SalvarAsync(ct);
            return existente;
        }

        if (modelo.Id == 0)
        {
            modelo.CriadoPor = operador;
            await _repo.AdicionarModeloEvolucaoAsync(modelo, ct);
        }
        else
        {
            modelo.AtualizadoEm = DateTime.Now;
        }

        await _repo.SalvarAsync(ct);
        return modelo;
    }

    /// <summary>
    /// Apaga um modelo — e apagar aqui é APAGAR mesmo, ao contrário de tudo o que é
    /// prontuário neste sistema.
    ///
    /// A diferença é o que ele é: não registra o que aconteceu com nenhum paciente, é
    /// rascunho de apoio. E como aplicar COPIA o texto para a sessão, nenhuma evolução
    /// escrita com ele muda quando ele some. É a mesma decisão da parcela 25 para o
    /// protocolo do mapa corporal e o modelo de documento.
    /// </summary>
    public async Task RemoverModeloAsync(int modeloId, CancellationToken ct = default)
    {
        await _repo.RemoverModeloEvolucaoAsync(modeloId, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Como a dor andou ao longo do tratamento. Só entram as sessões com o par EVA
    /// completo, em ordem cronológica (o prontuário vem do mais novo para o mais velho;
    /// o gráfico precisa do contrário).
    /// </summary>
    public async Task<EvolucaoDaDor> EvolucaoDaDorAsync(int pacienteId, CancellationToken ct = default)
    {
        var evolucoes = await _repo.EvolucoesDoPacienteAsync(pacienteId, ct);
        return CalcularEvolucaoDaDor(evolucoes);
    }

    /// <summary>Reutiliza as sessões vigentes já lidas para o atendimento.</summary>
    public static EvolucaoDaDor CalcularEvolucaoDaDor(IReadOnlyList<Evolucao> evolucoes)
    {
        var pontos = evolucoes
            .Where(e => e.TemParEva)
            .OrderBy(e => e.Data).ThenBy(e => e.Id)
            .Select(e => new PontoEva(e.Data, e.EvaAntes!.Value, e.EvaDepois!.Value))
            .ToList();

        return new EvolucaoDaDor(pontos, evolucoes.Count);
    }

    // ---------------- Anexos ----------------

    public Task<IReadOnlyList<AnexoResumo>> AnexosAsync(int evolucaoId, CancellationToken ct = default)
        => _repo.AnexosDaEvolucaoAsync(evolucaoId, ct);

    /// <summary>
    /// Quantos anexos tem cada sessão, em UMA consulta (parcela 37).
    ///
    /// A lista do prontuário desenha um clipe por sessão, e perguntar sessão a sessão dá
    /// uma ida ao banco por linha — num prontuário de quarenta sessões, quarenta viagens a
    /// um banco remoto para desenhar quarenta números. Sessão sem anexo não aparece no
    /// dicionário; quem lê trata a ausência como zero.
    /// </summary>
    public Task<IReadOnlyDictionary<int, int>> ContagemDeAnexosAsync(
        IReadOnlyCollection<int> evolucaoIds, CancellationToken ct = default)
        => _repo.ContagemDeAnexosAsync(evolucaoIds, ct);

    /// <summary>Bytes de um anexo — a única leitura que traz o arquivo do banco.</summary>
    public Task<byte[]?> ConteudoAnexoAsync(int anexoId, CancellationToken ct = default)
        => _repo.ConteudoDoAnexoAsync(anexoId, ct);

    /// <summary>
    /// Os bytes venham eles de onde vierem — banco ou armazenamento (set/2026). A tela
    /// chama ESTE método e não precisa saber onde o arquivo mora; sem ele, cada porta de
    /// "abrir anexo" decidiria por conta própria, e a que ficasse para trás abriria vazio
    /// justamente o vídeo.
    /// </summary>
    public async Task<byte[]?> ConteudoAnexoAsync(
        int anexoId, MidiaProntuarioService midia, CancellationToken ct = default)
    {
        var anexo = await _repo.ObterAnexoAsync(anexoId, ct);
        if (anexo is null) return null;

        return await midia.LerAsync(
            anexo.CaminhoRemoto, c => _repo.ConteudoDoAnexoAsync(anexoId, c), ct);
    }

    /// <param name="midia">
    /// Quando informado, arquivo GRANDE (vídeo, áudio) vai para o armazenamento da clínica
    /// em vez da coluna do banco — ver <see cref="MidiaProntuarioService"/>. Nulo mantém o
    /// comportamento de sempre: só cabe o que cabe em <see cref="TamanhoMaximoAnexo"/>.
    /// É opcional porque o anexo comum não pode passar a depender de a clínica ter
    /// contratado armazenamento nenhum.
    /// </param>
    public async Task<AnexoProntuario> AnexarAsync(
        int evolucaoId, string nomeArquivo, byte[] conteudo,
        TipoAnexo tipo = TipoAnexo.Documento, string? tipoConteudo = null,
        string? descricao = null, string? operador = null,
        MidiaProntuarioService? midia = null, CancellationToken ct = default)
    {
        var evolucao = await _repo.ObterEvolucaoAsync(evolucaoId, ct)
            ?? throw new InvalidOperationException("Evolução não encontrada.");

        if (conteudo.Length == 0)
            throw new InvalidOperationException("O arquivo está vazio.");

        // Sem o serviço de mídia o teto é o do BANCO — o limite protege o banco remoto: um
        // anexo gigante trava a sincronização de todo mundo, e o erro apareceria longe da
        // causa. Com ele, quem passa do teto vai para o armazenamento da clínica.
        if (midia is null && conteudo.Length > TamanhoMaximoAnexo)
            throw new InvalidOperationException(
                $"O arquivo tem {conteudo.Length / (1024 * 1024)} MB e o limite é "
                + $"{TamanhoMaximoAnexo / (1024 * 1024)} MB.");

        // ⚠️ ANTES de montar a linha: guardar que falha IMPEDE o anexo (a assimetria
        // escrita no serviço). Linha gravada com o arquivo perdido é um "abrir" que não
        // abre, num registro que a lei manda guardar por 20 anos.
        var destino = midia is null
            ? new MidiaProntuarioService.Destino(conteudo, null)
            : await midia.GuardarAsync(conteudo, nomeArquivo, tipoConteudo, ct);

        var anexo = new AnexoProntuario
        {
            EvolucaoId = evolucaoId,
            NomeArquivo = nomeArquivo.Trim(),
            Tipo = tipo,
            TipoConteudo = tipoConteudo,
            Conteudo = destino.NoBanco,
            CaminhoRemoto = destino.CaminhoRemoto,
            Tamanho = conteudo.Length,
            Descricao = Limpar(descricao),
            CriadoEm = DateTime.Now,
            CriadoPor = operador
        };

        await _repo.AdicionarAnexoAsync(anexo, ct);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "AnexoProntuario",
            Detalhe = $"{anexo.NomeArquivo} na sessão de {evolucao.Data:dd/MM/yyyy}",
            PacienteId = evolucao.PacienteId
        }, ct);

        await _repo.SalvarAsync(ct);
        return anexo;
    }

    /// <summary>
    /// RETIRA um anexo do prontuário sem apagá-lo (parcela 52).
    ///
    /// O laudo que sustentou uma conduta continua sendo parte da prova de que a conduta
    /// era razoável — mesmo depois de alguém concluir que o arquivo estava errado, e
    /// especialmente nesse caso. Como o resto do prontuário, ele sai da lista e fica.
    /// </summary>
    public async Task CancelarAnexoAsync(
        int anexoId, string motivo, string? operador = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException(
                "Diga por que o anexo está sendo retirado do prontuário.");

        var anexo = await _repo.ObterAnexoAsync(anexoId, ct)
            ?? throw new InvalidOperationException("Anexo não encontrado.");

        if (anexo.Cancelado)
            throw new InvalidOperationException("Este anexo já foi retirado.");

        anexo.CanceladoEm = DateTime.Now;
        anexo.MotivoCancelamento = motivo.Trim();
        anexo.CanceladoPor = operador;

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "AnexoRetirado",
            Detalhe = $"{anexo.NomeArquivo} — {motivo.Trim()}",
            PacienteId = anexo.Evolucao?.PacienteId
        }, ct);

        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// A evolução tem ALGUMA COISA registrada? É a única definição — a importação do
    /// prontuário antigo pergunta a mesma coisa antes de gravar, e duas definições
    /// divergiriam na primeira correção. A sessão que só decide o retorno ou o
    /// encaminhamento É uma sessão: são afirmações clínicas, não metadados.
    /// </summary>
    public static bool TemRegistro(Evolucao dados)
        => !string.IsNullOrWhiteSpace(dados.QueixaPrincipal)
           || !string.IsNullOrWhiteSpace(dados.Conduta)
           || !string.IsNullOrWhiteSpace(dados.TextoEvolucao)
           || !string.IsNullOrWhiteSpace(dados.Orientacoes)
           || !string.IsNullOrWhiteSpace(dados.HistoriaDoencaAtual)
           || !string.IsNullOrWhiteSpace(dados.ExameFisico)
           || !string.IsNullOrWhiteSpace(dados.HipoteseDiagnostica)
           || !string.IsNullOrWhiteSpace(dados.PlanoTerapeutico)
           || dados.RetornoSugeridoEm is not null
           || !string.IsNullOrWhiteSpace(dados.RetornoSugeridoNota)
           || !string.IsNullOrWhiteSpace(dados.Encaminhamento)
           || dados.EvaAntes is not null
           || dados.EvaDepois is not null;

    private static string? Limpar(string? valor)
        => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}
