using Clinica.Application.CentroDeComando;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// O registro do centro de comando: UMA linha no <c>AddClinica</c> (<c>services.AddCentroDeComando()</c>)
/// e tudo o mais aqui, na pasta própria do PR. As peças das sub-branches entram neste método.
/// </summary>
public static class RegistroDoCentroDeComando
{
    public static IServiceCollection AddCentroDeComando(this IServiceCollection services)
    {
        services.AddScoped<ILeituraDoCentroDeComando, LeituraDoCentroDeComando>();
        services.AddScoped<IPrecosDoCentro, PrecosPelasTabelas>();
        services.AddScoped<ILeituraDasTabelasDoCentro, LeituraDasTabelasDoCentro>();
        services.AddScoped<CentroDeComandoService>();
        // Sub-branch previsao-agenda (Raio-X): puros e sem estado, recebem uma LeituraDaAgenda pronta.
        services.AddSingleton<PrevisaoPelaAgendaService>();
        services.AddSingleton<IndicadorDePerdasService>();
        // Sub-branch repasse-recebimento (Guia TISS): prévia pelo produzido e recebimento por convênio.
        services.AddRepasseRecebimento();
        // Sub-branch recuperacao-competencia (Radar): só leitura; depende do repositório e do PrecoConvenioService.
        services.AddScoped<RecuperacaoCompetenciaService>();
        return services;
    }
}
