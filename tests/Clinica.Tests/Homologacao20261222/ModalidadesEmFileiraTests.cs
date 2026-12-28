using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// Marcar horário (22/12/2026): cinco modalidades em cinco linhas de largura inteira, mais uma observação alta, empurravam os
/// horários para fora da tela. Agora é uma fileira que quebra linha, sem perder o papel de rádio nem o foco à vista.
/// </summary>
public class ModalidadesEmFileiraTests
{
    private static string Razor => File.ReadAllText(Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor/Componentes/AtendimentoDoBalcao.razor"));

    [Fact]
    public void As_modalidades_quebram_linha_e_nao_ocupam_a_largura_inteira()
    {
        var css = ClassesSoCompactoTests.Css("telas/rec-atendimento.css");
        var fileira = Regex.Match(css, @"\.ra-modalidades\{(?<c>[^}]*)\}").Groups["c"].Value;
        fileira.Should().Contain("flex-wrap:wrap").And.NotContain("flex-direction:column");
        var botao = Regex.Match(css, @"\.ra-modalidade\{(?<c>[^}]*)\}").Groups["c"].Value;
        botao.Should().Contain("inline-flex").And.NotContain(";width:100%");
        css.Should().Contain(".ra-modalidade:focus-visible{outline:").And.Contain(".ra-modalidade.escolhida{border-color:var(--cor-familia);background:var(--fundo-familia)");
    }

    [Fact]
    public void O_papel_de_radio_continua_e_a_observacao_tem_duas_linhas()
    {
        Razor.Should().Contain("role=\"radiogroup\" aria-label=\"Modalidade\"")
            .And.Contain("role=\"radio\" aria-checked=\"@(escolhida ? \"true\" : \"false\")\"");
        Regex.IsMatch(Razor, "rows=\"2\"[^>]*@bind=\"_observacoes\"").Should().BeTrue();
        // O .campo comum impõe 72 px a todo textarea: sem isto as duas linhas viravam quase quatro.
        ClassesSoCompactoTests.Css("telas/rec-atendimento.css").Should().Contain(".ra-campos-mod textarea.campo{min-height:0}");
    }
}
