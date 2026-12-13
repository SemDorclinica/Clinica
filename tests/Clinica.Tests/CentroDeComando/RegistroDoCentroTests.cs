using Clinica.Application.CentroDeComando;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// O registro do app (o MESMO AddClinica dos executáveis) entrega todas as peças do centro de
/// comando, inclusive as que vieram das sub-branches. Peça sem registro só falha na clínica.
/// </summary>
public class RegistroDoCentroTests
{
    [Fact]
    public void O_AddClinica_resolve_todas_as_pecas_do_centro()
    {
        var servicos = new ServiceCollection();
        servicos.AddClinica("Host=teste;Database=teste");
        using var raiz = servicos.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var escopo = raiz.CreateScope();
        var sp = escopo.ServiceProvider;

        sp.GetRequiredService<CentroDeComandoService>().Should().NotBeNull();
        sp.GetRequiredService<ILeituraDoCentroDeComando>().Should().NotBeNull();
        sp.GetRequiredService<IPrecosDoCentro>().Should().NotBeNull();
        sp.GetRequiredService<PrevisaoPelaAgendaService>().Should().NotBeNull();
        sp.GetRequiredService<IndicadorDePerdasService>().Should().NotBeNull();
        sp.GetRequiredService<IPreviaRepasseProducaoService>().Should().NotBeNull();
        sp.GetRequiredService<IRecebimentoConvenioService>().Should().NotBeNull();
        sp.GetRequiredService<RecuperacaoCompetenciaService>().Should().NotBeNull();
    }
}
