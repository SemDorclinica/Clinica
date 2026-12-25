using Clinica.Tests.Homologacao20261222;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D265 (homologação do PR 112): em Preço da sessão, a 768, Editar e a lixeira só apareciam rolando a tabela para o
/// lado. Até 900 px a linha fica em dois andares (<c>tabela-media so-estreita</c>, D218), com as ações em cima.
/// </summary>
public class AcoesDosPrecosAVistaTests
{
    private static string Ler(string arquivo) =>
        File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor", arquivo));

    [Fact]
    public void A_tabela_de_precos_usa_a_linha_em_dois_andares_na_janela_estreita() =>
        Ler("Telas/Particular/PrecosDoParticular.razor").Should().Contain("<div class=\"tabela-rolagem tabela-media so-estreita\">");

    [Fact]
    public void A_vigencia_e_a_situacao_dividem_as_colunas_do_andar_de_baixo() =>
        Ler("Ativos/css/telas/precos-particular.css").Should().Contain(
            "table.lista.precos-particular-tabela > tbody > tr > td:is(:nth-child(4),:nth-child(6)){grid-column:span 3}");
}
