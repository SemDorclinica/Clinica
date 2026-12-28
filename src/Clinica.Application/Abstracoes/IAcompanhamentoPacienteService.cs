using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Abstracoes;

public sealed record OpcaoAcompanhamento(int Id, string Nome);
public sealed record ConfiguracaoAcompanhamento(int ProfissionalBsvId, int ResponsavelPadraoId,
    IReadOnlyList<OpcaoAcompanhamento> Profissionais, IReadOnlyList<OpcaoAcompanhamento> Responsaveis,
    IReadOnlyList<OpcaoAcompanhamento> Motivos);
public sealed record EstadoIndicacaoBsv(bool PodeIndicar, bool Indicado);
// ResponsavelId permanece no contrato por compatibilidade; a gravação usa o usuário da sessão validada.
public sealed record AtualizarAcompanhamento(Guid Idempotencia, Guid Versao, int ResponsavelId,
    DateOnly? ProximoContato, EtapaAcompanhamento Etapa, CanalContato? Canal, string Observacao,
    bool Encerrar = false, int? MotivoId = null);
public sealed record LinhaAcompanhamento(int Id, int PacienteId, string Paciente, string? Telefone,
    string Convenio, TipoAcompanhamento Tipo, ModalidadeAtendimento Modalidade, string Profissional,
    int? ProfissionalId, int? ResponsavelId, string Responsavel, DateTime ReferenciaEm, int Dias,
    string Situacao, bool Pendente, bool Atrasado, DateOnly ProximoContato, EtapaAcompanhamento Etapa,
    int Tentativas, DateTime? UltimoContato, string? UltimoResultado, bool Consentimento,
    bool PacoteComSaldo, DateTime? AgendadoPara, bool Cancelou, bool Faltou, Guid Versao,
    string? MotivoEncerramento, string? Motivo, int TotalSessoes = 0, DateOnly? VoltouEm = null)
{
    /// <summary>
    /// Sessões realizadas a partir das quais o paciente era de TRATAMENTO, e não de uma
    /// visita. Veio da antiga tela "Quem parou de vir" (out/2026), que saiu por responder a
    /// mesma pergunta do acompanhamento: o paciente de tratamento longo que some é a ligação que
    /// mais vale.
    /// </summary>
    public const int SessoesDeTratamentoLongo = 5;

    public bool TratamentoLongo => TotalSessoes >= SessoesDeTratamentoLongo;

    public string ModalidadeTexto => Tipo == TipoAcompanhamento.NovoBsv ? "BSV / BSV + acupuntura" : RotulosEnum.De(Modalidade);
}

public interface IAcompanhamentoPacienteService
{
    /// <summary>
    /// Quantos casos VOLTARAM entre <paramref name="inicio"/> e <paramref name="fim"/> (inclusive) — a meta
    /// "Voltaram (retenção)". A mesma regra do <see cref="LinhaAcompanhamento.VoltouEm"/> da fila. Só um número,
    /// sem paciente nenhum: é a apuração da meta, e a tela de Metas já exige o acesso dela.
    /// </summary>
    Task<int> VoltaramNoPeriodoAsync(DateOnly inicio, DateOnly fim, CancellationToken ct = default);

    Task<EstadoIndicacaoBsv> EstadoBsvAsync(int usuarioId, int agendamentoId, CancellationToken ct = default);
    Task IndicarBsvAsync(int usuarioId, int agendamentoId, CancellationToken ct = default);
    Task<ConfiguracaoAcompanhamento> ConfiguracaoAsync(int usuarioId, CancellationToken ct = default);
    /// <summary>
    /// Quem indica BSV no Consultório, o responsável padrão e os motivos de encerramento. A configuração segue
    /// VALENDO (o "Indicar BSV" e o "Como foi?" a leem); a tela que a editava, a Fila 360, saiu em dez/2026.
    /// </summary>
    Task ConfigurarAsync(int usuarioId, int profissionalId, int responsavelId, CancellationToken ct = default);
    Task AdicionarMotivoAsync(int usuarioId, string nome, CancellationToken ct = default);
    Task<IReadOnlyList<LinhaAcompanhamento>> ListarAsync(int usuarioId, CancellationToken ct = default);
    Task<int> GerarRecallAsync(int usuarioId, int dias, ModalidadeAtendimento? modalidade = null, CancellationToken ct = default);
    Task<IReadOnlyList<ContatoAcompanhamento>> HistoricoAsync(int usuarioId, int id, CancellationToken ct = default);
    Task AtualizarAsync(int usuarioId, int id, AtualizarAcompanhamento pedido, CancellationToken ct = default);
    Task ValidarContatoAsync(int usuarioId, int id, CancellationToken ct = default);
}
