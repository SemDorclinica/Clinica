using Clinica.Application.Modelos;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D43 (homologação 19/12/2026, caso F10.1): no Marcar, a frase do profissional vazio citava um campo
/// "Quem atende" que a tela chama de Profissional; a duração "abc" não entrava no "Falta: …" do botão;
/// e "1430" digitado deixava o botão sem hora até sair do campo.
/// </summary>
public class MarcarFalaComOsNomesDaTelaTests
{
    [Fact]
    public void A_frase_do_profissional_vazio_usa_o_nome_do_campo_da_tela()
    {
        AtendimentoDoBalcaoNaTela.SemProfissionalNaMarcacao.Should().Contain("\"Profissional\"")
            .And.NotContain("\"Quem atende\"");
    }

    [Fact]
    public void Duracao_invalida_entra_no_falta_do_botao_logo_depois_da_hora()
    {
        var falta = Falta(marcar: true, duracaoInvalida: true);
        falta.Should().NotBeNull();
        falta!.Onde.Should().Be(OndeFalta.Hora);
        falta.Botao.Should().Be("Falta: a duração em minutos");
        falta.Mensagem.Should().Be(AtendimentoDoBalcaoNaTela.RecusaDuracao);
        // No lançar não há campo de duração: nada a dizer.
        Falta(marcar: false, duracaoInvalida: true).Should().BeNull();
        Falta(marcar: true, duracaoInvalida: false).Should().BeNull();
    }

    [Theory]
    [InlineData("1430")]
    [InlineData("14h30")]
    [InlineData("14:30")]
    public void O_botao_mostra_a_hora_enquanto_se_digita(string digitado)
    {
        AtendimentoDoBalcaoNaTela.QuandoPorExtenso(new DateOnly(2026, 12, 19), digitado).Should().EndWith("às 14:30");
    }

    // D72 (F11.0): trocando o profissional, a caixa Especialidade da consulta mostrava outra (Acupuntura) e o
    // resumo e a gravação diziam Psicologia. A caixa é refeita quando as opções mudam.
    [Fact]
    public void A_caixa_Especialidade_e_refeita_quando_as_opcoes_mudam()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        var razor = File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Componentes/AtendimentoDoBalcao.razor"));
        razor.Should().Contain("<select @key=\"ChaveDasEspecialidades\" class=\"campo\" value=\"@(_especialidade?.Codigo ?? \"\")\" @onchange=\"TrocarEspecialidade\">")
            .And.Contain("private string ChaveDasEspecialidades => string.Join(\",\", _especialidades.Select(e => e.Codigo));");
    }

    private static PendenciaDoBalcao? Falta(bool marcar, bool duracaoInvalida)
        => AtendimentoDoBalcaoNaTela.OQueFalta(marcar, precisaResponderForma: false, temModalidade: true,
            consultaSemEspecialidade: false, infertilidadeSemGuia: false, horaValida: true, semProfissional: false,
            preventivoSemVaga: false, travado: false, duracaoInvalida: duracaoInvalida);
}
