using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

// Previsão pela agenda (Centro de comando do Gerente, dez/2026). Regras em
// docs da squad: gerente-1312/previsao-agenda.md. Tudo aqui é LEITURA: os registros de entrada
// são uma fotografia que o chamador monta (agenda, atendimentos, tabelas, entradas e pacotes) e o
// cálculo não grava, não cria guia e não consulta operadora.

/// <summary>Quem paga a sessão, como a agenda ou o atendimento registra.</summary>
public enum TipoPagador
{
    Particular,
    Convenio,
    /// <summary>"A definir" sem escolha explícita: fica em revisão, nunca vira particular.</summary>
    ADefinir
}

/// <summary>
/// Pagador informado. <see cref="CodigoPlano"/> é o código da variante do plano na tabela de
/// convênio; <see cref="NomePlano"/> é o rótulo do convênio personalizado (ex.: "SulAmérica").
/// </summary>
public sealed record PagadorInformado(
    TipoPagador Tipo,
    Convenio? Familia = null,
    string? CodigoPlano = null,
    string? NomePlano = null)
{
    public static PagadorInformado Particular { get; } = new(TipoPagador.Particular);
    public static PagadorInformado ADefinir { get; } = new(TipoPagador.ADefinir);
}

/// <summary>Um horário da agenda (uma ocorrência; série conta por ocorrência).</summary>
public sealed record HorarioDaAgenda(
    int Id,
    int PacienteId,
    DateTime DataHora,
    StatusAgendamento Status,
    ModalidadeAtendimento Modalidade,
    PagadorInformado Pagador,
    Especialidade? Especialidade = null,
    bool ColetaPreventivo = false,
    int? ProfissionalId = null,
    int? AtendimentoId = null,
    int? AtendimentoSubstitutoId = null,
    bool Encaixe = false,
    string? CasalId = null,
    bool? CasalTitular = null,
    /// <summary>Posse do aplicativo lida na ficha. Nulo = desconhecido (nunca "sem aplicativo").</summary>
    bool? PossuiApp = null,
    /// <summary>
    /// Quando um fluxo cancela e cria OUTRO horário para a remarcação: o horário novo. O
    /// cancelado não conta como perda se o destino estiver ativo.
    /// </summary>
    int? RemarcadoParaId = null,
    /// <summary>Código da modalidade no catálogo (variante); nulo = a família.</summary>
    string? ModalidadeCodigo = null,
    /// <summary>Código da especialidade no catálogo; nulo = não declarada.</summary>
    string? EspecialidadeCodigo = null);

/// <summary>Um atendimento (a sessão). Conta como produção uma vez por Id.</summary>
public sealed record SessaoDoAtendimento(
    int Id,
    int PacienteId,
    DateOnly Data,
    ModalidadeAtendimento Modalidade,
    PagadorInformado Pagador,
    DateTime? RealizadoEm,
    DateTime? EstornadoEm = null,
    Especialidade? Especialidade = null,
    bool ColetaPreventivo = false,
    int? ProfissionalId = null,
    bool? PossuiApp = null,
    string? CasalId = null,
    bool? CasalTitular = null,
    string? ModalidadeCodigo = null,
    string? EspecialidadeCodigo = null)
{
    public bool Viva => RealizadoEm is not null && EstornadoEm is null;
}

public enum SituacaoEntrada { Prevista, Realizada, Cancelada }

/// <summary>Lançamento de entrada ligado à sessão (direto) ou ao horário (adiantamento).</summary>
public sealed record EntradaFinanceira(
    int Id,
    decimal Valor,
    SituacaoEntrada Situacao,
    int? AtendimentoId = null,
    int? AgendamentoId = null,
    /// <summary>Entrada criada sozinha pelo sistema sem forma de pagamento (cobre no livro, não prova depósito).</summary>
    bool SemFormaDePagamento = false);

/// <summary>Pacote comprado. <see cref="SaldoAtual"/> nulo = uso ilimitado.</summary>
public sealed record PacoteDoPaciente(
    int Id,
    int PacienteId,
    DateOnly CompradoEm,
    DateOnly? ValidoAte,
    int? SaldoAtual,
    bool Cancelado = false);

/// <summary>Consumo de pacote ligado a uma sessão.</summary>
public sealed record ConsumoDePacote(int AtendimentoId, int PacoteId, bool Vivo = true);

/// <summary>
/// Linha da tabela particular. Campo nulo = vale para todos. Quando a linha vem da tabela da
/// clínica, ela traz os CÓDIGOS (<see cref="ModalidadeCodigo"/>, <see cref="EspecialidadeCodigo"/>)
/// e o casamento é o do <c>PrecoParticularService</c>: código exato vale 2, código da família vale 1,
/// especialidade declarada só serve se for igual.
/// </summary>
public sealed record PrecoParticularVigente(
    int Id,
    decimal Valor,
    DateOnly VigenteDe,
    DateOnly? VigenteAte = null,
    ModalidadeAtendimento? Modalidade = null,
    Especialidade? Especialidade = null,
    int? ProfissionalId = null,
    bool Ativo = true,
    string? ModalidadeCodigo = null,
    string? EspecialidadeCodigo = null);

/// <summary>Linha da tabela de convênio: código do plano, tipo do serviço e especialidade.</summary>
public sealed record PrecoConvenioVigente(
    int Id,
    string CodigoPlano,
    TipoCodigo Tipo,
    decimal Valor,
    DateOnly VigenteDe,
    DateOnly? VigenteAte = null,
    Especialidade? Especialidade = null,
    bool Ativo = true);

/// <summary>O que o BSV com acupuntura gera num plano personalizado.</summary>
public enum ComposicaoBsvComAcupuntura { Ambos, SoAcupuntura, SoBsv }

/// <summary>
/// Configuração do plano personalizado (ex.: SulAmérica). Sem ela, o plano fica em revisão:
/// a configuração de outra operadora nunca é copiada.
/// </summary>
public sealed record RegraDoPlanoPersonalizado(
    string CodigoPlano,
    bool CobreAcupuntura = true,
    bool EletroGeraSegundo = false,
    bool EletroDependeDeAplicativo = false,
    ComposicaoBsvComAcupuntura BsvComAcupuntura = ComposicaoBsvComAcupuntura.Ambos,
    bool CobreBsv = true,
    /// <summary>No BSV com acupuntura, a acupuntura (2º código) só sai para quem tem o aplicativo.</summary>
    bool AcupunturaDoBsvDependeDeAplicativo = false);

/// <summary>A fotografia lida para o cálculo. Uma leitura consistente por vez.</summary>
public sealed record LeituraDaAgenda(
    IReadOnlyList<HorarioDaAgenda> Horarios,
    IReadOnlyList<SessaoDoAtendimento> Sessoes,
    IReadOnlyList<PrecoParticularVigente> PrecosParticular,
    IReadOnlyList<PrecoConvenioVigente> PrecosConvenio,
    IReadOnlyList<EntradaFinanceira>? Entradas = null,
    IReadOnlyList<PacoteDoPaciente>? Pacotes = null,
    IReadOnlyList<ConsumoDePacote>? Consumos = null,
    IReadOnlyList<RegraDoPlanoPersonalizado>? PlanosPersonalizados = null,
    /// <summary>A leitura do Financeiro falhou: mantém o bruto e deixa o saldo desconhecido.</summary>
    bool FinanceiroIndisponivel = false);

// ───────────────────────────── Saída ─────────────────────────────

/// <summary>Nível de confiança do valor de uma sessão.</summary>
public enum Confianca
{
    /// <summary>Pagador, componentes e preços válidos, sem conflito.</summary>
    Completa,
    /// <summary>Parte dos componentes tem preço: subtotal identificado + pendências.</summary>
    Parcial,
    /// <summary>Nenhum componente com preço: "pendência de valorização" (nunca zero).</summary>
    Pendente
}

/// <summary>Um componente da sessão e o seu preço (nulo = pendência, com o motivo).</summary>
public sealed record ComponenteValorizado(string Componente, TipoCodigo? Tipo, decimal? Valor, string? Pendencia);

/// <summary>O valor de uma sessão no dia do serviço.</summary>
public sealed record ValorDaSessao(
    IReadOnlyList<ComponenteValorizado> Componentes,
    int? PacoteId = null)
{
    public bool CobertoPorPacote => PacoteId is not null;
    public decimal SubtotalIdentificado => Componentes.Where(c => c.Valor is not null).Sum(c => c.Valor!.Value);
    public int ComponentesPendentes => Componentes.Count(c => c.Valor is null);

    public Confianca Confianca =>
        ComponentesPendentes == 0 ? Confianca.Completa
        : Componentes.Any(c => c.Valor is not null) ? Confianca.Parcial
        : Confianca.Pendente;

    /// <summary>Total só quando completo. Parcial NUNCA é apresentado como total da sessão.</summary>
    public decimal? Total => Confianca == Confianca.Completa ? SubtotalIdentificado : null;

    public IEnumerable<string> Pendencias => Componentes.Where(c => c.Pendencia is not null).Select(c => c.Pendencia!);
}

public enum EstadoNaPrevisao
{
    /// <summary>Agendado sem realização viva, de hoje em diante.</summary>
    Projetado,
    /// <summary>Atendimento com RealizadoEm e sem estorno (uma vez por Atendimento.Id).</summary>
    Produzido,
    /// <summary>Horário de dia passado ainda Agendado: fora do projetado e do produzido.</summary>
    SemDesfecho,
    /// <summary>Contradição ou dado incompleto: fora dos totais firmes até conferir.</summary>
    Revisao,
    /// <summary>Cancelado, falta, substituído ou estornado: não soma.</summary>
    Fora
}

/// <summary>Saldo de uma sessão produzida (ou expectativa de entrada de um horário projetado).</summary>
public sealed record SaldoDaSessao(
    decimal Recebido,
    decimal? SaldoDocumentado,
    decimal? SaldoEstimado,
    decimal Excesso,
    bool RecebimentoNaoVerificado,
    decimal? DiferencaEntradaAutomatica)
{
    public decimal? Saldo => SaldoDocumentado is null || SaldoEstimado is null ? null : SaldoDocumentado + SaldoEstimado;
}

public sealed record LinhaDaPrevisao(
    EstadoNaPrevisao Estado,
    DateOnly Data,
    int PacienteId,
    int? AgendamentoId,
    int? AtendimentoId,
    string Pagador,
    int? ProfissionalId,
    string Procedimento,
    ValorDaSessao Valor,
    string? Motivo = null,
    SaldoDaSessao? Saldo = null);

/// <summary>Soma de um grupo (por convênio, profissional ou procedimento).</summary>
public sealed record AgregadoDaPrevisao(
    string Chave,
    int Sessoes,
    decimal ValorFirme,
    int SessoesCompletas,
    decimal SubtotalParcial,
    int SessoesParciais,
    int SessoesPendentes,
    int ComponentesPendentes,
    int CobertasPorPacote)
{
    /// <summary>Há sessão sem valor completo: o total do grupo não está fechado.</summary>
    public bool Incompleto => SessoesParciais + SessoesPendentes > 0;
}

/// <summary>O mês: projetado e produzido, nunca somados com o saldo.</summary>
public sealed record PrevisaoDoMes(int Ano, int Mes, IReadOnlyList<LinhaDaPrevisao> Linhas)
{
    public IEnumerable<LinhaDaPrevisao> Projetadas => Linhas.Where(l => l.Estado == EstadoNaPrevisao.Projetado);
    public IEnumerable<LinhaDaPrevisao> Produzidas => Linhas.Where(l => l.Estado == EstadoNaPrevisao.Produzido);
    public IEnumerable<LinhaDaPrevisao> EmRevisao => Linhas.Where(l => l.Estado == EstadoNaPrevisao.Revisao);
    public IEnumerable<LinhaDaPrevisao> SemDesfecho => Linhas.Where(l => l.Estado == EstadoNaPrevisao.SemDesfecho);

    public AgregadoDaPrevisao Projetado => PrevisaoPelaAgendaService.Agregar("Projetado", Projetadas);
    public AgregadoDaPrevisao Produzido => PrevisaoPelaAgendaService.Agregar("Produzido", Produzidas);

    /// <summary>Potencial bruto firme = produzido firme + projetado firme. Incompletos vão à parte.</summary>
    public decimal PotencialBrutoFirme => Produzido.ValorFirme + Projetado.ValorFirme;

    public IReadOnlyList<AgregadoDaPrevisao> ProjetadoPorConvenio => PrevisaoPelaAgendaService.AgruparPor(Projetadas, l => l.Pagador);
    public IReadOnlyList<AgregadoDaPrevisao> ProduzidoPorConvenio => PrevisaoPelaAgendaService.AgruparPor(Produzidas, l => l.Pagador);
    public IReadOnlyList<AgregadoDaPrevisao> ProjetadoPorProfissional => PrevisaoPelaAgendaService.AgruparPor(Projetadas, PrevisaoPelaAgendaService.ChaveDoProfissional);
    public IReadOnlyList<AgregadoDaPrevisao> ProduzidoPorProfissional => PrevisaoPelaAgendaService.AgruparPor(Produzidas, PrevisaoPelaAgendaService.ChaveDoProfissional);
    public IReadOnlyList<AgregadoDaPrevisao> ProjetadoPorProcedimento => PrevisaoPelaAgendaService.AgruparPor(Projetadas, l => l.Procedimento);
    public IReadOnlyList<AgregadoDaPrevisao> ProduzidoPorProcedimento => PrevisaoPelaAgendaService.AgruparPor(Produzidas, l => l.Procedimento);

    /// <summary>Saldo estimado do produzido (leitura do produzido, nunca uma terceira parcela).</summary>
    public decimal SaldoConhecido => Produzidas.Sum(l => l.Saldo?.Saldo ?? 0m);
    public int SaldosDesconhecidos => Produzidas.Count(l => l.Saldo is not null && l.Saldo.Saldo is null);
}
