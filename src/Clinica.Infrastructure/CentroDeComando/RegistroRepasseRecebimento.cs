using Clinica.Application.CentroDeComando;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// O registro da parte "Guia TISS" do centro de comando (prévia pelo produzido e recebimento
/// por convênio). Quem chama é o <c>AddCentroDeComando()</c> do dono do branch; nada fora do
/// centro resolve estes serviços.
/// </summary>
public static class RegistroRepasseRecebimento
{
    public static IServiceCollection AddRepasseRecebimento(this IServiceCollection services)
    {
        services.AddScoped<IPreviaRepasseProducaoService, PreviaRepasseProducaoService>();
        services.AddScoped<IRecebimentoConvenioService, RecebimentoConvenioService>();
        return services;
    }
}
