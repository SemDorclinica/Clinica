using Clinica.Application.Formatacao;
using Clinica.Domain;

namespace Clinica.Application.Modelos;

/// <summary>Uma guia que a clínica ainda não recebeu (não tem baixa), com as frases da linha.</summary>
public sealed record GuiaAReceber(
    int CodigoId, string Descricao, string Convenio, DateOnly? Atendimento, int DiasEmAtraso, string Atraso, string? Anotacao);

/// <summary>Um paciente e as guias que ele deve — a linha da fila "Guias a receber".</summary>
public sealed record PacienteQueDeveGuia(
    int PacienteId, string Paciente, string? Telefone, bool VemHoje, IReadOnlyList<GuiaAReceber> Guias)
{
    public bool TemTelefone => !string.IsNullOrWhiteSpace(Telefone);
    public int MaiorAtraso => Guias.Max(g => g.DiasEmAtraso);
}

/// <summary>
/// A FILA DE GUIAS A RECEBER da Recepção (dez/2026, decisão da direção): a guia chega depois do
/// atendimento — em geral pelo WhatsApp —, qualquer secretária com a permissão "Dar baixa em guia" a
/// registra, e o balcão vê ao lado do nome quantas o paciente deve.
///
/// ⚠️ O critério é UM SÓ, o do <c>PendenciaService</c> (<c>CodigoFaturamento.EstaPendente</c>): 1º e 2º
/// código, sem baixa, com a data prevista vencida, fora "não se aplica" e "não conformidade". É o mesmo
/// do selo da Agenda do dia e do contador do Início — três números que discordam ensinam a ignorar os três.
/// </summary>
public static class GuiasAReceberNaTela
{
    public const string FiltroVemHoje = "Vêm hoje";
    public const string FiltroTodas = "Todas";

    /// <summary>Quantas guias cada paciente deve.</summary>
    public static IReadOnlyDictionary<int, int> PorPaciente(IEnumerable<PendenciaCodigo> pendencias)
        => pendencias.GroupBy(p => p.PacienteId).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>O selo ao lado do nome: "Deve 1 guia", "Deve 3 guias".</summary>
    public static string Selo(int guias) => guias == 1 ? "Deve 1 guia" : $"Deve {guias} guias";

    public static string DicaDoSelo(int guias)
        => (guias == 1 ? "Há 1 guia de atendimento anterior sem baixa" : $"Há {guias} guias de atendimentos anteriores sem baixa")
           + " — peça o documento enquanto o paciente está aqui";

    /// <summary>
    /// A fila: um paciente por linha, quem VEM HOJE primeiro (é a cobrança que custa uma frase), depois
    /// o atraso mais antigo. Dentro do paciente, a guia mais atrasada em cima.
    /// </summary>
    public static IReadOnlyList<PacienteQueDeveGuia> Fila(
        IEnumerable<PendenciaCodigo> pendencias, IReadOnlySet<int> pacientesDeHoje)
        => pendencias.GroupBy(p => p.PacienteId)
            .Select(g => new PacienteQueDeveGuia(
                g.Key, g.First().PacienteNome,
                g.Select(p => p.PacienteTelefone).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)),
                pacientesDeHoje.Contains(g.Key),
                g.OrderByDescending(p => p.DiasEmAtraso).ThenBy(p => p.CodigoId).Select(Guia).ToList()))
            .OrderByDescending(p => p.VemHoje).ThenByDescending(p => p.MaiorAtraso)
            .ThenBy(p => p.Paciente, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.PacienteId)
            .ToList();

    public static IReadOnlyList<PacienteQueDeveGuia> Filtrar(
        IReadOnlyList<PacienteQueDeveGuia> fila, bool soQuemVemHoje, string? busca)
    {
        var termo = busca?.Trim();
        return fila.Where(p => (!soQuemVemHoje || p.VemHoje)
                               && (string.IsNullOrEmpty(termo) || p.Paciente.Contains(termo, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
    }

    public static int Guias(IEnumerable<PacienteQueDeveGuia> fila) => fila.Sum(p => p.Guias.Count);

    public static string Atraso(int dias) => dias switch
    {
        <= 0 => "vence hoje",
        1 => "1 dia em atraso",
        _ => $"{dias} dias em atraso"
    };

    public static string TomDoAtraso(int dias) => dias switch { <= 2 => "neutro", <= 7 => "aviso", _ => "perigo" };

    public static string Resumo(IReadOnlyList<PacienteQueDeveGuia> fila)
    {
        if (fila.Count == 0) return "Nenhuma guia a receber";
        var guias = Guias(fila);
        return $"{guias} {(guias == 1 ? "guia" : "guias")} de {fila.Count} {(fila.Count == 1 ? "paciente" : "pacientes")}";
    }

    /// <summary>A cobrança pelo WhatsApp — uma mensagem por paciente, dizendo quantas faltam.</summary>
    public static string Cobranca(PacienteQueDeveGuia p)
        => p.Guias.Count == 1
            ? InicioRecepcaoTela.CobrancaDeGuia(p.Paciente)
            : $"Olá, {p.Paciente.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? p.Paciente}! Precisamos dos documentos/guias"
              + $" das suas últimas {p.Guias.Count} sessões para concluir o faturamento junto ao convênio. Consegue nos enviar?";

    private static GuiaAReceber Guia(PendenciaCodigo p) => new(
        p.CodigoId,
        p.Descricao ?? $"{RotulosEnum.De(p.Tipo)} ({RotulosEnum.De(p.Ordem)})",
        p.ConvenioNome, p.DataAtendimento, p.DiasEmAtraso, Atraso(p.DiasEmAtraso),
        string.IsNullOrWhiteSpace(p.ObservacaoPendencia) ? null : p.ObservacaoPendencia.Trim());
}
