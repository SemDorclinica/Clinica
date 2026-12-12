using System.Globalization;

namespace Clinica.Application.Modelos;

/// <summary>
/// A PERGUNTA do "Cancelar o horário" — uma só para a Agenda do dia (⋯) e o "Abrir o horário" (homologação R2):
/// <list type="bullet">
/// <item>R29-D1: diz o DIA, por extenso e com a data ("segunda-feira, 04/01/2027, 10:00–10:30"). Cancelando vários
/// horários em sequência, a pessoa confere se está no dia certo.</item>
/// <item>R2-D10: pede o MOTIVO, como o cancelamento de documento. O motivo vai para o histórico do horário
/// (<see cref="RastroDoHorario"/>) pela linha da auditoria do <c>AgendaService.CancelarComMotivoAsync</c>.</item>
/// </list>
/// </summary>
public static class CancelamentoNaAgenda
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string Titulo = "Cancelar horário";
    public const string RotuloConfirmar = "Cancelar o horário";
    public const string RotuloVoltar = "Manter o horário";

    /// <summary>A frase que pede o motivo, no fim da pergunta.</summary>
    public const string PedidoDoMotivo = "Por que o horário está sendo cancelado? O motivo fica no histórico do horário.";

    /// <summary>O motivo já escrito no "Aceitar cancelamento" do pedido pelo WhatsApp (a pessoa pode completar).</summary>
    public const string MotivoDoPedidoPeloWhatsApp = "Paciente pediu pelo WhatsApp";

    /// <summary>"segunda-feira, 04/01/2027, 10:00–10:30".</summary>
    public static string Quando(DateTime dataHora, string faixa)
        => $"{dataHora.ToString("dddd, dd'/'MM'/'yyyy", PtBr)}, {faixa}";

    /// <summary>"Cancelar o horário de Ana Souza (segunda-feira, 04/01/2027, 10:00–10:30)?"</summary>
    public static string Pergunta(string paciente, DateTime dataHora, string faixa)
        => $"Cancelar o horário de {paciente} ({Quando(dataHora, faixa)})?";

    /// <summary>A mensagem inteira: a pergunta, os avisos (no local, registros) e o pedido do motivo.</summary>
    public static string Mensagem(string pergunta, string? avisos)
        => $"{pergunta}{avisos}\n\n{PedidoDoMotivo}";
}
