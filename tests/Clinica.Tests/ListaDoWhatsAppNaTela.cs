using AngleSharp.Dom;
using Bunit;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>
/// A lista da CAIXA ÚNICA (dez/2026) nos testes de tela: uma lista só, sem abas. A conversa resolvida ou encerrada
/// pelo CRM sai da lista e volta pela busca, como no WhatsApp; o teste faz o mesmo caminho da secretária.
/// </summary>
internal static class ListaDoWhatsAppNaTela
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Põe à vista a linha de quem tem o <paramref name="texto"/>: se ela não está na lista, a busca pelo texto a traz.
    /// Fora do <c>Clicar</c>: a busca digita e espera, e esperar dentro do passo do renderizador não termina.
    /// </summary>
    public static void Mostrar(IRenderedFragment tela, string texto)
    {
        if (Visivel(tela, texto)) return;
        tela.Digitar(() => tela.Find(".wa-filtros input[type=search]"), texto);
        tela.WaitForAssertion(() => Visivel(tela, texto).Should().BeTrue($"a busca por \"{texto}\" acha a conversa"), Prazo);
    }

    /// <summary>A linha de quem tem o <paramref name="texto"/>, já à vista (<see cref="Mostrar"/>).</summary>
    public static IElement Linha(IRenderedFragment tela, string texto)
        => tela.FindAll(".wa-linha").First(e => e.TextContent.Contains(texto, StringComparison.Ordinal));

    /// <summary>Mostra e abre a conversa (o clique acha a linha no mesmo passo do renderizador).</summary>
    public static void Abrir(IRenderedFragment tela, string texto)
    {
        Mostrar(tela, texto);
        tela.Clicar(() => Linha(tela, texto));
    }

    private static bool Visivel(IRenderedFragment tela, string texto)
        => tela.FindAll(".wa-linha").Any(e => e.TextContent.Contains(texto, StringComparison.Ordinal));
}
