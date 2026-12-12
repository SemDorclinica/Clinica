using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O aviso de VENCIDO de um horário da agenda (dez/2026 — o dono: "a secretária está falando que
/// não está enxergando; vamos colocar um azul neon chamativo"). Junta as duas cobranças que a
/// recepção resolve com o paciente na frente: a guia pendente de baixa que passou do prazo e a
/// consulta do convênio vencida (ou para vencer).
/// </summary>
public sealed record AvisoDeVencido
{
    public required int PacienteId { get; init; }

    /// <summary>Quantas guias do paciente estão vencidas (0 = nenhuma).</summary>
    public int GuiasVencidas { get; init; }

    /// <summary>O MAIOR atraso entre as guias vencidas, em dias desde a data prevista; nulo sem guia vencida.</summary>
    public int? DiasDaGuiaMaisAtrasada { get; init; }

    /// <summary>A consulta do convênio que o horário cobra renovar (vencida ou a vencer); nula quando não há.</summary>
    public StatusConsultaPaciente? Consulta { get; init; }

    public bool GuiaVencida => GuiasVencidas > 0;
    public bool ConsultaVencida => Consulta is { Vencida: true };

    /// <summary>A consulta ainda vale, mas vence dentro da janela de alerta — o "vence em breve".</summary>
    public bool ConsultaVenceEmBreve => Consulta is { Vencida: false };

    /// <summary>Guia OU consulta já vencida — o neon cheio.</summary>
    public bool Vencido => GuiaVencida || ConsultaVencida;

    /// <summary>Há o que mostrar (vencido ou vence em breve).</summary>
    public bool TemAviso => Vencido || ConsultaVenceEmBreve;
}

/// <summary>
/// Um selo de vencido. <see cref="Vencido"/> = neon cheio (<c>tom-vencido</c>); falso = o "vence em
/// breve" (<c>tom-breve</c>, fundo suave com borda neon).
/// </summary>
public sealed record SeloDeVencido(string Texto, bool Vencido, string Dica)
{
    /// <summary>A palavra de CSS do tom — a mesma no <c>Selo</c>, na grade e na visão geral.</summary>
    public string Tom => Vencido ? "vencido" : "breve";
}

/// <summary>
/// Os avisos de vencido de um lote de horários, já resolvidos, e o que NÃO pôde ser conferido.
/// A tela mostra a frase de <see cref="NaoVerificado"/> quando ela existe: aviso que falha não
/// some em silêncio — "nada vencido" por erro não pode ter a cara de "nada vencido".
/// </summary>
public sealed record VencidosDosHorarios(
    IReadOnlyDictionary<int, AvisoDeVencido> PorHorario,
    int PrazoGuiaDias,
    bool GuiasVerificadas,
    bool ConsultasVerificadas)
{
    public static readonly VencidosDosHorarios Nenhum =
        new(new Dictionary<int, AvisoDeVencido>(), AvisosDeVencido.DiasGuiaVencidaPadrao, true, true);

    public AvisoDeVencido? Do(int agendamentoId) => PorHorario.TryGetValue(agendamentoId, out var a) ? a : null;

    /// <summary>Pacientes (não horários) com guia vencida — a guia é do paciente, não do horário.</summary>
    public int PacientesComGuiaVencida => PorHorario.Values.Where(a => a.GuiaVencida).Select(a => a.PacienteId).Distinct().Count();

    /// <summary>Pacientes cuja consulta do convênio já venceu (a sessão não fatura sem renovar) — como a guia, a
    /// consulta é do paciente: dois horários dele contam uma.</summary>
    public int ConsultasVencidas => PorHorario.Values.Where(a => a.ConsultaVencida).Select(a => a.PacienteId).Distinct().Count();

    /// <summary>Pacientes com a consulta vencendo dentro da janela de alerta — TODOS, também quem já tem guia
    /// vencida (a frase do resumo conta consultas; a tela mostra o selo "vence em" nos dois casos).</summary>
    public int ConsultasVencemEmBreve => PorHorario.Values.Where(a => a.ConsultaVenceEmBreve).Select(a => a.PacienteId).Distinct().Count();

    /// <summary>Horários com a consulta vencendo e NENHUM vencido — o número do chip "Vencem em breve" (o horário
    /// que também tem vencido já conta no chip "Vencidos"; somados, os dois chips dão a lista do "Mostrar só eles").</summary>
    public int VencemEmBreve => PorHorario.Values.Count(a => a.ConsultaVenceEmBreve && !a.Vencido);

    /// <summary>Horários com ALGUM vencido (guia ou consulta) — o número do chip "Vencidos".</summary>
    public int HorariosVencidos => PorHorario.Values.Count(a => a.Vencido);

    public bool TemVencido => HorariosVencidos > 0;

    /// <summary>A frase do que não pôde ser conferido; nula quando tudo foi lido.</summary>
    public string? NaoVerificado => (GuiasVerificadas, ConsultasVerificadas) switch
    {
        (true, true) => null,
        (false, false) => "Não foi possível conferir guias e consultas vencidas agora — atualize em instantes.",
        (false, true) => "Não foi possível conferir as guias vencidas agora — atualize em instantes.",
        _ => "Não foi possível conferir as consultas vencidas agora — atualize em instantes."
    };
}

/// <summary>
/// A regra do aviso de VENCIDO na agenda (dez/2026), num lugar só — as três telas da Recepção
/// (Agenda do dia, Grade e Visão geral, as mesmas no Gerente Geral) leem daqui.
///
/// <list type="bullet">
///   <item><b>Guia vencida</b>: código pendente de baixa (a MESMA regra do selo "Guia pendente",
///   <see cref="CodigoFaturamento.EstaPendente"/>) há MAIS de <c>N</c> dias desde a data prevista
///   de faturamento. <c>N</c> mora em Parâmetros (<c>ParametrosService.ObterDiasGuiaVencidaAsync</c>),
///   padrão 10. O atraso conta até HOJE, qualquer que seja o dia que a tela mostra: a guia está
///   vencida agora.</item>
///   <item><b>Consulta vencida / vence em breve</b>: a regra de sempre
///   (<c>ConsultaService.ARenovarNosHorariosAsync</c>) — vencida pelo dia do horário, "em breve"
///   dentro da janela de alerta.</item>
/// </list>
///
/// A guia só acende em horário VIVO (não cancelado, falta ou substituído) de hoje em diante:
/// é aviso para cobrar o documento quando o paciente vier, e num horário que já passou ele não
/// cobra mais nada.
/// </summary>
public static class AvisosDeVencido
{
    /// <summary>O número que o dono confirmou (08/12/2026) — o mesmo do prazo de decisão.</summary>
    public const int DiasGuiaVencidaPadrao = 10;

    /// <summary>
    /// Lê o prazo como a tela de Parâmetros o digitou: de 1 a 365 dias. Nulo + erro = recusa.
    /// </summary>
    public static int? LerPrazo(string? texto, out string? erro)
    {
        if (int.TryParse(texto?.Trim(), out var dias) && dias is >= 1 and <= 365)
        {
            erro = null;
            return dias;
        }
        erro = "Informe os dias da guia vencida entre 1 e 365.";
        return null;
    }

    /// <summary>Vencida = MAIS que o prazo (com prazo 10, o 11º dia de atraso é o primeiro vencido).</summary>
    public static bool GuiaVencida(int diasEmAtraso, int prazoDias) => diasEmAtraso > prazoDias;

    /// <summary>
    /// O horário recebe o aviso da guia? Vivo, de hoje em diante e NÃO particular (NOVO-1 da homologação
    /// da Recepção, dez/2026): a guia pendente é de OUTRO atendimento, pelo convênio, e o selo num horário
    /// particular fazia a recepção cobrar documento de uma sessão que não tem guia.
    /// </summary>
    public static bool HorarioRecebeAvisoDeGuia(Agendamento a, DateOnly hoje)
        => a.Etapa != EtapaFila.ForaDaFila && DateOnly.FromDateTime(a.DataHora) >= hoje && !SessaoParticular.Eh(a);

    /// <param name="horarios">Os horários da tela.</param>
    /// <param name="pendencias">Os códigos pendentes de baixa (qualquer referência — o atraso é recontado até <paramref name="hoje"/>); NULO quando a leitura falhou.</param>
    /// <param name="consultas">A consulta a renovar por horário (<c>ARenovarNosHorariosAsync</c>); NULA quando a leitura falhou.</param>
    /// <param name="prazoDias">O prazo de Parâmetros.</param>
    /// <param name="hoje">O dia de hoje.</param>
    public static VencidosDosHorarios Montar(
        IEnumerable<Agendamento> horarios,
        IEnumerable<PendenciaCodigo>? pendencias,
        IReadOnlyDictionary<int, StatusConsultaPaciente>? consultas,
        int prazoDias,
        DateOnly hoje)
    {
        // Por paciente: quantas guias vencidas e o maior atraso, contado até HOJE.
        var guias = (pendencias ?? [])
            .Select(p => (p.PacienteId, Atraso: hoje.DayNumber - p.DataPrevista.DayNumber))
            .Where(p => GuiaVencida(p.Atraso, prazoDias))
            .GroupBy(p => p.PacienteId)
            .ToDictionary(g => g.Key, g => (Quantas: g.Count(), Maior: g.Max(x => x.Atraso)));

        var porHorario = new Dictionary<int, AvisoDeVencido>();
        foreach (var a in horarios)
        {
            var guia = HorarioRecebeAvisoDeGuia(a, hoje) && guias.TryGetValue(a.PacienteId, out var g) ? g : default;
            var consulta = consultas is not null && consultas.TryGetValue(a.Id, out var c) && c.ARenovar ? c : null;
            var aviso = new AvisoDeVencido
            {
                PacienteId = a.PacienteId,
                GuiasVencidas = guia.Quantas,
                DiasDaGuiaMaisAtrasada = guia.Quantas > 0 ? guia.Maior : null,
                Consulta = consulta
            };
            if (aviso.TemAviso) porHorario[a.Id] = aviso;
        }

        return new VencidosDosHorarios(porHorario, prazoDias, pendencias is not null, consultas is not null);
    }

    /// <summary>
    /// Os selos de um horário, na ordem: guia vencida, consulta vencida, consulta vence em breve.
    /// Ficam FORA do teto de três selos da fila: não competem com os outros avisos.
    /// </summary>
    public static IReadOnlyList<SeloDeVencido> Selos(AvisoDeVencido? aviso, int prazoDias)
    {
        if (aviso is null) return [];
        var selos = new List<SeloDeVencido>(2);

        if (aviso.GuiaVencida && aviso.DiasDaGuiaMaisAtrasada is { } dias)
            selos.Add(new SeloDeVencido(
                aviso.GuiasVencidas == 1 ? $"Guia vencida · {dias} dias" : $"{aviso.GuiasVencidas} guias vencidas · {dias} dias",
                Vencido: true,
                (aviso.GuiasVencidas == 1 ? "Guia pendente de baixa" : $"{aviso.GuiasVencidas} guias pendentes de baixa")
                + $" há {dias} dias (o prazo é de {prazoDias}) — peça o documento ao paciente no próximo contato."));

        if (aviso.Consulta is { } c)
        {
            // NOVO-2: 01/01/0001 (ou conta feita sobre ela) é "sem data", nunca "venceu 30/06".
            var quando = DatasDigitadas.Mostravel(c.Vencimento) ? $"{c.Vencimento!.Value:dd'/'MM}" : null;
            var texto = c.Vencida
                ? (quando is null ? "Consulta vencida" : $"Consulta vencida · venceu {quando}")
                : c.DiasParaVencer == 0
                    ? "Consulta vence hoje"
                    : $"Consulta vence em {c.DiasParaVencer} dia{(c.DiasParaVencer == 1 ? "" : "s")}";
            selos.Add(new SeloDeVencido(texto, c.Vencida, c.AvisoRenovacao ?? texto));
        }

        return selos;
    }

    /// <summary>
    /// A frase da faixa da Visão geral e do topo da Agenda do dia: "3 vencidos hoje — 2 pacientes
    /// com guia vencida · 1 consulta vencida". Nula quando não há vencido nem "em breve".
    /// </summary>
    public static string? FraseDoResumo(VencidosDosHorarios v, string quando)
    {
        if (!v.TemVencido && v.VencemEmBreve == 0) return null;
        var partes = new List<string>();
        if (v.PacientesComGuiaVencida > 0)
            partes.Add(v.PacientesComGuiaVencida == 1 ? "1 paciente com guia vencida" : $"{v.PacientesComGuiaVencida} pacientes com guia vencida");
        if (v.ConsultasVencidas > 0)
            partes.Add(v.ConsultasVencidas == 1 ? "1 consulta vencida" : $"{v.ConsultasVencidas} consultas vencidas");
        if (v.ConsultasVencemEmBreve > 0)
            partes.Add(v.ConsultasVencemEmBreve == 1 ? "1 consulta vence em breve" : $"{v.ConsultasVencemEmBreve} consultas vencem em breve");
        var cabeca = v.HorariosVencidos switch
        {
            0 => $"Nada vencido {quando}",
            1 => $"1 horário com vencido {quando}",
            var n => $"{n} horários com vencido {quando}"
        };
        return $"{cabeca} — {string.Join(" · ", partes)}";
    }
}
