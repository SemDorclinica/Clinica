using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O aviso de VENCIDO de um horário da agenda (dez/2026 — o dono: "a secretária está falando que
/// não está enxergando; vamos colocar um azul neon chamativo"): a consulta do convênio vencida (ou
/// para vencer), que a recepção resolve com o paciente na frente. A guia vencida saiu em 21/12/2026
/// (o dono: "Guia não é baseamento para nada. Inclusive, retire até os avisos de guias vencidas").
/// </summary>
public sealed record AvisoDeVencido
{
    public required int PacienteId { get; init; }

    /// <summary>A consulta do convênio que o horário cobra renovar (vencida ou a vencer); nula quando não há.</summary>
    public StatusConsultaPaciente? Consulta { get; init; }

    public bool ConsultaVencida => Consulta is { Vencida: true };

    /// <summary>A consulta ainda vale, mas vence dentro da janela de alerta — o "vence em breve".</summary>
    public bool ConsultaVenceEmBreve => Consulta is { Vencida: false };

    /// <summary>Consulta já vencida — o neon cheio.</summary>
    public bool Vencido => ConsultaVencida;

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
/// Os avisos de vencido de um lote de horários, já resolvidos, e se as consultas puderam ser conferidas.
/// A tela mostra a frase de <see cref="NaoVerificado"/> quando ela existe: aviso que falha não
/// some em silêncio — "nada vencido" por erro não pode ter a cara de "nada vencido".
/// </summary>
public sealed record VencidosDosHorarios(
    IReadOnlyDictionary<int, AvisoDeVencido> PorHorario,
    bool ConsultasVerificadas)
{
    public static readonly VencidosDosHorarios Nenhum = new(new Dictionary<int, AvisoDeVencido>(), true);

    public AvisoDeVencido? Do(int agendamentoId) => PorHorario.TryGetValue(agendamentoId, out var a) ? a : null;

    /// <summary>Pacientes cuja consulta do convênio já venceu (a sessão não fatura sem renovar) — a consulta
    /// é do paciente: dois horários dele contam uma.</summary>
    public int ConsultasVencidas => PorHorario.Values.Where(a => a.ConsultaVencida).Select(a => a.PacienteId).Distinct().Count();

    /// <summary>Pacientes com a consulta vencendo dentro da janela de alerta.</summary>
    public int ConsultasVencemEmBreve => PorHorario.Values.Where(a => a.ConsultaVenceEmBreve).Select(a => a.PacienteId).Distinct().Count();

    /// <summary>Horários com a consulta vencendo e NENHUM vencido — o número do chip "Vencem em breve" (somados,
    /// os dois chips dão a lista do "Mostrar só eles").</summary>
    public int VencemEmBreve => PorHorario.Values.Count(a => a.ConsultaVenceEmBreve && !a.Vencido);

    /// <summary>Horários com a consulta vencida — o número do chip "Vencidos".</summary>
    public int HorariosVencidos => PorHorario.Values.Count(a => a.Vencido);

    public bool TemVencido => HorariosVencidos > 0;

    /// <summary>A frase do que não pôde ser conferido; nula quando tudo foi lido.</summary>
    public string? NaoVerificado => ConsultasVerificadas
        ? null
        : "Não foi possível conferir as consultas vencidas agora. Atualize em instantes.";
}

/// <summary>
/// A regra do aviso de VENCIDO na agenda (dez/2026), num lugar só — as três telas da Recepção
/// (Agenda do dia, Grade e Visão geral, as mesmas no Gerente Geral) leem daqui: a consulta do
/// convênio vencida ou que vence em breve (<c>ConsultaService.ARenovarNosHorariosAsync</c>),
/// vencida pelo dia do horário, "em breve" dentro da janela de alerta.
/// </summary>
public static class AvisosDeVencido
{
    /// <summary>
    /// O padrão do antigo prazo da guia vencida. O aviso da agenda saiu (21/12/2026); o número fica só
    /// porque a tela de Parâmetros do app de Faturamento ainda lê e grava o parâmetro.
    /// </summary>
    public const int DiasGuiaVencidaPadrao = 10;

    /// <summary>
    /// Lê o antigo prazo da guia vencida como a tela de Parâmetros do Faturamento o digitou: de 1 a 365
    /// dias. Nulo + erro = recusa. Fica só para aquela tela (ver <see cref="DiasGuiaVencidaPadrao"/>).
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

    /// <param name="horarios">Os horários da tela.</param>
    /// <param name="consultas">A consulta a renovar por horário (<c>ARenovarNosHorariosAsync</c>); NULA quando a leitura falhou.</param>
    public static VencidosDosHorarios Montar(
        IEnumerable<Agendamento> horarios,
        IReadOnlyDictionary<int, StatusConsultaPaciente>? consultas)
    {
        var porHorario = new Dictionary<int, AvisoDeVencido>();
        foreach (var a in horarios)
        {
            var consulta = consultas is not null && consultas.TryGetValue(a.Id, out var c) && c.ARenovar ? c : null;
            var aviso = new AvisoDeVencido { PacienteId = a.PacienteId, Consulta = consulta };
            if (aviso.TemAviso) porHorario[a.Id] = aviso;
        }

        return new VencidosDosHorarios(porHorario, consultas is not null);
    }

    /// <summary>
    /// O selo de um horário: consulta vencida ou consulta que vence em breve.
    /// Fica FORA do teto de três selos da fila: não compete com os outros avisos.
    /// </summary>
    public static IReadOnlyList<SeloDeVencido> Selos(AvisoDeVencido? aviso)
    {
        if (aviso?.Consulta is not { } c) return [];

        // NOVO-2: 01/01/0001 (ou conta feita sobre ela) é "sem data", nunca "venceu 30/06".
        var quando = DatasDigitadas.Mostravel(c.Vencimento) ? $"{c.Vencimento!.Value:dd'/'MM}" : null;
        var texto = c.Vencida
            ? (quando is null ? "Consulta vencida" : $"Consulta vencida · venceu {quando}")
            : c.DiasParaVencer == 0
                ? "Consulta vence hoje"
                : $"Consulta vence em {c.DiasParaVencer} dia{(c.DiasParaVencer == 1 ? "" : "s")}";
        return [new SeloDeVencido(texto, c.Vencida, c.AvisoRenovacao ?? texto)];
    }

    /// <summary>
    /// A frase da faixa da Visão geral e do topo da Agenda do dia: "2 horários com vencido hoje: 1
    /// consulta vencida · 1 consulta vence em breve". Nula quando não há vencido nem "em breve".
    /// </summary>
    public static string? FraseDoResumo(VencidosDosHorarios v, string quando)
    {
        if (!v.TemVencido && v.VencemEmBreve == 0) return null;
        var partes = new List<string>();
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
        return $"{cabeca}: {string.Join(" · ", partes)}";
    }
}
