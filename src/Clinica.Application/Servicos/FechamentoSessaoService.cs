using System.Globalization;
using System.Text.Json;
using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Um insumo sugerido para a baixa do fechamento, com o saldo que existe hoje.</summary>
public sealed record InsumoSugerido(
    int ItemId,
    string Nome,
    string Unidade,
    decimal Quantidade,
    decimal Saldo)
{
    /// <summary>Sugestão maior que o saldo — a tela avisa antes de a baixa ser recusada.</summary>
    public bool SemSaldo => Quantidade > Saldo;
}

/// <summary>
/// O que vai acontecer quando a sessão for concluída. É PROPOSTA: nada aqui foi gravado.
///
/// A recepção confirma na tela, e é de propósito que ela veja tudo de uma vez — pacote,
/// insumo e dinheiro saem do mesmo ato (o paciente que acabou de ser atendido), e pedir
/// três telas diferentes para o mesmo ato é como o débito do pacote deixava de acontecer.
/// </summary>
public sealed record PropostaFechamento(
    int AgendamentoId,
    int PacienteId,
    string Paciente,
    DateOnly Data,
    SaldoPacote? PacoteADebitar,
    decimal? ValorSugerido,
    string? ProcedenciaDoValor,
    FormaPagamento? FormaSugerida,
    bool SugereLancamento,
    IReadOnlyList<InsumoSugerido> Insumos,
    bool EhParticular = false)
{
    /// <summary>Há pacote com saldo utilizável hoje.</summary>
    public bool TemPacote => PacoteADebitar is not null;

    /// <summary>
    /// Particular SEM pacote e SEM preço sugerido — a recepção precisa digitar o valor, e a
    /// tela diz por quê em vez de deixar o campo vazio parecendo "grátis".
    /// </summary>
    public bool ParticularSemPreco => EhParticular && !TemPacote && ValorSugerido is null;

    /// <summary>
    /// A entrada que JÁ ESTÁ no caixa, recebida e SEM forma de pagamento (dez/2026): o particular entra sozinho
    /// quando a sessão é lançada (<see cref="ReceitaDoParticularService"/>, decisão do dono), e o fechamento só
    /// completa COMO foi pago, nessa mesma linha. Nulo quando não há (ou quando ela já tem forma).
    /// </summary>
    public EntradaSemFormaNoCaixa? EntradaSemForma { get; init; }

    /// <summary>As partes do casal na entrada (titular primeiro), quando a sessão é de casal; nulo fora dele.</summary>
    public IReadOnlyList<decimal>? PartesDoCasal { get; init; }

    /// <summary>
    /// D135: a sessão JÁ FOI debitada à mão hoje, pela tela de Pacotes, do <see cref="PacoteADebitar"/>. O concluir
    /// liga esse débito ao atendimento e nada mais sai do saldo — a janela diz isso em vez de propor outro débito.
    /// </summary>
    public bool PacoteJaDebitadoAMao { get; init; }

    /// <summary>
    /// O aviso (com o nome da TITULAR particular) quando esta é a sessão do PARCEIRO e a entrada do casal ainda não nasceu
    /// (dez/2026): o casal paga UMA vez, na sessão dela, quando ela for concluída. Aqui não se cobra — cobrar o
    /// parceiro agora criaria uma entrada só dele e, depois, a do casal: duas vezes. Nulo fora desse caso.
    /// </summary>
    public string? CaixaDoCasalNaTitular { get; init; }
}

/// <summary>A entrada do horário que já está no caixa sem dizer como foi paga.</summary>
public sealed record EntradaSemFormaNoCaixa(int LancamentoId, decimal Valor);

/// <summary>Quantidade decidida para um insumo (o que a recepção confirmou na tela).</summary>
public sealed record InsumoAConsumir(int ItemId, decimal Quantidade);

/// <summary>
/// O que a recepção confirmou. Tudo é opt-in: o que ela não marcar não acontece.
/// </summary>
public sealed record DecisaoFechamento(
    int AgendamentoId,
    bool DebitarPacote = true,
    bool GerarLancamento = false,
    decimal? Valor = null,
    FormaPagamento? Forma = null,
    int? CategoriaId = null,
    IReadOnlyList<InsumoAConsumir>? Insumos = null,
    // O paciente NÃO pagou agora — a sessão fica A RECEBER, com vencimento (set/2026).
    // Vale com `GerarLancamento` ligado: o que muda é o que se grava (conta prevista com
    // dono e vencimento, em vez de entrada realizada). Sem isto a única saída de quem não
    // pagou na hora era não registrar nada, e a sessão sumia do dinheiro para sempre.
    bool FicaAReceber = false,
    DateOnly? Vencimento = null,
    string? Adquirente = null,
    string? Bandeira = null,
    int Parcelas = 1,
    DateOnly? DataPagamento = null);

/// <summary>
/// O que de fato aconteceu. Os <see cref="Avisos"/> são a parte que não pode ser
/// escondida: o atendimento pode ter sido concluído e o pacote não ter sido debitado, e
/// mostrar isso como sucesso mandaria a secretária embora achando que o saldo baixou.
/// </summary>
public sealed record ResultadoFechamento(
    Atendimento Atendimento,
    ConsumoPacote? Consumo,
    LancamentoFinanceiro? Lancamento,
    IReadOnlyList<MovimentoEstoque> Movimentos,
    IReadOnlyList<string> Avisos)
{
    /// <summary>
    /// O que o LANÇAMENTO tem a dizer — e que não é falha (parcela 62).
    ///
    /// Vem de <c>ResultadoLancamento.Avisos</c>: a NÃO CONFORMIDADE reaberta porque o
    /// paciente voltou ("cobre a guia agora, com ele na frente") e os recados das regras
    /// do convênio. O <see cref="ConcluirAsync"/> recebia esses avisos e <b>abria uma
    /// lista nova vazia</b>, então eles morriam aqui: só chegavam à tela pelo caminho do
    /// atendimento avulso, que monta a própria prévia. Pelo Finalizar da Fila — o caminho
    /// que a clínica usa todo dia — nunca chegaram.
    ///
    /// Ficam SEPARADOS de <see cref="Avisos"/> de propósito: aquele é o que FALHOU (e
    /// segura a janela aberta), este é o que ACONTECEU e a pessoa precisa saber. Somá-los
    /// faria um fechamento perfeito com uma NC reaberta aparecer como fechamento com erro,
    /// e três dias depois ninguém mais lê o aviso.
    /// </summary>
    public IReadOnlyList<string> RecadosDoLancamento { get; init; } = [];

    public bool TudoCerto => Avisos.Count == 0;

    /// <summary>Há recado do lançamento para mostrar depois de concluir.</summary>
    public bool TemRecados => RecadosDoLancamento.Count > 0;
}

/// <summary>
/// O atendimento acabou de ser REGISTRADO: ele existe, as guias existem e já estão no
/// faturamento. O que vem junto é a proposta do que ainda pode ser decidido.
///
/// Por que este record existe (parcela 65)
/// ---------------------------------------
/// Até aqui a guia só nascia quando a janela de fechamento era CONFIRMADA. Quem fechasse
/// a janela ficava com um horário na agenda, o paciente marcado como presente e
/// <b>nenhuma guia</b> — e como o encaixe tinha sido criado, a tela parecia ter
/// funcionado pela metade. No dia 12/08/2026 a mesma sessão foi lançada três vezes em 71
/// segundos por causa disso: a recepcionista não via guia nenhuma e tentava de novo.
///
/// A regra agora é uma só, e vale para as DUAS portas (avulso e Finalizar da fila):
/// <b>registrou o atendimento, a guia nasce e vai para o faturamento</b>. Pacote, insumo
/// e caixa são o passo seguinte e não podem condicionar nem desfazer a guia — que é a
/// mesma hierarquia que o <see cref="FechamentoSessaoService.ConcluirAsync"/> já aplicava
/// entre os quatro fatos, agora estendida ao momento em que cada um acontece.
/// </summary>
public sealed record RegistroAtendimento(
    Atendimento Atendimento,
    PropostaFechamento Proposta,
    IReadOnlyList<string> RecadosDoLancamento,
    bool JaExistia)
{
    /// <summary>
    /// Há algo para a recepção decidir — pacote a debitar, dinheiro a lançar ou insumo a
    /// baixar. Quando não há, abrir a janela seria pedir confirmação de uma tela vazia, e
    /// o lançamento termina em um clique.
    /// </summary>
    /// <remarks>
    /// ⚠️ O PARTICULAR sem pacote SEMPRE tem decisão (set/2026): como a sessão foi paga.
    /// Até aqui ele só entrava quando havia histórico de recebimento — o particular de
    /// primeira vez, sem pacote e sem insumo, dava <c>false</c>, a janela não abria e a
    /// sessão ficava registrada sem uma linha de dinheiro, com a tela dizendo "concluída".
    /// </remarks>
    public bool TemDecisao =>
        Proposta.TemPacote || Proposta.SugereLancamento || Proposta.Insumos.Count > 0;

    /// <summary>Quantas guias faturáveis nasceram (o Particular gera código não aplicável).</summary>
    public int GuiasGeradas =>
        Atendimento.Codigos.Count(c => c.Status != StatusCodigo.NaoAplicavel);
}

/// <summary>
/// Fecha a sessão na RECEPÇÃO: conclui o atendimento e, no mesmo ato, debita o pacote,
/// baixa o insumo e lança o dinheiro no caixa.
///
/// Este serviço existe porque cada uma dessas quatro coisas já estava construída e
/// TESTADA, e nenhuma delas era chamada: <c>PacoteService.ConsumirPorAtendimentoAsync</c>
/// e <c>EstoqueService.BaixarAsync</c> não tinham um único chamador em produção, e a
/// Recepção não conhecia o <c>FinanceiroService</c>. Na prática o balcão concluía a
/// sessão e o pacote do paciente não baixava — o saldo só ficava certo se alguém
/// lembrasse de abrir o módulo Financeiro e debitar à mão.
///
/// Ele NÃO entra no <c>AtendimentoService</c> de propósito: aquele é compartilhado com o
/// app de faturamento, que está congelado e nada tem com pacote, insumo ou caixa. Dar-lhe
/// efeito colateral novo mudaria o comportamento de um app em produção. A ponte fica
/// aqui, e quem a atravessa é a Recepção.
///
/// A proposta é confirmada, nunca automática: no balcão o valor errado gravado sozinho
/// vira um caixa que não bate, e o erro só aparece no fechamento do mês.
/// </summary>
public sealed class FechamentoSessaoService
{
    private readonly IClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly PacoteService _pacotes;
    private readonly EstoqueService _estoque;
    private readonly FinanceiroService _financeiro;
    private readonly ContasService _contas;
    private readonly PrecoParticularService? _precos;

    /// <summary>
    /// <paramref name="precos"/> é opcional pela razão de sempre (o serviço continua
    /// construível sem a tabela montada): sem ele o particular novo só não recebe preço
    /// sugerido — a pergunta continua sendo feita. <paramref name="contas"/> nasce do
    /// próprio repositório quando não vem: a conta a receber grava no mesmo contexto.
    /// </summary>
    public FechamentoSessaoService(
        IClinicaRepositorio repo,
        AgendaService agenda,
        PacoteService pacotes,
        EstoqueService estoque,
        FinanceiroService financeiro,
        PrecoParticularService? precos = null,
        ContasService? contas = null)
    {
        _repo = repo;
        _agenda = agenda;
        _pacotes = pacotes;
        _estoque = estoque;
        _financeiro = financeiro;
        _precos = precos;
        _contas = contas ?? new ContasService(repo);
    }

    /// <summary>
    /// Monta a proposta sem gravar nada. Falha de uma das partes não derruba a proposta
    /// inteira — a conclusão do atendimento é o que importa, e o resto é sugestão.
    /// </summary>
    public async Task<PropostaFechamento> PrepararAsync(
        int agendamentoId, DateOnly? hoje = null, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException($"Agendamento {agendamentoId} não encontrado.");

        // ⚠️ Agendamento JÁ REALIZADO não é mais erro aqui (parcela 65).
        //
        // A guia passou a nascer no instante em que o atendimento é registrado, e a
        // proposta de pacote/insumo/caixa é o passo SEGUINTE — então quando esta tela
        // abre, o atendimento já existe e o agendamento já está `Realizado`. Recusar
        // aqui derrubaria justamente a janela que veio depois da guia.
        //
        // O que impede a duplicidade não é esta recusa: é o <see cref="ConcluirAsync"/>,
        // que reaproveita o atendimento existente em vez de confirmar a presença de novo,
        // e o `AtendimentoJaConsumiuPacoteAsync` do PacoteService.
        var dia = hoje ?? DateOnly.FromDateTime(ag.DataHora);

        // PARTICULAR = o convênio da ficha não gera guia (parcela 60) OU o horário foi
        // marcado como particular apesar do convênio (nov/2026). É a sessão cujo dinheiro SÓ
        // entra por aqui — a de convênio entra pela conciliação da guia.
        var ehParticular = SessaoParticular.Eh(ag);

        var (pacote, jaDebitadoAMao) = await PacoteADebitarAsync(ag.PacienteId, dia, ct);
        var (valor, procedencia, forma) = await ValorSugeridoAsync(ag.PacienteId, ehParticular, ct);

        // PAGO AO MARCAR (nov/2026): o dinheiro desta sessão já está no caixa, preso ao horário.
        // Perguntar de novo no Finalizar é cobrar duas vezes — a mesma razão do pacote.
        // Dez/2026: no casal, a entrada pode estar no horário da TITULAR (o parceiro não tem entrada própria). Sem olhar lá, o "Fechar sessão" do parceiro oferecia cobrar o casal de novo.
        var jaPago = false;
        LancamentoFinanceiro? semForma = null;
        Agendamento? titularDoCasal = null;
        try
        {
            titularDoCasal = await TitularParticularDoCasalAsync(ag, ct);
            var entradas = await EntradasDaSessaoAsync(ag, titularDoCasal, ct);
            jaPago = entradas.Count > 0;
            semForma = entradas.FirstOrDefault(l => l.Status == StatusLancamento.Realizado && l.FormaPagamento is null);
        }
        catch (Exception ex) { Diagnostico.Registrar("Fechamento da sessão — pagamento na marcação não pôde ser lido", ex); }
        // Parceiro com a titular particular e o casal ainda fora do caixa: a entrada nasce na sessão DELA.
        var caixaNaTitular = !jaPago && titularDoCasal is not null;

        // A sessão já está no caixa sem forma: o valor É o dela (não o "último recebimento", que pode ser ela mesma).
        IReadOnlyList<decimal>? partes = null;
        if (semForma is not null)
        {
            (valor, procedencia) = (semForma.Valor, ProcedenciaDaEntradaSemForma);
            try
            {
                if (await CasalSeparacao.PartesDoReciboAsync(_repo, semForma, ct) is { Count: > 1 } doCasal)
                    partes = doCasal.Select(x => x.Valor).ToList();
            }
            catch (Exception ex) { Diagnostico.Registrar("Fechamento da sessão — partes do casal não puderam ser lidas", ex); }
        }

        // Sem histórico, o particular ainda pode ter PREÇO: a tabela do particular por
        // especialidade atendida, cadastrada no Gerente (set/2026). O histórico vem
        // primeiro porque é o preço COMBINADO com esta pessoa; a tabela é o de lista.
        if (valor is null && ehParticular && pacote is null)
            (valor, procedencia) = await PrecoDeTabelaAsync(ag, dia, ct);

        var insumos = Array.Empty<InsumoSugerido>();

        return new PropostaFechamento(
            AgendamentoId: ag.Id,
            PacienteId: ag.PacienteId,
            Paciente: ag.Paciente?.Nome ?? "(paciente removido)",
            Data: dia,
            PacoteADebitar: pacote,
            ValorSugerido: valor,
            ProcedenciaDoValor: procedencia,
            FormaSugerida: forma,
            // Sugere cobrar quando não há pacote para debitar (pacote é sessão comprada,
            // e cobrar de novo seria cobrar duas vezes) E o paciente paga no balcão: ou
            // porque é PARTICULAR — aí a pergunta é obrigatória, com ou sem preço —, ou
            // porque já pagou antes. Paciente de convênio sem histórico nunca cai aqui:
            // o dinheiro dele entra pela conciliação da guia, e um lançamento marcado
            // por padrão viraria receita fantasma no caixa.
            SugereLancamento: !jaPago && !caixaNaTitular && pacote is null && (ehParticular || valor is not null),
            Insumos: insumos,
            EhParticular: ehParticular)
        {
            PacoteJaDebitadoAMao = jaDebitadoAMao,
            EntradaSemForma = semForma is null ? null : new EntradaSemFormaNoCaixa(semForma.Id, semForma.Valor),
            PartesDoCasal = partes,
            CaixaDoCasalNaTitular = caixaNaTitular ? CasalPagaNaTitular(titularDoCasal!.Paciente?.Nome) : null
        };
    }

    /// <summary>Por que o parceiro do casal não é cobrado no próprio fechamento.</summary>
    public static string CasalPagaNaTitular(string? titular)
        => $"O casal paga uma vez, {(string.IsNullOrWhiteSpace(titular) ? "na sessão da titular" : $"na sessão de {titular}")}: "
           + "a entrada do casal entra no caixa quando a sessão dela for concluída.";

    /// <summary>De onde vem o valor quando a sessão já entrou no caixa sem forma.</summary>
    public const string ProcedenciaDaEntradaSemForma =
        "já está no caixa desde que a sessão foi lançada; falta só dizer como foi pago";

    /// <summary>
    /// As entradas vivas presas ao horário desta sessão e, quando o horário é o do PARCEIRO de um casal cuja
    /// titular é particular, as do horário da titular (é lá que o casal paga uma vez só).
    /// </summary>
    private async Task<IReadOnlyList<LancamentoFinanceiro>> EntradasDaSessaoAsync(
        Agendamento ag, Agendamento? titularParticular, CancellationToken ct)
    {
        var horarios = new List<Agendamento> { ag };
        if (titularParticular is not null) horarios.Add(titularParticular);

        // Só pelo HORÁRIO, de propósito: a entrada automática e o pagamento ao marcar ficam presos a ele; a que o
        // próprio fechamento lança fica só no atendimento, e repetir o fechamento a REUSA (ExecutarEtapaFechamento).
        var entradas = new List<LancamentoFinanceiro>();
        foreach (var h in horarios)
            entradas.AddRange(await _repo.EntradasDoHorarioAsync(h.Id, ct));
        return entradas.DistinctBy(l => l.Id).ToList();
    }

    /// <summary>
    /// O horário da TITULAR quando <paramref name="ag"/> é o do PARCEIRO de um casal e ela é particular (a mesma
    /// conta do <see cref="ReceitaDoParticularService"/>: o casal paga uma vez, na titular). Nulo nos outros casos.
    /// </summary>
    private async Task<Agendamento?> TitularParticularDoCasalAsync(Agendamento ag, CancellationToken ct)
    {
        if (ag.CasalId is not { } casal || ag.CasalTitular == true) return null;
        var titular = (await _repo.AgendamentosDoCasalAsync(casal, ct))
            .FirstOrDefault(a => a.Id != ag.Id && a.CasalTitular == true);
        return titular is not null && ReceitaDoParticularService.EhParticular(
                titular.Paciente ?? await _repo.ObterPacienteAsync(titular.PacienteId, ct), titular.Particular)
            ? titular : null;
    }

    /// <summary>
    /// REGISTRA o atendimento: a guia nasce aqui e vai para o faturamento na hora.
    ///
    /// Este é o ponto que a direção fixou na parcela 65: <b>atendimento que entrou no
    /// sistema já gera guia</b>, agendado ou avulso, sem depender de mais nenhum clique.
    /// Antes, o único caminho para gerar a guia era confirmar a janela de fechamento — e
    /// fechar aquela janela deixava a sessão registrada na agenda e invisível para quem
    /// fatura.
    ///
    /// A proposta de pacote/insumo/caixa é montada ANTES de confirmar a presença, porque
    /// ela descreve o que ainda pode ser decidido e a tela precisa dela para saber se vale
    /// a pena abrir (<see cref="RegistroAtendimento.TemDecisao"/>).
    ///
    /// ⚠️ É IDEMPOTENTE por agendamento. Chamar duas vezes devolve o MESMO atendimento em
    /// vez de estourar — dois cliques no Finalizar não podem virar duas guias para a mesma
    /// sessão. A duplicidade que sobra é a de agendamentos distintos para a mesma sessão, e
    /// essa se impede na porta (a tela pergunta antes de criar o segundo encaixe).
    /// </summary>
    public async Task<RegistroAtendimento> RegistrarAtendimentoAsync(
        int agendamentoId, string? operador = null, DateOnly? hoje = null,
        CancellationToken ct = default, bool concluirClinico = false, int? usuarioClinicoId = null,
        bool? houveEnfermagem = null, bool permitirEnfermagemPosterior = false)
    {
        var proposta = await PrepararAsync(agendamentoId, hoje, ct);
        if (concluirClinico)
        {
            var clinico = await _agenda.ConcluirAtendimentoClinicoAsync(agendamentoId, operador ?? "?", ct,
                usuarioClinicoId, houveEnfermagem, permitirEnfermagemPosterior);
            return new RegistroAtendimento(clinico.Atendimento, proposta, clinico.Avisos, false);
        }
        var (atendimento, recados, jaExistia) =
            await GarantirAtendimentoAsync(agendamentoId, operador, ct);

        // O particular entra no caixa NO LANÇAMENTO (nov/2026, ReceitaDoParticularService): a proposta montada antes
        // ainda oferecia "cobrar" — relida agora, ela enxerga a entrada e não pergunta de novo.
        if (proposta.SugereLancamento) proposta = await PrepararAsync(agendamentoId, hoje, ct);

        return new RegistroAtendimento(atendimento, proposta, recados, jaExistia);
    }

    /// <summary>
    /// Devolve o atendimento do agendamento, confirmando a presença se ainda não foi
    /// confirmada. É o ponto único que impede a segunda guia: presença JÁ CONFIRMADA é
    /// reaproveitada, nunca reconfirmada.
    ///
    /// ⚠️ O reaproveitamento olha o STATUS, não só o <c>AtendimentoId</c> (parcela 70):
    /// no regime "guia no agendamento", o horário marcado já tem atendimento e guias —
    /// mas a presença ainda não aconteceu. Reaproveitar por ter AtendimentoId pularia a
    /// confirmação para sempre, e o Concluir da Fila deixaria de carimbar a sessão.
    /// </summary>
    private async Task<(Atendimento Atendimento, IReadOnlyList<string> Recados, bool JaExistia)>
        GarantirAtendimentoAsync(int agendamentoId, string? operador, CancellationToken ct)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
            ?? throw new InvalidOperationException($"Agendamento {agendamentoId} não encontrado.");

        if (ag.Status == StatusAgendamento.Realizado && ag.AtendimentoId is { } id)
        {
            var existente = await _repo.ObterAtendimentoAsync(id, ct)
                ?? throw new InvalidOperationException(
                    $"O agendamento {agendamentoId} aponta para o atendimento {id}, que não existe mais.");

            return (existente, [], true);
        }

        var resultado = await _agenda.ConfirmarPresencaAsync(agendamentoId, ct, operador);
        return (resultado.Atendimento, resultado.Avisos, false);
    }

    /// <summary>
    /// Executa o fechamento. A ordem importa: o atendimento nasce primeiro porque pacote,
    /// insumo e lançamento se penduram nele.
    ///
    /// Só a conclusão do atendimento derruba a operação; as outras três são registradas
    /// como aviso quando falham. A alternativa seria desfazer o atendimento porque o
    /// estoque de uma agulha não bateu — e o atendimento aconteceu de verdade, o paciente
    /// foi embora, a guia precisa existir.
    ///
    /// Desde a parcela 65 o atendimento normalmente JÁ EXISTE quando este método é
    /// chamado (a guia nasce no registro, não aqui). O <see cref="GarantirAtendimentoAsync"/>
    /// reaproveita o que existe e mantém o método funcionando também para quem o chama
    /// direto, sem ter passado pelo registro.
    /// </summary>
    public async Task<ResultadoFechamento> ConcluirAsync(
        DecisaoFechamento decisao, string? operador = null, CancellationToken ct = default)
    {
        var (atendimento, recadosDoLancamento, _) =
            await GarantirAtendimentoAsync(decisao.AgendamentoId, operador, ct);

        var avisos = new List<string>();
        ConsumoPacote? consumo = null;
        LancamentoFinanceiro? lancamento = null;
        var movimentos = new List<MovimentoEstoque>();

        if (decisao.DebitarPacote)
        {
            try
            {
                var consumoId = await _repo.ExecutarEtapaFechamentoAsync(atendimento.Id, "pacote", "consumir",
                    async () => (await _pacotes.ConsumirPorAtendimentoAsync(
                        atendimento.PacienteId, atendimento.Id, atendimento.Data,
                        decisao.AgendamentoId, operador, ct))?.Id ?? 0, ct);
                consumo = consumoId == 0 ? null : await _repo.ObterConsumoPacoteAsync(consumoId, ct);
            }
            catch (Exception ex)
            {
                Diagnostico.Registrar("Fechamento da sessão — pacote não pôde ser debitado", ex);
                avisos.Add($"O pacote NÃO foi debitado: {ex.Message}");
            }
        }

        foreach (var insumo in (decisao.Insumos ?? []).GroupBy(i => i.ItemId)
                     .Select(g => new InsumoAConsumir(g.Key, g.Sum(i => i.Quantidade))))
        {
            if (insumo.Quantidade <= 0) continue;

            try
            {
                var movimentoId = await _repo.ExecutarEtapaFechamentoAsync(atendimento.Id,
                    $"insumo:{insumo.ItemId}", JsonSerializer.Serialize(new { insumo.ItemId, Quantidade = insumo.Quantidade.ToString("G29", CultureInfo.InvariantCulture) }), async () =>
                        (await _estoque.BaixarAsync(insumo.ItemId, insumo.Quantidade, atendimento.Id,
                            atendimento.PacienteId, atendimento.Data, observacao: "Consumo da sessão",
                            operador: operador, ct: ct)).Id, ct);
                movimentos.Add((await _repo.MovimentosDoAtendimentoAsync(atendimento.Id, ct))
                    .Single(m => m.Id == movimentoId));
            }
            catch (Exception ex)
            {
                Diagnostico.Registrar("Fechamento da sessão — insumo não pôde ser baixado", ex);
                avisos.Add($"O insumo do item {insumo.ItemId} NÃO baixou do estoque: {ex.Message}");
            }
        }

        if (decisao.GerarLancamento)
        {
            // D80: a falha ao gravar a FORMA de uma entrada que já está no caixa não é "o dinheiro não entrou".
            var entradaJaNoCaixa = false;
            try
            {
                if (decisao.Valor is not { } valor || valor <= 0)
                    throw new InvalidOperationException(
                        "Sem valor não há o que lançar no caixa.");

                // A sessão particular já entrou no caixa ao ser lançada (nov/2026): uma segunda entrada seria cobrar duas vezes.
                var ag = await _repo.ObterAgendamentoAsync(decisao.AgendamentoId, ct)
                    ?? throw new InvalidOperationException($"Agendamento {decisao.AgendamentoId} não encontrado.");
                var titularDoCasal = await TitularParticularDoCasalAsync(ag, ct);
                var jaNoCaixa = await EntradasDaSessaoAsync(ag, titularDoCasal, ct);
                if (jaNoCaixa.FirstOrDefault(l => l.Status == StatusLancamento.Realizado && l.FormaPagamento is null) is { } semForma)
                {
                    entradaJaNoCaixa = true;
                    // Dez/2026 (bateria leiga da homologação): a pergunta "como foi pago?" agora GRAVA, na MESMA
                    // entrada — nunca uma segunda. O valor e o "a receber" não mudam por aqui: a entrada já é recebida.
                    if (decisao.FicaAReceber)
                        throw new InvalidOperationException(
                            "Esta sessão já entrou no caixa como recebida. Para virar conta a receber, ajuste o lançamento no Financeiro.");
                    if (valor != semForma.Valor)
                        throw new InvalidOperationException(
                            $"Esta sessão já entrou no caixa com {semForma.Valor.ToString("C2", PtBr)}. Para mudar o valor, ajuste o lançamento no Financeiro.");
                    if (decisao.Forma is not { } formaInformada || formaInformada == FormaPagamento.Convenio)
                        throw new InvalidOperationException("Informe como o paciente pagou a sessão.");
                    lancamento = await _financeiro.InformarFormaAsync(semForma.Id, formaInformada,
                        decisao.DataPagamento ?? semForma.DataPagamento ?? atendimento.Data,
                        decisao.Adquirente, decisao.Bandeira, decisao.Parcelas, decisao.CategoriaId, operador, ct);
                    return Resultado();
                }
                if (jaNoCaixa.Count > 0)
                    throw new InvalidOperationException(
                        "Esta sessão já entrou no caixa quando foi lançada. Para mudar o valor ou a forma, ajuste o lançamento no Financeiro.");
                // Parceiro do casal com a titular particular (dez/2026): a entrada do casal nasce quando a sessão DELA
                // for concluída. Lançar aqui seria uma entrada só dele e, depois, a do casal — cobrar duas vezes.
                if (titularDoCasal is not null)
                    throw new InvalidOperationException(CasalPagaNaTitular(titularDoCasal.Paciente?.Nome));

                var descricao = FinanceiroService.DescricaoDaSessao(
                    atendimento.Data,
                    CatalogoModalidades.Nome(atendimento.ModalidadeCodigo, atendimento.Modalidade),
                    atendimento.Paciente?.Nome ?? "(paciente removido)", TimeOnly.FromDateTime(ag.DataHora));

                var pedidoBase = new
                {
                    Valor = decisao.Valor?.ToString("G29", CultureInfo.InvariantCulture),
                    Forma = decisao.FicaAReceber ? null : decisao.Forma, decisao.CategoriaId,
                    decisao.FicaAReceber, Vencimento = decisao.FicaAReceber ? decisao.Vencimento : null
                };
                // Mantém a chave dos fechamentos antigos quando nenhum dado novo foi informado.
                var pedido = JsonSerializer.Serialize(pedidoBase);
                if (!decisao.FicaAReceber && (decisao.Adquirente is not null || decisao.Bandeira is not null
                    || decisao.Parcelas != 1 || decisao.DataPagamento is not null))
                    pedido = JsonSerializer.Serialize(new { Base = pedidoBase, decisao.Adquirente,
                        decisao.Bandeira, decisao.Parcelas, decisao.DataPagamento });
                var lancamentoId = await _repo.ExecutarEtapaFechamentoAsync(atendimento.Id, "caixa", pedido, async () =>
                {
                    if (decisao.FicaAReceber)
                    {
                        // Não pagou agora: conta a receber COM DONO e COM VENCIMENTO, ligada à
                        // sessão. É o que faz a inadimplência enxergá-la quando vencer, o balcão
                        // ser avisado na próxima visita e a sessão sair da conciliação do
                        // particular — "a receber" resolve tanto quanto "pago".
                        if (decisao.Vencimento is not { } vencimento)
                            throw new InvalidOperationException(
                                "Diga quando a sessão será paga — sem vencimento a cobrança não tem dia.");
                        if (vencimento < atendimento.Data)
                            throw new InvalidOperationException(
                                "O vencimento não pode ser anterior à sessão.");

                        return (await _contas.LancarContaAsync(
                            TipoLancamento.Entrada,
                            descricao,
                            valor,
                            vencimento,
                            competencia: atendimento.Data,
                            categoriaId: decisao.CategoriaId,
                            operador: operador,
                            pacienteId: atendimento.PacienteId,
                            atendimentoId: atendimento.Id,
                            ct: ct)).Id;
                    }
                    else
                    {
                        if (decisao.Forma is null || decisao.Forma == FormaPagamento.Convenio)
                            throw new InvalidOperationException("Informe como o paciente pagou a sessão.");
                        var diaPagamento = decisao.DataPagamento ?? atendimento.Data;
                        if (diaPagamento > DateOnly.FromDateTime(DateTime.Today))
                            throw new InvalidOperationException("Pagamento futuro deve ficar a receber.");
                        var deducoes = await new TaxaService(_repo).CalcularPagamentoPacienteAsync(valor, diaPagamento,
                            decisao.Forma.Value, decisao.Adquirente, decisao.Bandeira, decisao.Parcelas, ct);
                        return (await _financeiro.LancarAsync(
                            atendimento.Data,
                            TipoLancamento.Entrada,
                            descricao,
                            valor,
                            formaPagamento: decisao.Forma,
                            categoriaId: decisao.CategoriaId,
                            pacienteId: atendimento.PacienteId,
                            atendimentoId: atendimento.Id,
                            operador: operador,
                            dataPagamento: diaPagamento,
                            deducoes: deducoes,
                            adquirente: decisao.Adquirente,
                            bandeira: decisao.Bandeira,
                            modalidadeCartao: TaxaService.ModalidadeDe(decisao.Forma, decisao.Parcelas),
                            parcelas: TaxaService.ModalidadeDe(decisao.Forma) is null ? null : decisao.Parcelas,
                            ct: ct)).Id;
                    }
                }, ct);
                lancamento = await _repo.ObterLancamentoAsync(lancamentoId, ct);
            }
            catch (Exception ex)
            {
                Diagnostico.Registrar("Fechamento da sessão — lançamento não pôde ser gravado", ex);
                avisos.Add(entradaJaNoCaixa
                    ? $"{AvisoDaFormaNaoGravada} {ex.Message}"
                    : decisao.FicaAReceber
                    ? $"A conta a receber NÃO foi registrada: {ex.Message}"
                    : $"O dinheiro NÃO entrou no caixa: {ex.Message}");
            }
        }

        // Os avisos do LANÇAMENTO viajam junto (parcela 62) — inclusive a NC reaberta
        // pelo retorno do paciente, que é o recado que a secretária tem de ver enquanto
        // ele ainda está no balcão.
        return Resultado();

        ResultadoFechamento Resultado() => new(atendimento, consumo, lancamento, movimentos, avisos)
        {
            RecadosDoLancamento = recadosDoLancamento
        };
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>D80: o dinheiro já está no caixa; o que não gravou foi a forma. Lançar de novo seria cobrar duas vezes.</summary>
    public const string AvisoDaFormaNaoGravada =
        "O dinheiro desta sessão já está no caixa; a forma de pagamento não foi gravada:";

    /// <summary>
    /// Qual pacote seria debitado — a MESMA escolha do
    /// <see cref="PacoteService.ConsumirPorAtendimentoAsync"/>, para a tela não prometer um pacote e o serviço
    /// debitar outro. D135: com sessão debitada à mão no dia, é o pacote desse débito (o concluir só o liga ao
    /// atendimento); sem ele, o que vence primeiro.
    /// </summary>
    private async Task<(SaldoPacote? Pacote, bool JaDebitadoAMao)> PacoteADebitarAsync(
        int pacienteId, DateOnly dia, CancellationToken ct)
    {
        try
        {
            // A escolha e a leitura moram no PacoteService (set/2026): a regra estava
            // copiada aqui, e a cópia ainda lia os pacotes DUAS vezes.
            return await _pacotes.DoFechamentoAsync(pacienteId, dia, ct);
        }
        catch (Exception ex)
        {
            Diagnostico.Registrar("Fechamento da sessão — pacotes do paciente não puderam ser lidos", ex);
            return (null, false);
        }
    }

    /// <summary>
    /// Valor sugerido: o da última entrada realizada do paciente, com a data de onde
    /// saiu. Sem histórico, o campo vai vazio e a recepção digita — inventar um preço
    /// seria pior do que perguntar.
    /// </summary>
    private async Task<(decimal?, string?, FormaPagamento?)> ValorSugeridoAsync(
        int pacienteId, bool ehParticular, CancellationToken ct)
    {
        try
        {
            var ultimo = await _repo.UltimoRecebimentoDoPacienteAsync(pacienteId, ct);
            // Nov/2026: o particular POR ESCOLHA entra no caixa sozinho (ReceitaDoParticularService). Esse dinheiro é da
            // sessão particular — numa sessão PELO PLANO da mesma paciente ele não é "já pagou antes": viraria um
            // "Cobrar R$ X" pré-marcado no convênio, a receita fantasma que o SugereLancamento existe para evitar.
            if (!ehParticular && ultimo?.AtendimentoId is { } deOnde
                && await _repo.ObterAtendimentoAsync(deOnde, ct) is { Particular: true })
                return (null, null, null);
            return ultimo is null
                ? (null, null, null)
                : (ultimo.Valor, $"igual à sessão de {ultimo.Data:dd/MM/yyyy}", ultimo.FormaPagamento);
        }
        catch (Exception ex)
        {
            Diagnostico.Registrar("Fechamento da sessão — valor sugerido não pôde ser lido", ex);
            return (null, null, null);
        }
    }

    /// <summary>
    /// O preço de LISTA do particular, quando a direção o cadastrou (Gerente → Tabela de
    /// preço → Particular): por MODALIDADE e, quando a sessão é consulta, pela
    /// ESPECIALIDADE. Os dois estão no horário, então a proposta não precisa esperar o
    /// atendimento existir. Sem tabela, nulo — e a tela pede o valor em vez de inventar um.
    /// </summary>
    private async Task<(decimal?, string?)> PrecoDeTabelaAsync(
        Agendamento ag, DateOnly dia, CancellationToken ct)
    {
        if (_precos is null) return (null, null);

        try
        {
            var proposto = await _precos.ProporAsync(
                ag.ModalidadeCodigo, ag.ModalidadePrevista,
                ag.EspecialidadeConsultaCodigo ?? ag.EspecialidadeConsulta?.ToString(),
                // O preço de QUEM ATENDE ganha do geral (nov/2026): o horário sabe quem é.
                dia, ct, ag.ProfissionalId);

            return proposto.Houve ? (proposto.Valor, proposto.Procedencia) : (null, null);
        }
        catch (Exception ex)
        {
            Diagnostico.Registrar("Fechamento da sessão — tabela de preço do particular não pôde ser lida", ex);
            return (null, null);
        }
    }

}
