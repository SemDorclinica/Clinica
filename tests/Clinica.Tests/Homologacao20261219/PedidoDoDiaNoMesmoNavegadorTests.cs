using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D84 (homologação 19/12/2026, caso F10.6): "Remarcar" e "Remarcar na agenda" das Confirmações abriam a agenda HOJE
/// na gestão web. O pedido do dia era gravado num escopo novo (TelaBase.Escopo()); na gestão o
/// PedidoDaAgendaDoDia é por circuito (Scoped), então a Agenda lia outro objeto. O mesmo padrão estava no WhatsApp.
/// Agora o pedido vai pelo provedor da própria tela, como a Visão geral da agenda e a Agenda do dia já fazem.
/// </summary>
public class PedidoDoDiaNoMesmoNavegadorTests
{
    [Fact]
    public void Nenhuma_tela_grava_o_pedido_do_dia_num_escopo_novo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var achados = Directory.GetFiles(Path.Combine(d!.FullName, "src"), "*.razor", SearchOption.AllDirectories)
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f),
                @"Escopo\(\)\)\s*escopo\.ServiceProvider\.Get(Required)?Service<PedidoDaAgendaDoDia>"))
            .Select(Path.GetFileName).ToList();
        achados.Should().BeEmpty("o pedido do dia é do navegador: num escopo novo a agenda não o acha na gestão web");
    }
}
