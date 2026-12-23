using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// D231 (22/12/2026): em Documentos › O que já saiu, o campo do código e o Conferir encostavam na linha que fecha os
/// filtros, e o contorno de foco passava por cima dela. O padding de cima era zero; agora é o mesmo token de baixo.
/// </summary>
public sealed class ConferirCodigoComRespiroTests
{
    [Fact]
    public void A_linha_do_codigo_tem_espaco_em_cima()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var css = File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Ativos/css/telas/rec-documentos.css"));
        var regra = Regex.Match(css, @"\.dc-conferir\{[^}]*\}").Value;
        regra.Should().Contain("padding:var(--space-3) var(--space-6)");
    }
}
