using System.Globalization;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Modelos;

/// <summary>
/// R8-A2 (homologação R2, Clínico): o horário foi cancelado com a enfermagem já registrada e o paciente foi marcado DE
/// NOVO no mesmo dia. Os registros ficavam presos ao horário cancelado — a enfermagem registrava chegada e após de novo.
/// </summary>
/// <param name="CanceladoId">O horário cancelado que tem os registros.</param>
/// <param name="Hora">A hora dele (é como a recepção o reconhece).</param>
/// <param name="PodeTrazer">
/// Falso quando o horário novo já tem registro de enfermagem PRÓPRIO: juntar duas cadeias de registro na mesma sessão
/// é decisão clínica, não de balcão — o aviso fica, o botão não.
/// </param>
public sealed record RegistrosDaSessaoCancelada(int CanceladoId, DateTime Hora, bool PodeTrazer)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string RotuloTrazer = "Trazer os registros para este horário";

    /// <summary>O aviso na janela do horário (recepção).</summary>
    public string Aviso => PodeTrazer
        ? $"O horário cancelado das {Hora.ToString("HH:mm", PtBr)} deste dia tem registro de enfermagem deste paciente. "
          + "Se é a mesma sessão, traga os registros para este horário — a enfermagem não precisa registrar de novo."
        : $"O horário cancelado das {Hora.ToString("HH:mm", PtBr)} deste dia tem registro de enfermagem deste paciente, e este "
          + "horário já tem registro próprio. Confira com a enfermagem qual vale; a recepção não junta os dois.";

    public string Pergunta
        => $"Os registros de enfermagem do horário cancelado das {Hora.ToString("HH:mm", PtBr)} passam a ser deste horário. "
           + "Nada do registro muda (texto, hora, autor); só a sessão a que ele pertence. Fica no rastro dos dois horários.";

    public static string Feito(int quantos) => $"{Plural.Contar(quantos, "registro de enfermagem trazido", "registros de enfermagem trazidos")} para este horário.";

    public const string RecusaJaTemRegistro =
        "Este horário já tem registro de enfermagem próprio. Confira com a enfermagem qual vale; a recepção não junta os dois.";

    public const string RecusaNaoEhOMesmoDia =
        "Só se trazem registros de um horário CANCELADO do mesmo paciente, no mesmo dia.";

    public const string RecusaHorarioNaoMarcado = "Este horário não está marcado (foi cancelado ou já teve desfecho).";

    public const string RecusaSemRegistros = "O horário cancelado não tem mais registro de enfermagem para trazer.";

    /// <summary>A frase que a FILA DA ENFERMAGEM acrescenta ao "Outro BSV no mesmo dia" quando ele foi cancelado com registro.</summary>
    public const string NaFilaDaEnfermagem = " · tem registro de enfermagem: a recepção pode trazê-lo para este horário (Abrir o horário)";
}
