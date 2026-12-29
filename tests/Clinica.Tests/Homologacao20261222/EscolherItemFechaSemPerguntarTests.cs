using Bunit;
using Clinica.Application.Servicos;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// D219 (homologação de 21/12/2026): em Movimentos › Lançar movimento, a janela Escolher o item só aponta um item e não
/// grava nada, mas o Esc perguntava "Descartar o que foi digitado?" com o botão vermelho. Agora ela fecha direto.
/// </summary>
public sealed class EscolherItemFechaSemPerguntarTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public EscolherItemFechaSemPerguntarTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddScoped<Dialogos>();
    }

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public async Task Com_o_item_escolhido_o_Esc_fecha_sem_perguntar()
    {
        var fechou = 0;
        var form = _ctx.RenderComponent<EscolherItemEstoqueForm>(p => p
            .Add(f => f.Titulo, "Lançar movimento")
            .Add(f => f.Itens, new[]
            {
                new SaldoItemEstoque(1, "Agulha 25x30", "un", 40m, 10m, true, 0.35m) { TextoBusca = "agulha 25x30" },
                new SaldoItemEstoque(2, "Soro 250 ml", "un", 12m, 5m, true, 4.10m) { TextoBusca = "soro 250 ml" }
            })
            .Add(f => f.AoFechar, () => fechou++));

        // A busca digitada e o item escolhido são o que acendia a marca genérica do Modal.
        await form.Find(".busca input").InputAsync(new ChangeEventArgs { Value = "agulha" });
        await form.Find("select.campo").ChangeAsync(new ChangeEventArgs { Value = "1" });
        form.Find(".modal-rodape .botao.primario").HasAttribute("disabled").Should().BeFalse();

        await form.Find(".modal-fundo").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });

        _ctx.Services.GetRequiredService<Dialogos>().Atual.Should().BeNull();
        fechou.Should().Be(1);
    }
}
