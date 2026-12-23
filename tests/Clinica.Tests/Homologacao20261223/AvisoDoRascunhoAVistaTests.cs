using Bunit;
using Clinica.Tests.Homologacao20261222;
using Clinica.Ui.Blazor.Componentes;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D272 (homologação do PR 112): na Prescrição de infusão, "Rascunho salvo" nascia no fim de uma janela mais alta que a tela e
/// quem salvava pelo rodapé não via resposta nenhuma. O aviso do rascunho agora rola até a vista, como a recusa.
/// </summary>
public sealed class AvisoDoRascunhoAVistaTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public AvisoDoRascunhoAVistaTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    public void Dispose() => _ctx.Dispose();

    private int Rolagens => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "clinicaJanela.mostrarAviso");

    [Fact]
    public void So_o_erro_e_o_aviso_ligado_rolam_ate_a_vista()
    {
        var aviso = _ctx.RenderComponent<Aviso>(p => p.Add(a => a.Texto, "Rascunho salvo.").Add(a => a.Tom, "info"));
        Rolagens.Should().Be(0);

        aviso.SetParametersAndRender(p => p.Add(a => a.TrazerAVista, true));
        Rolagens.Should().Be(1);
        // O mesmo texto parado na tela não puxa a rolagem de novo; some e volta (salvou outra vez), rola.
        aviso.SetParametersAndRender(p => p.Add(a => a.TrazerAVista, true));
        Rolagens.Should().Be(1);
        aviso.SetParametersAndRender(p => p.Add(a => a.Texto, (string?)null));
        aviso.SetParametersAndRender(p => p.Add(a => a.Texto, "Rascunho salvo."));
        Rolagens.Should().Be(2);
    }

    [Fact]
    public void A_prescricao_de_infusao_liga_o_aviso_do_rascunho()
        => File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Formularios/Infusao/PrescricaoDeInfusaoForm.razor"))
            .Should().Contain("TrazerAVista=\"RascunhoSalvo\"").And.Contain("if (RascunhoSalvo) _modal?.MarcarGravado();");
}
