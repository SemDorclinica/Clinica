using Clinica.Application.Modelos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Lê os avisos de VENCIDO (guia e consulta) de um lote de horários (dez/2026) — a Grade e a Visão
/// geral; a Agenda do dia monta o mesmo aviso dentro da <see cref="LeituraAgendaDoDia"/>, que já lê
/// as pendências e as consultas do dia. A regra é a de <see cref="AvisosDeVencido"/>.
///
/// ⚠️ SEQUENCIAL, no mesmo repositório (seção 3 do CLAUDE.md). Cada metade que falha vai para o
/// log e volta como NÃO VERIFICADA (<see cref="VencidosDosHorarios.NaoVerificado"/>) — a tela diz
/// que não conferiu, em vez de sumir com o aviso.
///
/// Não é registrada no DI: quem lê a monta no próprio escopo (<c>ActivatorUtilities</c>), como a
/// <see cref="LeituraAgendaDoDia"/>.
/// </summary>
public sealed class LeituraDeVencidos(
    PendenciaService pendencias,
    ConsultaService consultas,
    ParametrosService? parametros = null)
{
    public async Task<VencidosDosHorarios> NosHorariosAsync(
        IReadOnlyCollection<Agendamento> horarios, DateOnly hoje, CancellationToken ct = default)
    {
        if (horarios.Count == 0) return VencidosDosHorarios.Nenhum;

        var prazo = await PrazoAsync(parametros, ct);

        // Só pergunta pelas guias quando há horário que recebe o aviso (hoje em diante, vivo):
        // a grade da semana passada não precisa ler as guias abertas da clínica.
        IReadOnlyList<PendenciaCodigo>? guias = [];
        if (horarios.Any(a => AvisosDeVencido.HorarioRecebeAvisoDeGuia(a, hoje)))
        {
            try
            {
                var pacientes = horarios.Select(a => a.PacienteId).ToHashSet();
                guias = (await pendencias.CodigosPendentesAsync(hoje, ct))
                    .Where(p => pacientes.Contains(p.PacienteId)).ToList();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Diagnostico.Registrar("Recepção — guias vencidas não puderam ser conferidas", ex);
                guias = null;
            }
        }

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

        return AvisosDeVencido.Montar(horarios, guias, aRenovar, prazo, hoje);
    }

    /// <summary>
    /// O prazo de Parâmetros. Falhando a leitura, vale o padrão (10) — o aviso continua aparecendo
    /// pela regra que o dono confirmou, em vez de sumir.
    /// </summary>
    internal static async Task<int> PrazoAsync(ParametrosService? parametros, CancellationToken ct)
    {
        if (parametros is null) return AvisosDeVencido.DiasGuiaVencidaPadrao;
        try
        {
            return await parametros.ObterDiasGuiaVencidaAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Diagnostico.Registrar("Recepção — prazo da guia vencida não pôde ser lido (vale o padrão)", ex);
            return AvisosDeVencido.DiasGuiaVencidaPadrao;
        }
    }
}
