using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D9 (homologação 18/12/2026, Agenda sem o menu v2 a 1280): a bolinha do chat (56 px, a <c>--space-6</c> da
/// borda) cobria o ⋯ da linha parada no canto de baixo. Sem a v2, a página da Agenda do dia reserva a coluna
/// dela à direita; com a v2 vale a reserva que a v2 já faz em toda página. O leiaute em si se confere na
/// homologação a 1280 e 1366 (não há navegador nos testes).
/// </summary>
public class AgendaLivreDaBolinhaTests
{
    private static string Css(string nome)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Ativos/css/telas", nome));
    }

    [Fact]
    public void Sem_a_v2_a_agenda_do_dia_reserva_a_coluna_da_bolinha()
    {
        var chat = Css("chat-equipe.css");
        chat.Should().Contain(".chat-flutuante{position:fixed;right:var(--space-6);");
        chat.Should().Contain(".chat-bola{position:relative;width:56px;height:56px;");
        chat.Should().Contain("body:not(:has(.navegacao-v2)):has(.chat-flutuante) .pagina.acao-na-borda:not(.embutida){padding-right:calc(var(--space-6) + 56px + var(--space-2))}");
    }

    // D194 (homologação do PR 112): a 768 e a 1024 a reserva tirava 88 px da tabela e cortava a coluna Ações. A reserva vale
    // a partir de 1136 px; abaixo disso o cartão tem até 1072 px e a linha fica em dois andares, com as ações à esquerda.
    [Fact]
    public void Na_janela_media_a_linha_da_agenda_fica_em_dois_andares_sem_a_reserva()
    {
        Css("chat-equipe.css").Should().Contain("@media (min-width:1136px){body:not(:has(.navegacao-v2)):has(.chat-flutuante) .pagina.acao-na-borda:not(.embutida){padding-right:");
        var dia = Css("rec-dia.css");
        dia.Should().Contain("@media (min-width:641px){@container (max-width:1072px){");
        dia.Should().Contain(".rd-tabela.lista > tbody > tr > td.rd-col-acoes{grid-column:2 / -1;");
    }

    [Fact]
    public void A_pagina_da_agenda_do_dia_e_a_que_ganha_a_reserva()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        File.ReadAllText(Path.Combine(d!.FullName, "src/Clinica.Ui.Blazor/Telas/Recepcao/AgendaDoDia.razor"))
            .Should().Contain("<div class=\"pagina rec-dia acao-na-borda ");
    }
}
