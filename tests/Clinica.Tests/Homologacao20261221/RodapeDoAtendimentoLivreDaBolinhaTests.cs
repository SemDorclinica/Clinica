using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261221;

/// <summary>
/// D190 (homologação do PR 112): na evolução da sessão, o rodapé preso (<c>.at-rodape</c>: o texto do rascunho,
/// Imprimir e Salvar e concluir sessão) ficava sob a bolinha do chat, que só subia acima do rodapé dos
/// formulários (<c>.modal-rodape</c>). Agora ele também ergue a bolinha, pelo mesmo <c>--chat-piso</c>, e a página
/// ganha a folga equivalente para o rodapé parar acima dela no fim da rolagem. O Modal compartilhado não muda.
/// As medidas (390, 641, 768, 1024, 1180, 1366 e 1920) se conferem na prévia e no reteste do Design: não há
/// navegador nos testes.
/// </summary>
public class RodapeDoAtendimentoLivreDaBolinhaTests
{
    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d!.FullName;
    }

    private static string Css(string nome) =>
        File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/telas", nome));

    private const string PisoLargo = "body:has(.at-rodape){--chat-piso:calc(var(--space-16) + var(--space-12) + var(--space-2))}";
    private const string FolgaLarga = "body:has(.chat-flutuante):has(.at-rodape) .pagina{padding-bottom:calc(var(--chat-piso) + 56px + var(--space-4))}";
    private const string PisoCelular = "body:has(.at-rodape){--chat-piso:calc(64px + 3 * var(--space-16) + env(safe-area-inset-bottom,0px))}";
    private const string FolgaCelular = "body:has(.chat-flutuante):has(.at-rodape) .pagina{padding-bottom:calc(3 * var(--space-16) + 56px + var(--space-4))}";

    [Fact]
    public void O_rodape_da_evolucao_ergue_a_bolinha_e_a_folga_da_pagina()
    {
        var chat = Css("chat-equipe.css");
        chat.Should().Contain(".chat-flutuante{position:fixed;right:var(--space-6);bottom:max(var(--space-6), var(--chat-piso, 0px));");
        chat.Should().Contain(PisoLargo);
        chat.Should().Contain(FolgaLarga);
        // A folga do rodapé vem depois da folga geral da bolinha (A40), que ela substitui nessa página.
        chat.IndexOf(FolgaLarga, StringComparison.Ordinal).Should()
            .BeGreaterThan(chat.IndexOf("body:has(.chat-flutuante) .pagina{padding-bottom:", StringComparison.Ordinal));
        // O piso do formulário continua o mesmo: o Modal compartilhado não muda.
        chat.Should().Contain("body:has(.modal-rodape){--chat-piso:calc(var(--space-16) + var(--space-6))}");
    }

    [Fact]
    public void No_celular_o_piso_do_rodape_vale_depois_do_piso_da_barra_das_areas()
    {
        var chat = Css("chat-equipe.css");
        var celular = chat.IndexOf("@media (max-width:640px){", StringComparison.Ordinal);
        celular.Should().BeGreaterThan(chat.IndexOf(PisoLargo, StringComparison.Ordinal),
            "a regra do celular tem a mesma especificidade da larga e só vence vindo depois");
        var bloco = chat[celular..chat.IndexOf("\n}", celular, StringComparison.Ordinal)];
        bloco.Should().Contain(":root{--chat-piso:calc(64px + var(--space-4) + env(safe-area-inset-bottom,0px))}");
        bloco.Should().Contain(PisoCelular);
        bloco.Should().Contain(FolgaCelular);
    }

    /// <summary>
    /// D262: em janela larga a folha do atendimento termina acima da faixa da bolinha e o rodapé já fica livre. Erguer a
    /// bolinha e somar a folga (D190) tirava 120 px do texto da evolução. A posição arrastada não sai da faixa.
    /// </summary>
    [Fact]
    public void Na_folha_em_janela_larga_a_bolinha_volta_ao_canto_e_a_evolucao_recupera_a_altura()
    {
        var chat = Css("chat-equipe.css");
        const string medida = "@media (min-width:901px) and (min-height:500px){";
        var inicio = chat.IndexOf(medida, StringComparison.Ordinal);
        inicio.Should().BeGreaterThan(chat.IndexOf(FolgaLarga, StringComparison.Ordinal), "a regra da folha só vence vindo depois");
        var bloco = chat[inicio..chat.IndexOf("\n}", inicio, StringComparison.Ordinal)];
        // Com um formulário aberto por cima, o rodapé dele continua mandando.
        bloco.Should().Contain("body:has(.na-folha .at-rodape):not(:has(.modal-rodape)){--chat-piso:0px}");
        bloco.Should().Contain("body:has(.chat-flutuante):has(.at-rodape) .pagina.na-folha{padding-bottom:calc(var(--space-6) + 56px + var(--space-4))}");
        bloco.Should().Contain("body:has(.na-folha .at-rodape) .chat-flutuante{--chat-teto:var(--space-6)}");
    }

    [Fact]
    public void O_rodape_que_ergue_a_bolinha_e_o_preso_da_secao_atendimento()
    {
        Css("atendimento.css").Should().Contain(".at-rodape{position:sticky;bottom:0;");
        File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Componentes/SecoesDoPaciente/SecaoAtendimento.razor"))
            .Should().Contain("<div class=\"at-rodape\">");
    }
}
