using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Ui.Blazor.Componentes.SecoesDoPaciente;

/// <summary>
/// A FOLHA DO MÉDICO de um paciente aberto (out/2026): o que a <c>AtendimentoViewModel</c> /
/// <c>FolhaDaSessaoViewModel</c> do WPF carregavam e gravavam, sem WPF.
///
/// ⚠️ Ela é guardada pela TELA do paciente (<see cref="ITelaDoPaciente.Guardado{T}"/>), e não
/// pela seção: trocar de seção no rail DESMONTA a seção, e o rascunho de quem estava
/// escrevendo não pode ir junto. É também por ela que o "Salvar e finalizar" do cabeçalho
/// grava o que está escrito (<see cref="IFolhaAberta"/>) — com a seção à vista ou não.
///
/// As regras (o que é "em branco", o que é "há algo a gravar", o modelo, a reutilização, a
/// cópia) moram no <see cref="RascunhoDaSessao"/> e no <see cref="MapaDaSessao"/>, na
/// Application, com teste; aqui ficam as LEITURAS e a GRAVAÇÃO, na ordem do WPF.
/// </summary>
public sealed class FolhaDoAtendimento(IServiceScopeFactory escopos, ContextoDoPaciente contexto) : IFolhaAberta
{
    /// <summary>Quantas sessões anteriores a coluna traz (o prontuário inteiro é a seção Histórico).</summary>
    public const int SessoesAnterioresVisiveis = 5;

    /// <summary>A chave pela qual a tela guarda a folha (<see cref="ITelaDoPaciente.Guardado{T}"/>).</summary>
    public const string Chave = "folha-do-atendimento";

    public ContextoDoPaciente Contexto { get; } = contexto;

    public RascunhoDaSessao Rascunho { get; } = new();

    /// <summary>O mapa da sessão — nulo até ler o horário (e se a leitura dele falhar).</summary>
    public MapaDaSessao? Mapa { get; private set; }

    public List<ResumoSessaoAnterior> Anteriores { get; } = [];
    public List<AlertaDaFolha> AlertasClinicos { get; } = [];
    public List<AlertaDaFolha> Alertas { get; } = [];
    public List<PapelDeHoje> SaiuHoje { get; } = [];

    /// <summary>Registros do dia sem vínculo com horário (o "Vincular registro existente").</summary>
    public List<(int Id, string Rotulo)> RegistrosParaVincular { get; } = [];

    public SituacaoTermo? TermoPendente { get; private set; }

    public bool PodeIndicarBsv { get; private set; }
    public bool BsvIndicado { get; set; }

    public string LinhaDeContexto { get; private set; } = string.Empty;

    public bool Carregando { get; private set; }
    public bool NaoVerificado { get; private set; }
    public bool Carregada { get; private set; }

    /// <summary>Por que esta sessão não se edita aqui (nulo = edita). A tela desabilita e mostra a frase.</summary>
    public string? MotivoSomenteLeitura { get; private set; }
    public string? Mensagem { get; set; }
    public bool MensagemEhErro { get; set; }

    /// <summary>"Última gravação às 14h37" — a gravação NO PRONTUÁRIO (cada Salvar versiona).</summary>
    public string UltimaGravacao { get; private set; } = string.Empty;

    /// <summary>Quando o rascunho automático foi guardado pela última vez (nulo = nada pendente).</summary>
    public DateTime? RascunhoGuardadoEm { get; private set; }

    /// <summary>A linha do rodapé sobre o rascunho, ou nulo quando não há rascunho pendente.</summary>
    public string? RodapeDoRascunho => RascunhoGuardadoEm is { } em ? RascunhoAutomatico.Rodape(em, _horasDoPrazo) : null;

    /// <summary>Algo mudou (carga terminou, sessão gravada): a seção à vista se redesenha.</summary>
    public event Action? Mudou;

    /// <summary>O rascunho foi guardado: só o rodapé muda (o campo de texto NÃO é redesenhado).</summary>
    public event Action? RascunhoGuardado;

    private IReadOnlyList<CampoPersonalizadoProntuario> _definicoes = [];
    private CopiaEvolucaoPaciente? _ultimaParaCopiar;
    private int? _atendimentoId = contexto.AtendimentoId;
    private DateTime? _dataHoraDaSessao;
    private TimeOnly? _chegada;
    private TimeOnly? _saida;
    private bool _acessoRegistrado;
    private int _geracao;

    // O rascunho automático: o último conteúdo guardado, o da conferência anterior (para saber
    // se a pessoa PAROU de digitar), quando guardou, e as travas de gravação no ar.
    private string? _guardado;

    /// <summary>O conteúdo como estava ao abrir a folha ou na última gravação no prontuário.</summary>
    private string? _semAlteracao;

    /// <summary>
    /// Há texto digitado nesta visita que ainda não foi gravado no prontuário: o F5 e o Voltar do
    /// navegador perguntam antes de sair, como no posto (homologação dez/2026, Clínico R1-D17). O
    /// rascunho automático continua guardando; a pergunta evita a saída sem querer.
    /// </summary>
    public bool TemAlteracaoNaoGravada => Carregada && PodeEditarProntuario && _semAlteracao is not null && ConteudoAtual() != _semAlteracao;

    // D256: a evolução e o mapa como estão NO PRONTUÁRIO (nulo = ainda não há evolução gravada).
    private string? _noProntuario;
    private string? _mapaNoProntuario;

    /// <summary>
    /// D256 (homologação 23/12): há o que gravar E é diferente do que já está no prontuário — conta o rascunho
    /// recuperado e o mapa. Perguntar só <see cref="TemAlgoParaGravar"/> tratava a sessão já escrita por outro como
    /// texto novo: quem concluía sem tocar em nada gravava de novo, e o registro passava para o nome dele.
    /// </summary>
    public bool TemMudancaParaGravar => TemAlgoParaGravar
        && (_noProntuario is null || Comparavel(ConteudoAtual()) != _noProntuario
            || (Mapa is { } mapa && mapa.Fotografia() != _mapaNoProntuario));

    // Sem formatação é "" quando vem do editor e nulo quando vem do banco: a mesma coisa.
    private static string Comparavel(string conteudo) => ConteudoDoRascunho.Ler(conteudo) is { } c
        ? (c with { TextoEvolucaoFormatado = string.IsNullOrEmpty(c.TextoEvolucaoFormatado) ? null : c.TextoEvolucaoFormatado }).Serializar()
        : conteudo;

    private string? _conferenciaAnterior;
    // D145: a folha como estava quando o Salvar recusou; mudou o que está nela, a frase da recusa sai.
    private string? _conteudoDaRecusa;
    private DateTime? _ultimaGuarda;
    private int? _horasDoPrazo;
    private bool _guardando;
    private bool _salvando;
    // O que o Salvar em curso MANDOU ao prontuário (nulo fora do Salvar). A releitura do fim do Salvar
    // compara com o que está na folha: o que a pessoa escreveu DEPOIS do clique não pode ser trocado
    // pelo que foi gravado (dez/2026 — o texto digitado durante salvar/concluir/reler sumia).
    private string? _enviadoAoSalvar;
    private bool _escritoDuranteOSalvar;
    // O horário da evolução aberta: a aberta pela busca pode já estar ligada a um.
    private int? _horarioDaEvolucao;

    /// <summary>
    /// O editor da evolução à vista (D155), posto pela seção: o Salvar relê o campo nele antes de
    /// gravar, e apaga a cópia local depois. Nulo com a seção fora da tela (o rail em outra seção).
    /// </summary>
    public EditorTextoClinico? Editor { get; set; }

    /// <summary>A chave da cópia local do editor (D155): por usuário e por sessão, como o rascunho do servidor.</summary>
    public string ChaveDaCopiaLocal => string.Join(':', SessaoUsuario.Atual.UsuarioId, Contexto.PacienteId,
        Contexto.AgendamentoId?.ToString() ?? "-", Contexto.DiaDaSessao.ToString("yyyy-MM-dd"));

    /// <summary>Quando o texto que a folha abriu foi gravado no servidor (rascunho ou evolução); nulo = nada.</summary>
    public DateTime? TextoDoServidorEm { get; private set; }

    // A folha abriu com um rascunho com texto (do servidor ou da aba): o Salvar não grava o vazio por cima (D155).
    private bool _rascunhoComTexto;

    // D155: qual folha é esta e a vez da última mudança dela. Duas páginas da mesma sessão (a que o navegador
    // largou e a que abriu depois) disputam UM rascunho: vale o que foi escrito por último, não o que gravou por último.
    private readonly Guid _folha = Guid.NewGuid();
    private long _vez = EscritaDaFolha.ProximaVez();
    private bool _vezMarcada;

    private EscritaDaFolha Escrita => new(_folha, _vez);

    /// <summary>O texto da evolução mudou AGORA. Os outros campos são vistos na conferência seguinte.</summary>
    public void TextoEscrito()
    {
        _vez = EscritaDaFolha.ProximaVez();
        _vezMarcada = true;
    }

    /// <summary>A cópia local da aba voltou para a folha (D155): o aviso "Rascunho recuperado".</summary>
    public void CopiaLocalRecuperada(DateTime escritoEm)
    {
        _rascunhoComTexto = true;
        Mensagem = RascunhoAutomatico.RecuperadoDoNavegador(escritoEm);
        MensagemEhErro = false;
        Avisar();
    }

    /// <summary>
    /// O navegador foi fechado antes de o fim do texto chegar (D155): não há o que recuperar, e o aviso vence o
    /// "Recuperamos…" da carga, que sozinho dava a entender que o texto tinha voltado inteiro.
    /// </summary>
    public void FimDoTextoNaoChegou(DateTime escritoEm)
    {
        Mensagem = RascunhoAutomatico.FimNaoChegou(escritoEm);
        MensagemEhErro = true;
        Avisar();
    }

    /// <summary>
    /// ANTES DE GRAVAR (D155): o texto da evolução é o que está NA TELA, relido pelo editor — e o
    /// vazio não vai por cima de um rascunho com texto. Nulo = pode gravar; senão, a frase da recusa.
    /// </summary>
    public async Task<string?> ConferirOEscritoNaTelaAsync()
    {
        if (Editor is { } editor && await editor.ConferirAntesDeGravarAsync() is { } recusa) return recusa;
        if (string.IsNullOrWhiteSpace(Rascunho.TextoEvolucao) && (_rascunhoComTexto || Editor?.CopiaComTexto == true))
            return RascunhoAutomatico.EvolucaoVaziaComRascunho;
        return null;
    }

    private ChaveDoRascunho ChaveDoRascunho => new(Contexto.PacienteId, SessaoUsuario.Atual.ProfissionalId,
        Contexto.AgendamentoId, Contexto.DiaDaSessao);

    private string ConteudoAtual() => ConteudoDoRascunho.De(Rascunho).Serializar();

    /// <summary>
    /// O RASCUNHO AUTOMÁTICO (out/2026, "como no Excel"). Chamado pela seção a cada
    /// <see cref="RascunhoAutomatico.Intervalo"/> e ao sair dela (<paramref name="forcar"/>):
    /// guarda o que está na tela quando mudou e a pessoa parou de digitar (ou passou o teto),
    /// numa gravação pequena e fora da tela — sem "salvando…", sem redesenhar o campo. Falha
    /// vai ao log e tenta de novo na próxima conferência; nunca interrompe quem escreve.
    /// </summary>
    public async Task ConferirRascunhoAsync(bool forcar = false)
    {
        if (!Carregada || Carregando || _salvando || _guardando || Contexto.PacienteId == 0 || !PodeEditarProntuario)
            return;
        var atual = ConteudoAtual();
        if (LargarARecusaSeMudou(atual)) RascunhoGuardado?.Invoke(); // só o rodapé se redesenha
        var deve = forcar
            ? atual != _guardado
            : RascunhoAutomatico.DeveGuardar(atual, _guardado, _conferenciaAnterior, DateTime.Now, _ultimaGuarda);
        if (atual != _conferenciaAnterior && !_vezMarcada) _vez = EscritaDaFolha.ProximaVez();
        _vezMarcada = false;
        _conferenciaAnterior = atual;
        if (!deve) return;

        _guardando = true;
        try
        {
            using var escopo = escopos.CreateScope();
            if (escopo.ServiceProvider.GetService<IRascunhosDaSessao>() is not { } rascunhos) return;
            var em = await rascunhos.GuardarAsync(ChaveDoRascunho, atual,
                Rascunho.EvolucaoId == 0 ? null : Rascunho.EvolucaoId, SessaoUsuario.Atual.Operador, Escrita);
            _guardado = atual;
            if (em is null) return; // outra página tem o texto mais novo: não insiste até a pessoa escrever aqui
            _ultimaGuarda = DateTime.Now;
            RascunhoGuardadoEm = em;
            RascunhoGuardado?.Invoke();
        }
        catch (Exception ex)
        {
            Clinica.Application.Diagnostico.Registrar("Consultório — rascunho automático não pôde ser guardado; tenta de novo", ex);
        }
        finally { _guardando = false; }
    }

    /// <summary>
    /// D145 (homologação 19/12, F8.2): "Registre ao menos a dor (EVA)…" ficava no rodapé com a EVA e a evolução
    /// já preenchidas, até o próximo Salvar. A frase da recusa do Salvar sai quando a folha muda depois dela.
    /// </summary>
    private bool LargarARecusaSeMudou(string atual)
    {
        if (_conteudoDaRecusa is not { } naRecusa || atual == naRecusa) return false;
        _conteudoDaRecusa = null;
        if (!MensagemEhErro) return false;
        Mensagem = null;
        MensagemEhErro = false;
        return true;
    }

    public int EvolucaoId => Rascunho.EvolucaoId;
    public bool SessaoEmBranco => Rascunho.SessaoEmBranco;
    public bool TemAlgoParaGravar => Rascunho.TemAlgoParaGravar(Mapa?.TemConteudo == true);
    public bool TemUltimaParaCopiar => _ultimaParaCopiar is not null;

    /// <summary>
    /// O Salvar do médico também conclui o horário e gera as guias — só quando a sessão TEM
    /// horário (o da tela ou o da evolução aberta), a mesma conta do <see cref="TentarSalvarAsync"/>.
    /// Aberta pela busca, sem horário, ele só grava, e o botão não promete a conclusão.
    /// </summary>
    public bool ConcluiAoSalvar
        => FinalizacaoDaSessao.SalvarConclui(SessaoUsuario.Atual.Perfil, SessaoUsuario.Atual.ProfissionalId, ProfissionalDoHorario(Contexto.AgendamentoId ?? _horarioDaEvolucao))
        && (Contexto.AgendamentoId ?? _horarioDaEvolucao) is not null;

    // D161: de quem é o horário desta folha (o Gerente no próprio horário conclui ao salvar, como o médico).
    private int? _profissionalDoHorario;
    private int? ProfissionalDoHorario(int? horario) => horario is not null && horario == Contexto.AgendamentoId ? _profissionalDoHorario : null;

    /// <summary>A última tentativa gravou a evolução, mesmo que a conclusão tenha falhado depois.</summary>
    public bool GravouNaUltimaTentativa { get; private set; }

    /// <summary>Metade VISÍVEL do "escrever no prontuário": a enfermagem registra pela passagem dela.</summary>
    public static bool PodeEditarProntuario
        => SessaoUsuario.Atual.Perfil != PerfilAcesso.Enfermagem && SessaoUsuario.Atual.Pode(Permissao.EditarProntuario);

    /// <summary>O que a sessão tem AGORA para dar aos papéis (a coluna EMITIR).</summary>
    public HerancaDaSessao Heranca() => new(
        Contexto.PacienteId,
        Cid: Rascunho.CidSessao,
        Hipotese: Rascunho.HipoteseDiagnostica,
        Chegada: _chegada,
        Saida: _saida,
        AgendamentoId: Contexto.AgendamentoId,
        // Sem sessão salva não há evolução para apontar — vínculo para lugar nenhum.
        EvolucaoId: Rascunho.EvolucaoId == 0 ? null : Rascunho.EvolucaoId,
        DataHoraDaSessao: _dataHoraDaSessao);

    public void AtendimentoNasceu(int atendimentoId) => _atendimentoId = atendimentoId;

    /// <summary>Copia a ÚLTIMA evolução salva (lida na carga) para a folha; nulo quando não há.</summary>
    public string? CopiarUltima() => _ultimaParaCopiar is { } m ? Rascunho.Copiar(m) : null;

    private void Avisar() => Mudou?.Invoke();

    /// <summary>
    /// Lê o horário, a sessão dele (para CONTINUAR o registro, nunca abrir um segundo), as
    /// anteriores, os avisos, os sinais vitais da enfermagem e o que já saiu hoje. Descarte de
    /// resposta fora de ordem pelo contador; publicação depois do último await.
    /// </summary>
    public async Task CarregarAsync()
    {
        var geracao = ++_geracao;
        var ctx = Contexto;
        Carregando = true;
        NaoVerificado = false;
        Mensagem = null;
        MensagemEhErro = false;
        _conteudoDaRecusa = null;
        // Zerado ANTES da leitura: a lista do paciente anterior não pode ficar na tela com o
        // "2ª via" apontando para o documento de outra pessoa enquanto esta carga corre.
        SaiuHoje.Clear();
        Avisar();

        try
        {
            using var escopo = escopos.CreateScope();
            var p = escopo.ServiceProvider;
            var prontuario = p.GetRequiredService<ProntuarioService>();

            var podeIndicarBsv = false;
            var bsvIndicado = false;
            if (ctx.AgendamentoId is { } horarioBsv
                && SessaoUsuario.Atual.Pode(Permissao.Prescrever | Permissao.EditarProntuario))
            {
                var bsv = await p.GetRequiredService<IAcompanhamentoPacienteService>()
                    .EstadoBsvAsync(SessaoUsuario.Atual.UsuarioId, horarioBsv);
                podeIndicarBsv = bsv.PodeIndicar;
                bsvIndicado = bsv.Indicado;
            }

            // A trilha de LEITURA (ponto 4 do compromisso): uma vez por paciente.
            if (!_acessoRegistrado)
            {
                _acessoRegistrado = true;
                await p.GetRequiredService<AcessoProntuarioService>()
                    .RegistrarAsync(ctx.PacienteId, SessaoUsuario.Atual.Operador, OrigemAcessoProntuario.Atendimento);
            }

            var sessoes = await prontuario.DoPacienteAsync(ctx.PacienteId);
            if (geracao != _geracao) return;

            // Os campos personalizados — a MODALIDADE do horário decide quais aparecem; sem
            // horário, os de todas. Falhar aqui não impede escrever, mas vai ao log.
            IReadOnlyList<CampoPersonalizadoProntuario> definicoes = [];
            try
            {
                string? modalidade = null;
                if (ctx.AgendamentoId is { } idModalidade)
                    modalidade = (await p.GetRequiredService<IClinicaRepositorio>().ObterAgendamentoAsync(idModalidade))?.ModalidadeCodigo;
                definicoes = await p.GetRequiredService<CampoPersonalizadoService>().DaSessaoAsync(modalidade);
            }
            catch (Exception ex)
            {
                Clinica.Application.Diagnostico.Registrar("Consultório — campos personalizados não puderam ser lidos", ex);
            }
            if (geracao != _geracao) return;

            Evolucao? doHorario = null;
            IReadOnlyList<Agendamento> doDia = [];
            if (ctx.AgendamentoId is { } agendamentoId)
            {
                var diaDoHorario = ctx.DiaDaSessao;
                doDia = await p.GetRequiredService<ConsultorioService>().SessoesDoPacienteNoDiaAsync(ctx.PacienteId, diaDoHorario);
                if (geracao != _geracao) return;
                // A MESMA definição do cartão do Meu dia ("já escrita"), com as sessões irmãs.
                doHorario = ConsultorioService.EvolucaoDoHorario(sessoes, agendamentoId, ctx.PacienteId, diaDoHorario, doDia);
            }

            // A sessão que ESTA folha já gravou continua aberta na releitura, com ou sem horário.
            // Aberto pela busca (sem horário), o "relê tudo" de depois do Salvar caía no Limpar:
            // o texto sumia da tela com o rodapé dizendo "registrada", e o próximo Salvar criava
            // uma SEGUNDA evolução em vez de corrigir a primeira (a clínica, 22/10/2026).
            if (doHorario is null && Rascunho.EvolucaoId != 0)
                doHorario = sessoes.FirstOrDefault(e => e.Id == Rascunho.EvolucaoId && e.CanceladaEm is null);

            var vincular = new List<(int, string)>();
            if (doHorario is null && ctx.AgendamentoId is not null && ctx.DataDoHorario is { } dia)
                vincular.AddRange(sessoes
                    .Where(e => e.CanceladaEm is null && e.AgendamentoId is null && e.AtendimentoId is null && e.Data == dia)
                    .Select(e => (e.Id,
                        $"Registro #{e.Id} · {e.Data:dd/MM/yyyy} · {e.Profissional?.Nome ?? "sem profissional informado"}")));

            // O mapa da sessão aberta (1:1 com a evolução): falhar não impede escrever.
            MapaDaSessao? mapa = new();
            if (doHorario is not null)
            {
                try
                {
                    if (await p.GetRequiredService<MapaCorporalService>().DaEvolucaoAsync(doHorario.Id) is { } gravado)
                        mapa.Substituir(gravado.Pontos.OrderBy(x => x.Ordem).ThenBy(x => x.Id), gravado.Observacoes,
                            gravado.ProtocoloOrigemId, guardarParaDesfazer: false);
                }
                catch (Exception ex)
                {
                    Clinica.Application.Diagnostico.Registrar("Consultório — mapa corporal da sessão não pôde ser lido", ex);
                    mapa = null;
                }
            }
            // O texto escrito e não salvo desta sessão (o rascunho automático) e o prazo que o
            // rodapé promete. Falhar aqui não impede escrever: a folha abre com o que está salvo.
            RascunhoAberto? aberto = null;
            int? horasDoPrazo = null;
            try
            {
                if (PodeEditarProntuario && p.GetService<IRascunhosDaSessao>() is { } rascunhos)
                    aberto = await rascunhos.AbertoAsync(ChaveDoRascunho);
                var regra = await p.GetRequiredService<PoliticaConclusaoService>().ObterAsync();
                horasDoPrazo = regra.Automatica ? regra.Horas : null;
            }
            catch (Exception ex)
            {
                Clinica.Application.Diagnostico.Registrar("Consultório — rascunho automático não pôde ser lido", ex);
            }
            // Quem não pode escrever ESTA sessão vê a folha só para leitura, com o porquê
            // (homologação 11/12/2026: R1-A17 sem profissional; R1-B1/R6-B2 concluída de outro autor).
            string? motivoSomenteLeitura = null;
            if (PodeEditarProntuario && SessaoUsuario.Atual.ProfissionalId is null)
                motivoSomenteLeitura = FraseSemProfissional;
            else if (PodeEditarProntuario && doHorario is not null
                     && !ProntuarioService.EhAutor(doHorario, SessaoUsuario.Atual.ProfissionalId, SessaoUsuario.Atual.Operador)
                     && await p.GetRequiredService<ProntuarioService>().SessaoConcluidaAsync(doHorario))
                motivoSomenteLeitura = ProntuarioService.FraseSoOAutorCorrige;
            if (geracao != _geracao) return;

            // ===== Publicação (sem await até o fim do bloco) =====
            MotivoSomenteLeitura = motivoSomenteLeitura;
            // Releitura do Salvar: o que está na folha AGORA (antes de o Preencher trocar pelo gravado).
            // Diferente do que o Salvar mandou = a pessoa continuou escrevendo enquanto gravava.
            var escritoDepois = _enviadoAoSalvar is { } enviado && ConteudoAtual() is var naFolha && naFolha != enviado
                ? ConteudoDoRascunho.Ler(naFolha) : null;
            _escritoDuranteOSalvar = false;
            _definicoes = definicoes;
            _horasDoPrazo = horasDoPrazo;
            Rascunho.Campos.Clear();
            Rascunho.Campos.AddRange(definicoes.Select(CampoDaSessaoNaTela.De));
            _horarioDaEvolucao = doHorario?.AgendamentoId;
            if (doHorario is not null) Rascunho.Preencher(doHorario);
            else
            {
                Rascunho.Limpar(ctx.DataDoHorario, DateOnly.FromDateTime(DateTime.Today));
                UltimaGravacao = string.Empty;
            }
            // D256: lido ANTES de o rascunho recuperado entrar — é com o prontuário que o Concluir compara.
            _noProntuario = doHorario is null ? null : Comparavel(ConteudoAtual());
            _mapaNoProntuario = mapa?.Fotografia();
            // O rascunho só vence o que está salvo quando é MAIS NOVO que a última gravação.
            RascunhoGuardadoEm = null;
            var recuperado = false;
            if (aberto is not null && ConteudoDoRascunho.Ler(aberto.Conteudo) is { } conteudo
                && (doHorario is null || aberto.AtualizadoEm > (doHorario.AtualizadoEm ?? doHorario.CriadoEm)))
            {
                conteudo.Aplicar(Rascunho);
                if (Rascunho.EvolucaoId == 0 && aberto.EvolucaoId is { } continua) Rascunho.EvolucaoId = continua;
                RascunhoGuardadoEm = aberto.AtualizadoEm;
                recuperado = true;
            }
            _rascunhoComTexto = recuperado && !string.IsNullOrWhiteSpace(Rascunho.TextoEvolucao);
            TextoDoServidorEm = recuperado ? aberto!.AtualizadoEm : doHorario is null ? null : doHorario.AtualizadoEm ?? doHorario.CriadoEm;
            _guardado = ConteudoAtual();
            _semAlteracao = _guardado;
            _conferenciaAnterior = _guardado;
            _vez = EscritaDaFolha.ProximaVez();
            if (escritoDepois is not null)
            {
                // Volta à folha o que foi escrito depois do clique. _guardado fica com o GRAVADO: o
                // rascunho automático vê a diferença e guarda o texto novo na próxima conferência.
                escritoDepois.Aplicar(Rascunho);
                _conferenciaAnterior = ConteudoAtual();
                _escritoDuranteOSalvar = true;
            }
            if (recuperado)
            {
                Mensagem = RascunhoAutomatico.Recuperado(aberto!.AtualizadoEm);
                MensagemEhErro = false;
            }
            Mapa = mapa;

            PodeIndicarBsv = podeIndicarBsv;
            BsvIndicado = bsvIndicado;
            RegistrosParaVincular.Clear();
            RegistrosParaVincular.AddRange(vincular);
            _ultimaParaCopiar = CopiaEvolucaoPaciente.Ultima(sessoes, ctx.PacienteId, Rascunho.EvolucaoId, Rascunho.Data);

            Anteriores.Clear();
            Anteriores.AddRange(sessoes.Where(e => e.Id != Rascunho.EvolucaoId).Take(SessoesAnterioresVisiveis)
                .Select(ResumoSessaoAnterior.De));

            _dataHoraDaSessao = null;
            _chegada = null;
            _saida = null;
            _profissionalDoHorario = null;
            if (ctx.AgendamentoId is { } idHorario && doDia.FirstOrDefault(x => x.Id == idHorario) is { } horario)
            {
                _dataHoraDaSessao = horario.DataHora;
                _profissionalDoHorario = horario.ProfissionalId;
                _chegada = horario.ChegadaEm is { } chegou ? TimeOnly.FromDateTime(chegou) : null;
                // A saída só existe depois de encerrar: escrever "agora" numa declaração
                // afirmaria um fato que ainda não aconteceu.
                _saida = horario.FimAtendimentoEm is { } saiu ? TimeOnly.FromDateTime(saiu) : null;
                if (horario.AtendimentoId is { } nasceu) _atendimentoId = nasceu;
            }

            // Dois grupos independentes, cada um no SEU escopo (o apoio abre outro DbContext).
            var dataDaSessao = doHorario?.Data ?? ctx.DiaDaSessao;
            await Task.WhenAll(
                CarregarAlertasAsync(p, dataDaSessao, geracao),
                CarregarApoioAsync(ctx.PacienteId, dataDaSessao, geracao));
            if (geracao != _geracao) return;
            Carregada = true;
        }
        catch (Exception ex)
        {
            if (geracao != _geracao) return;
            NaoVerificado = true;
            Clinica.Application.Diagnostico.Registrar("Consultório — atendimento não pôde ser carregado", ex);
            Mensagem = ex.Message;
            MensagemEhErro = true;
        }
        finally
        {
            if (geracao == _geracao) Carregando = false;
            Avisar();
        }
    }

    /// <summary>Sinais vitais da enfermagem (com procedência) e o que já saiu hoje — falham SOZINHOS.</summary>
    private async Task CarregarApoioAsync(int pacienteId, DateOnly dataDaSessao, int geracao)
    {
        using var escopo = escopos.CreateScope();
        var p = escopo.ServiceProvider;

        string? vitais = null, procedencia = null;
        var vitaisFalhou = false;
        try
        {
            if (await p.GetRequiredService<ConsultorioService>().SinaisVitaisDaSessaoAsync(pacienteId, dataDaSessao) is { } s)
            {
                vitais = s.Resumo;
                procedencia = s.Procedencia;
            }
        }
        catch (Exception ex)
        {
            vitaisFalhou = true;
            Clinica.Application.Diagnostico.Registrar("Consultório — sinais vitais da enfermagem não puderam ser lidos", ex);
        }
        if (geracao != _geracao) return;
        LinhaDeContexto = ContextoDaFolha.Montar(
            ResumoSessaoAnterior.ContextoDaUltima(Anteriores.FirstOrDefault()), vitais, procedencia, vitaisFalhou);

        await CarregarSaiuHojeAsync(p, geracao);
    }

    /// <summary>O que já saiu para este paciente NO DIA desta sessão (a lista curta da coluna EMITIR).</summary>
    public async Task RelerSaiuHojeAsync()
    {
        using var escopo = escopos.CreateScope();
        await CarregarSaiuHojeAsync(escopo.ServiceProvider, _geracao);
        Avisar();
    }

    private async Task CarregarSaiuHojeAsync(IServiceProvider p, int geracao)
    {
        var doDia = Rascunho.Data;
        try
        {
            var todos = await p.GetRequiredService<DocumentoClinicoService>().DoPacienteAsync(Contexto.PacienteId);
            if (geracao != _geracao || doDia != Rascunho.Data) return;
            var linhas = todos.Where(d => d.Data == doDia).Select(PapelDeHoje.De).ToList();
            SaiuHoje.Clear();
            SaiuHoje.AddRange(linhas);
        }
        catch (Exception ex)
        {
            if (geracao != _geracao) return;
            Clinica.Application.Diagnostico.Registrar("Consultório — documentos do dia não puderam ser lidos", ex);
            SaiuHoje.Clear();
        }
    }

    /// <summary>Os avisos: o prontuário falha SEPARADO do administrativo, e cada falha DIZ que falhou.</summary>
    private async Task CarregarAlertasAsync(IServiceProvider p, DateOnly dataDaSessao, int geracao)
    {
        var pacienteId = Contexto.PacienteId;
        var clinicos = new List<AlertaDaFolha>();
        var administrativos = new List<AlertaDaFolha>();
        SituacaoTermo? pendente = null;

        try
        {
            clinicos.AddRange(AlertasDaFolha.DosProblemas(await p.GetRequiredService<ProblemaPacienteService>().AlertasAsync(pacienteId)));
        }
        catch (Exception ex)
        {
            Clinica.Application.Diagnostico.Registrar("Consultório — lista de problemas do paciente não pôde ser lida", ex);
            clinicos.Add(new AlertaDaFolha(AlertasDaFolha.FalhaProblemas, false));
        }

        try
        {
            if (geracao != _geracao) return;
            var recentes = await p.GetRequiredService<EvolucaoEnfermagemService>().DoPacienteAsync(pacienteId, limite: 30);
            clinicos.AddRange(AlertasDaFolha.DasIntercorrencias(recentes, DateTime.Now));
        }
        catch (Exception ex)
        {
            Clinica.Application.Diagnostico.Registrar("Consultório — intercorrências de enfermagem não puderam ser lidas", ex);
            clinicos.Add(new AlertaDaFolha(AlertasDaFolha.FalhaIntercorrencias, false));
        }

        try
        {
            if (geracao != _geracao) return;
            var resposta = await p.GetRequiredService<ElegibilidadeService>().ConferirAsync(pacienteId, dataDaSessao);
            administrativos.AddRange(resposta.Alertas.Select(a => new AlertaDaFolha(a.Descricao, a.Urgencia == NivelUrgencia.Vermelho)));
            var situacoes = resposta.TermosDoDia
                            ?? await p.GetRequiredService<TermoProcedimentoService>().SituacaoDoDiaAsync(pacienteId, dataDaSessao);
            pendente = PendenciasDeTermo.Primeira(situacoes);
        }
        catch (Exception ex)
        {
            Clinica.Application.Diagnostico.Registrar("Consultório — alertas do paciente não puderam ser lidos", ex);
            administrativos.Add(new AlertaDaFolha(AlertasDaFolha.FalhaAdministrativos, false));
        }

        // Chegou tarde: publicar seria mostrar a alergia de quem saiu ao lado do nome de quem entrou.
        if (geracao != _geracao) return;
        AlertasClinicos.Clear();
        AlertasClinicos.AddRange(clinicos);
        Alertas.Clear();
        Alertas.AddRange(administrativos);
        TermoPendente = pendente;
    }

    /// <summary>Relê só os avisos (depois de colher o termo — abrir a coleta já EMITE o termo numerado).</summary>
    public async Task RelerAvisosAsync()
    {
        using var escopo = escopos.CreateScope();
        await CarregarAlertasAsync(escopo.ServiceProvider, Rascunho.Data, _geracao);
        Avisar();
    }

    /// <summary>
    /// Grava a sessão e DIZ se conseguiu. O <c>bool</c> existe por causa do Finalizar: se a
    /// gravação falhar, o carimbo de fim não pode acontecer. O perfil Profissional conclui o
    /// horário junto (as guias aplicáveis), como no WPF — falhar a conclusão NÃO desfaz a
    /// evolução: a frase diz isso, a folha relê o que foi gravado e
    /// <see cref="GravouNaUltimaTentativa"/> avisa a tela, mas a resposta continua falsa.
    /// </summary>
    /// <summary>A recusa do acesso sem profissional vinculado (R1-A17).</summary>
    public const string FraseSemProfissional =
        "Só profissional de saúde escreve evolução. Este acesso não está vinculado a um profissional: "
        + "peça ao profissional que registre, ou vincule o acesso em Gestão › Acessos.";

    public async Task<bool> TentarSalvarAsync()
    {
        // Enquanto grava, o rascunho automático espera: guardar no meio criaria um rascunho
        // novo com o texto que acabou de ir para o prontuário.
        _salvando = true;
        GravouNaUltimaTentativa = false;
        try
        {
            if (!PodeEditarProntuario)
                throw new UnauthorizedAccessException("Use Atendimento de enfermagem para registrar sua evolução BSV.");
            SessaoUsuario.Atual.Exigir(Permissao.EditarProntuario, "escrever no prontuário");
            if (Contexto.PacienteId == 0)
                throw new InvalidOperationException("Escolha o paciente antes de escrever a sessão.");
            // R1-A17 (homologação 11/12/2026): evolução é de profissional de saúde. O acesso da
            // gestão sem vínculo gravava sessão avulsa com autor "—" no prontuário e no PDF.
            if (SessaoUsuario.Atual.ProfissionalId is null)
                throw new InvalidOperationException(FraseSemProfissional);

            // D155: o que vai é o que está na tela, relido agora — não o último aviso que chegou.
            if (await ConferirOEscritoNaTelaAsync() is { } recusa)
                throw new InvalidOperationException(recusa);

            Evolucao salva;
            _enviadoAoSalvar = ConteudoAtual();
            using (var escopo = escopos.CreateScope())
            {
                salva = await escopo.ServiceProvider.GetRequiredService<ProntuarioService>().SalvarAsync(
                    Rascunho.ParaGravacao(Contexto.PacienteId, SessaoUsuario.Atual.ProfissionalId,
                        Contexto.AgendamentoId, _atendimentoId, _definicoes),
                    SessaoUsuario.Atual.Operador, mapa: Mapa?.ParaGravacao(),
                    alteradaEmLida: Rascunho.EvolucaoId == 0 ? null : Rascunho.AlteradaEmLida);
            }

            Rascunho.EvolucaoId = salva.Id;
            Rascunho.AlteradaEmLida = ProntuarioService.UltimaAlteracao(salva);
            _horarioDaEvolucao = salva.AgendamentoId;
            GravouNaUltimaTentativa = true;
            _semAlteracao = ConteudoAtual();
            _noProntuario = Comparavel(_enviadoAoSalvar);
            _mapaNoProntuario = Mapa?.Fotografia();
            UltimaGravacao = $"Última gravação às {DateTime.Now:HH':'mm}";
            // No prontuário: a cópia local da aba sai (só se ainda for o texto salvo).
            if (Editor is { } editorSalvo) await editorSalvo.ApagarCopiaAsync(salva.TextoEvolucao);
            // Foi para o prontuário: o rascunho encerra. Se falhar, o rascunho fica mais VELHO que
            // a gravação, e a rotina do prazo o encerra sem regravar (RascunhoEvolucao.Superado).
            try
            {
                using var escopoRascunho = escopos.CreateScope();
                if (escopoRascunho.ServiceProvider.GetService<IRascunhosDaSessao>() is { } rascunhos)
                    await rascunhos.EncerrarAsync(ChaveDoRascunho, salva.Id, Escrita);
                RascunhoGuardadoEm = null;
            }
            catch (Exception ex)
            {
                Clinica.Application.Diagnostico.Registrar("Consultório — rascunho não encerrou depois do Salvar", ex);
            }
            Mensagem = Rascunho.FraseDepoisDeGravar();
            MensagemEhErro = false;

            var concluiu = true;
            if (salva.AgendamentoId is { } horario
                && FinalizacaoDaSessao.SalvarConclui(SessaoUsuario.Atual.Perfil, SessaoUsuario.Atual.ProfissionalId, ProfissionalDoHorario(horario)))
            {
                try
                {
                    using var escopoConclusao = escopos.CreateScope();
                    var fim = await escopoConclusao.ServiceProvider.GetRequiredService<AgendaService>()
                        .ConcluirAtendimentoClinicoAsync(horario, SessaoUsuario.Atual.Operador,
                            usuarioId: SessaoUsuario.Atual.UsuarioId, permitirEnfermagemPosterior: true);
                    _atendimentoId = fim.Atendimento.Id;
                    var quantidade = fim.Atendimento.Codigos.Count(c => c.Status != StatusCodigo.NaoAplicavel);
                    Mensagem = "Sessão salva e concluída" + (quantidade == 0 ? "." : ", atendimento registrado.")
                               + " A enfermagem pode registrar depois na mesma sessão."
                               + (fim.Avisos.Count > 0 ? " " + string.Join(" · ", fim.Avisos) : string.Empty);
                }
                catch (Exception ex)
                {
                    Clinica.Application.Diagnostico.Registrar("Evolução salva; conclusão pendente", ex);
                    Mensagem = "A evolução foi salva, mas a conclusão ficou pendente: " + ex.Message;
                    MensagemEhErro = true;
                    // Sem voltar daqui: a evolução está no prontuário, e a releitura abaixo põe
                    // as anteriores e a curva da dor em dia com ela.
                    concluiu = false;
                }
            }

            // Depois de gravar, relê tudo — inclusive as anteriores e a curva da dor —, sem
            // perder a frase do desfecho (a carga começa zerando a mensagem). A conclusão que
            // falhou vence a frase neutra da carga: é ela que pede ação.
            var frase = Mensagem;
            var erro = MensagemEhErro;
            await CarregarAsync();
            if (Mensagem is null || (erro && !MensagemEhErro))
            {
                Mensagem = frase;
                MensagemEhErro = erro;
            }
            if (_escritoDuranteOSalvar)
                Mensagem = $"{Mensagem} {FraseEscritoDuranteOSalvar}".Trim();
            Avisar();
            return concluiu;
        }
        catch (Exception ex)
        {
            Clinica.Application.Diagnostico.Registrar("Consultório — sessão não pôde ser salva", ex);
            Mensagem = ex.Message;
            MensagemEhErro = true;
            _conteudoDaRecusa = ConteudoAtual();
            Avisar();
            return false;
        }
        finally
        {
            _salvando = false;
            _enviadoAoSalvar = null;
        }
    }

    /// <summary>O aviso de quando a pessoa continuou escrevendo enquanto a sessão era salva.</summary>
    public const string FraseEscritoDuranteOSalvar =
        "O que você escreveu enquanto salvava continua na folha e ainda não foi salvo: clique em Salvar de novo.";

    /// <summary>A última releitura do Salvar devolveu à folha o que foi escrito depois do clique.</summary>
    public bool EscritoDuranteOSalvar => _escritoDuranteOSalvar;
}
