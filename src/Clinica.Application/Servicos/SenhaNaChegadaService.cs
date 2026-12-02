using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>O que aconteceu com a senha informada na chegada.</summary>
public enum DesfechoSenhaNaChegada
{
    /// <summary>A guia já existia (guia na marcação): a baixa foi dada agora.</summary>
    Baixada,

    /// <summary>A guia ainda não nasceu: a senha ficou no horário e vira baixa quando ela nascer.</summary>
    Guardada,

    /// <summary>Senha em branco: o que estava guardado foi retirado.</summary>
    Retirada
}

/// <summary>O uso da senha guardada quando a guia nasceu: quantas guias receberam a baixa e quantas a recusaram.</summary>
public sealed record AplicacaoSenhaNaChegada(int Baixadas, int Recusadas)
{
    /// <summary>A frase para os avisos do lançamento (nulo = não havia guia que pedisse senha).</summary>
    public string? Aviso => (Baixadas, Recusadas) switch
    {
        (0, 0) => null,
        (> 0, 0) => $"A senha informada na chegada deu baixa em {Baixadas} guia(s).",
        _ => $"A senha informada na chegada não entrou em {Recusadas} guia(s): o motivo está na observação da pendência."
    };
}

public sealed record ResultadoSenhaNaChegada(DesfechoSenhaNaChegada Desfecho, int GuiasBaixadas, string Frase);

/// <summary>
/// A SENHA OPCIONAL NA CHEGADA (dez/2026, "Guias sem senha"). O paciente que traz a senha no balcão
/// não deveria virar uma linha em Pendências para alguém copiar depois. Decisão do dono: a guia nasce
/// no "Chegou" (com a guia na marcação) ou quando o atendimento é concluído — nunca da evolução
/// sozinha. Então a senha tem dois caminhos:
///
/// - a guia JÁ existe → baixa agora, pelo caminho único (<see cref="FaturamentoService.DarBaixaAsync"/>,
///   com a crítica de formato e a trilha dele);
/// - a guia ainda NÃO existe → a senha fica no horário (<see cref="Agendamento.SenhaNaChegada"/>) e
///   <see cref="AplicarAsync"/> a usa no MESMO lugar onde a guia nasce (<c>AgendaService.ConfirmarNucleoAsync</c>,
///   por onde passam Fila, Consultório, Novo atendimento e a conclusão automática).
///
/// Quem recebe a senha: as guias do 1º código em aberto do atendimento (o "faturado no ato" da Unimed
/// também espera a baixa com o número). A eletro e a acupuntura da mesma sessão levam o mesmo número;
/// o 2º código (+24h) não — ele tem a senha dele.
/// </summary>
public sealed class SenhaNaChegadaService
{
    private readonly IClinicaRepositorio _repo;
    private readonly FaturamentoService _faturamento;

    public SenhaNaChegadaService(IClinicaRepositorio repo, FaturamentoService faturamento)
    {
        _repo = repo;
        _faturamento = faturamento;
    }

    /// <summary>A recusa que a tela mostra quando o horário não aceita senha (nulo = aceita).</summary>
    public static string? Impedimento(Agendamento ag) => ag switch
    {
        { Particular: true } => "Horário particular não tem guia de convênio.",
        { Status: StatusAgendamento.Cancelado or StatusAgendamento.Faltou } => "O horário foi cancelado ou marcado como falta: não há guia para a senha.",
        _ => null
    };

    /// <summary>As guias do atendimento que recebem a senha da chegada.</summary>
    public static IReadOnlyList<CodigoFaturamento> GuiasQueRecebem(Atendimento a)
        => a.Codigos
            .Where(c => c.Status == StatusCodigo.Aberto && c.Ordem == OrdemCodigo.Primeiro)
            .OrderBy(c => c.Id)
            .ToList();

    /// <summary>
    /// Informa (ou retira, em branco) a senha do horário. Recusa o formato errado ANTES de guardar,
    /// com o paciente ainda no balcão — a mesma crítica da baixa, pelo formato do convênio da ficha.
    /// </summary>
    /// <param name="baixarAgora">
    /// Quem informa pode dar baixa (<c>BaixarGuia</c>)? Sem isso, a guia que já existe também espera: a
    /// senha fica no horário e a baixa sai na conclusão, pelo mesmo caminho.
    /// </param>
    public async Task<ResultadoSenhaNaChegada> InformarAsync(
        int agendamentoId, string? senha, string operador, bool baixarAgora = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador))
            throw new InvalidOperationException("Informar a senha leva quem informou: faça login antes.");
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct)
                 ?? throw new InvalidOperationException("Este horário não existe mais.");
        if (Impedimento(ag) is { } impedimento)
            throw new InvalidOperationException(impedimento);

        var limpa = senha?.Trim();
        if (string.IsNullOrEmpty(limpa))
        {
            if (ag.SenhaNaChegada is null)
                return new(DesfechoSenhaNaChegada.Retirada, 0, "Nenhuma senha guardada neste horário.");
            ag.SenhaNaChegada = null;
            ag.SenhaNaChegadaPor = null;
            ag.SenhaNaChegadaEm = null;
            await AuditarAsync(ag, operador, "SenhaNaChegadaRetirada", "Senha da chegada retirada do horário", ct);
            await _repo.SalvarAsync(ct);
            return new(DesfechoSenhaNaChegada.Retirada, 0, "Senha retirada do horário.");
        }
        if (limpa.Length > 60)
            throw new InvalidOperationException("A senha tem até 60 caracteres.");

        var paciente = await _repo.ObterPacienteAsync(ag.PacienteId, ct);
        // O MESMO formato da baixa (FaturamentoService.FormatoDaGuia): código da ficha, ou a família.
        var formato = paciente is null ? FormatoNumeroGuia.SemValidacao
            : CatalogoConvenios.FormatoDoNumeroDaGuia(paciente.ConvenioCodigo ?? paciente.Convenio.ToString());
        if (RegraNumeroGuia.Criticar(limpa, formato) is { } critica)
            throw new InvalidOperationException(critica);

        if (baixarAgora && ag.AtendimentoId is { } atendimentoId
            && await _repo.ObterAtendimentoAsync(atendimentoId, ct) is { } atendimento
            && GuiasQueRecebem(atendimento) is { Count: > 0 } guias)
        {
            foreach (var g in guias)
                await _faturamento.DarBaixaAsync(g.Id, DateOnly.FromDateTime(DateTime.Today), limpa, operador,
                    "senha informada na chegada", ct);
            // A baixa tirou o motivo de guardar: o que havia guardado sai.
            if (ag.SenhaNaChegada is not null)
            {
                ag.SenhaNaChegada = null;
                ag.SenhaNaChegadaPor = null;
                ag.SenhaNaChegadaEm = null;
                await _repo.SalvarAsync(ct);
            }
            return new(DesfechoSenhaNaChegada.Baixada, guias.Count,
                guias.Count == 1 ? "Baixa dada na guia com esta senha." : $"Baixa dada em {guias.Count} guias com esta senha.");
        }

        ag.SenhaNaChegada = limpa;
        ag.SenhaNaChegadaPor = operador.Trim();
        ag.SenhaNaChegadaEm = DateTime.Now;
        await AuditarAsync(ag, operador, "SenhaNaChegadaGuardada",
            $"Senha {limpa} guardada no horário de {ag.DataHora:dd/MM/yyyy HH:mm}: vira baixa quando a guia nascer", ct);
        await _repo.SalvarAsync(ct);
        return new(DesfechoSenhaNaChegada.Guardada, 0,
            "Senha guardada. A baixa é dada sozinha quando o atendimento for concluído.");
    }

    /// <summary>
    /// Usa a senha guardada no horário, DEPOIS que o atendimento dele foi gravado. Nunca derruba quem
    /// chamou: a guia já existe e a sessão já está salva. Recusa (formato, a mesma senha em outra sessão
    /// do dia) deixa a senha no horário e escreve o motivo na observação da pendência — é ali, no painel,
    /// que alguém a vê. Atendimento sem 1º código em aberto (particular, já baixado) também tira
    /// a senha do horário: ela não tem onde entrar, e a trilha da chegada guarda o número.
    /// </summary>
    public async Task<AplicacaoSenhaNaChegada> AplicarAsync(int agendamentoId, string? operador, CancellationToken ct = default)
    {
        var ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct);
        if (ag?.SenhaNaChegada is not { Length: > 0 } senha || ag.AtendimentoId is not { } atendimentoId) return new(0, 0);
        var atendimento = await _repo.ObterAtendimentoAsync(atendimentoId, ct);
        if (atendimento is null) return new(0, 0);
        var quem = string.IsNullOrWhiteSpace(operador) ? ag.SenhaNaChegadaPor ?? "?" : operador.Trim();

        var feitas = 0;
        var guias = GuiasQueRecebem(atendimento);
        foreach (var g in guias)
        {
            try
            {
                await _faturamento.DarBaixaAsync(g.Id, DateOnly.FromDateTime(DateTime.Today), senha, quem,
                    "senha informada na chegada", ct);
                feitas++;
            }
            catch (InvalidOperationException ex)
            {
                Diagnostico.Registrar($"Senha da chegada — guia do código {g.Id} recusou a baixa", ex);
                await _faturamento.RegistrarObservacaoPendenciaAsync(g.Id,
                    Cortar($"Senha da chegada {senha} não entrou: {ex.Message}"), quem, ct);
            }
        }
        if (feitas > 0 || guias.Count == 0)
        {
            // A senha virou baixa (ou não tinha onde entrar): sai do horário. A trilha guarda o número.
            ag = await _repo.ObterAgendamentoAsync(agendamentoId, ct);
            if (ag is not null)
            {
                ag.SenhaNaChegada = null;
                ag.SenhaNaChegadaPor = null;
                ag.SenhaNaChegadaEm = null;
                await _repo.SalvarAsync(ct);
            }
        }
        return new(feitas, guias.Count - feitas);
    }

    private static string Cortar(string s) => s.Length <= 500 ? s : s[..500];

    private Task AuditarAsync(Agendamento ag, string operador, string acao, string detalhe, CancellationToken ct)
        => _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = operador.Trim(),
            Acao = acao,
            Detalhe = detalhe,
            PacienteId = ag.PacienteId
        }, ct);
}
