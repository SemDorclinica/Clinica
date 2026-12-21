using Clinica.Application.Modelos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Lê os avisos de VENCIDO (a consulta do convênio vencida ou a vencer) de um lote de horários
/// (dez/2026) — a Grade e a Visão geral; a Agenda do dia monta o mesmo aviso dentro da
/// <see cref="LeituraAgendaDoDia"/>, que já lê as consultas do dia. A regra é a de
/// <see cref="AvisosDeVencido"/>.
///
/// A falha vai para o log e volta como NÃO VERIFICADA (<see cref="VencidosDosHorarios.NaoVerificado"/>):
/// a tela diz que não conferiu, em vez de sumir com o aviso.
///
/// Não é registrada no DI: quem lê a monta no próprio escopo (<c>ActivatorUtilities</c>), como a
/// <see cref="LeituraAgendaDoDia"/>.
/// </summary>
public sealed class LeituraDeVencidos(ConsultaService consultas)
{
    public async Task<VencidosDosHorarios> NosHorariosAsync(
        IReadOnlyCollection<Agendamento> horarios, CancellationToken ct = default)
    {
        if (horarios.Count == 0) return VencidosDosHorarios.Nenhum;

        IReadOnlyDictionary<int, StatusConsultaPaciente>? aRenovar;
        try
        {
            aRenovar = await consultas.ARenovarNosHorariosAsync(horarios, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Diagnostico.Registrar("Recepção — consultas vencidas não puderam ser conferidas", ex);
            aRenovar = null;
        }

        return AvisosDeVencido.Montar(horarios, aRenovar);
    }
}
