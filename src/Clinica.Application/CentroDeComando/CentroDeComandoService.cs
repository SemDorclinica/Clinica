using Clinica.Domain.Regras;

namespace Clinica.Application.CentroDeComando;

/// <summary>O que a tela recebe: os seis números e, à parte, a produção pela agenda com as perdas.</summary>
/// <param name="Agenda">Nulo quando a leitura das tabelas ou o cálculo da agenda falhou (<see cref="FalhaDaAgenda"/>).</param>
public sealed record PainelDoMes(VisaoExecutiva Visao, AgendaDoCentro? Agenda, Exception? FalhaDaAgenda);

/// <summary>
/// A porta que a tela usa: lê a foto do mês e apura a visão executiva. Só leitura.
/// </summary>
public sealed class CentroDeComandoService(
    ILeituraDoCentroDeComando leitura,
    IPrecosDoCentro precos,
    RegistroRegras regras,
    ILeituraDasTabelasDoCentro tabelas,
    PrevisaoPelaAgendaService previsao,
    IndicadorDePerdasService perdas)
{
    /// <summary>O mês de <paramref name="mes"/> (qualquer dia dele), apurado com "hoje" = <paramref name="hoje"/>.</summary>
    public async Task<VisaoExecutiva> VisaoDoMesAsync(DateOnly mes, DateOnly hoje, bool incluirGuias = true,
        CancellationToken ct = default)
    {
        var (inicio, fim) = Janela(mes);
        var foto = await leitura.LerAsync(inicio, fim, ct);
        return await VisaoExecutivaCalculo.CalcularAsync(foto, hoje, precos, regras, ct, incluirGuias);
    }

    /// <summary>
    /// Os seis números (a MESMA conta de <see cref="VisaoDoMesAsync"/>, sobre a MESMA foto) e o
    /// detalhamento pela agenda. A foto é lida UMA vez. Falha da visão sobe (a tela inteira mostra a
    /// falha); falha do detalhamento fica em <see cref="PainelDoMes.FalhaDaAgenda"/> e os seis
    /// números continuam — nunca um zero no lugar do que não foi lido.
    /// </summary>
    public async Task<PainelDoMes> PainelDoMesAsync(DateOnly mes, DateOnly hoje, bool incluirGuias = true,
        CancellationToken ct = default)
    {
        var (inicio, fim) = Janela(mes);
        var foto = await leitura.LerAsync(inicio, fim, ct);
        var visao = await VisaoExecutivaCalculo.CalcularAsync(foto, hoje, precos, regras, ct, incluirGuias);
        try
        {
            var pacientes = foto.Pacientes.Keys.ToList();
            var lidas = await tabelas.LerAsync(pacientes, ct);
            var agenda = MontagemDaLeituraDaAgenda.Montar(foto, lidas);
            var prev = previsao.Calcular(agenda, inicio.Year, inicio.Month, hoje);
            var perd = perdas.Calcular(agenda, inicio.Year, inicio.Month);
            return new PainelDoMes(visao,
                AgendaDoCentroCalculo.Montar(prev, perd, lidas.Profissionais, visao[IndicadorExecutivo.Produzido].Conhecido), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Diagnostico.Registrar("Centro de comando — a produção pela agenda não pôde ser montada", ex);
            return new PainelDoMes(visao, null, ex);
        }
    }

    private static (DateOnly Inicio, DateOnly Fim) Janela(DateOnly mes)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        return (inicio, inicio.AddMonths(1));
    }
}
