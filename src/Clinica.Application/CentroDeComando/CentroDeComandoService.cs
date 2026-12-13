using Clinica.Domain.Regras;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// A porta que a tela usa: lê a foto do mês e apura a visão executiva. Só leitura.
/// </summary>
public sealed class CentroDeComandoService(ILeituraDoCentroDeComando leitura, IPrecosDoCentro precos, RegistroRegras regras)
{
    /// <summary>O mês de <paramref name="mes"/> (qualquer dia dele), apurado com "hoje" = <paramref name="hoje"/>.</summary>
    public async Task<VisaoExecutiva> VisaoDoMesAsync(DateOnly mes, DateOnly hoje, bool incluirGuias = true,
        CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1);
        var foto = await leitura.LerAsync(inicio, fim, ct);
        return await VisaoExecutivaCalculo.CalcularAsync(foto, hoje, precos, regras, ct, incluirGuias);
    }
}
