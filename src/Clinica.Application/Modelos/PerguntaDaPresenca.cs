namespace Clinica.Application.Modelos;

/// <summary>
/// A PERGUNTA DA PRESENÇA (dez/2026, decisão da direção): "o paciente esteve na clínica?".
///
/// Horário que passou e continua "Agendado", sem chegada e sem início de atendimento, é um horário de que
/// ninguém sabe o desfecho. A Recepção é perguntada sozinha, sem precisar lembrar de abrir tela nenhuma:
/// <list type="number">
/// <item><b>Duas horas depois do horário</b> ele entra na pergunta. Antes disso a sessão ainda pode estar
/// acontecendo, e perguntar cedo treinaria a recepção a fechar a tela sem ler.</item>
/// <item><b>Virou o dia sem resposta</b>: a pergunta abre assim que a secretária entra no sistema.</item>
/// <item><b>Fechou sem responder tudo</b>: a tela volta em 30 minutos, até a fila zerar.</item>
/// <item><b>Vale de <see cref="Inicio"/> em diante.</b> O que ficou parado antes continua na conferência
/// manual da agenda ("Conferir atendimentos"); despejar meses de horário antigo numa tela que abre sozinha
/// faria a recepção desligar a atenção no primeiro dia.</item>
/// </list>
/// Quem tem a chegada registrada — pelo balcão ou carimbada quando o profissional iniciou — ESTEVE na
/// clínica: não entra na pergunta. A tela e o relógio só desenham; o que decide é isto aqui, com teste.
/// </summary>
public static class PerguntaDaPresenca
{
    /// <summary>O primeiro dia cujos horários entram na pergunta.</summary>
    public static readonly DateOnly Inicio = new(2026, 12, 4);

    public const int HorasDeEspera = 2;
    public const int MinutosParaReabrir = 30;

    /// <summary>De quanto em quanto o posto pergunta ao banco se há algo novo (uma ida, leve).</summary>
    public const int MinutosEntreConsultas = 5;

    public const string Titulo = "O paciente esteve na clínica?";

    /// <summary>O subtítulo da tela completa (a de "Outro desfecho": remarcou, cancelou, lançar).</summary>
    public const string Subtitulo =
        "Horários que passaram há mais de 2 horas sem registro de chegada. Responda cada um.";

    public const string Vazio = "Nenhum horário esperando resposta.";

    public const string VazioDetalhe = "Todo horário que já passou tem chegada, falta, remarcação ou cancelamento.";

    /// <summary>O trecho da agenda que a pergunta cobre agora: de <see cref="Inicio"/> até duas horas atrás (exclusivo).</summary>
    public static (DateTime De, DateTime Ate) Janela(DateTime agora)
        => (Inicio.ToDateTime(TimeOnly.MinValue), agora.AddHours(-HorasDeEspera));

    /// <summary>Este horário já pode ser perguntado?</summary>
    public static bool Venceu(DateTime dataHora, DateTime agora)
    {
        var (de, ate) = Janela(agora);
        return dataHora >= de && dataHora < ate;
    }

    /// <summary>
    /// Vale ir ao banco agora? De 5 em 5 minutos — menos nos 30 minutos depois de a pessoa fechar o cartão,
    /// quando ele fica quieto. Vencidos os 30, a próxima batida já consulta, sem esperar outra rodada.
    /// </summary>
    public static bool DeveConsultar(DateTime? consultadaEm, DateTime? fechadaEm, DateTime agora)
    {
        if (fechadaEm is { } f && agora - f < TimeSpan.FromMinutes(MinutosParaReabrir)) return false;
        if (consultadaEm is not { } c) return true;
        return agora - c >= TimeSpan.FromMinutes(MinutosEntreConsultas) || (fechadaEm is { } fechou && c <= fechou);
    }

    /// <summary>Com pendência, o cartão aparece. Sem pendência, ele não aparece para dizer que não há nada.</summary>
    public static bool DeveMostrar(int pendentes) => pendentes > 0;

    /// <summary>O que vai à trilha quando a chegada é registrada pela pergunta, depois da hora.</summary>
    public const string MotivoDaChegada = "Resposta à pergunta da presença";

    public const string DicaDeFechar = "Fechar por agora — volta em 30 minutos se ainda houver horário sem resposta";

    /// <summary>"Hoje, 14:00", "Ontem, 09:30" ou "02/12, 16:00".</summary>
    public static string Quando(DateTime dataHora, DateTime agora) => (agora.Date - dataHora.Date).Days switch
    {
        0 => $"Hoje, {dataHora:HH:mm}",
        1 => $"Ontem, {dataHora:HH:mm}",
        _ => $"{dataHora:dd/MM}, {dataHora:HH:mm}"
    };

    public static string Resumo(int pendentes) => pendentes == 1 ? "1 horário sem resposta" : $"{pendentes} horários sem resposta";
}
