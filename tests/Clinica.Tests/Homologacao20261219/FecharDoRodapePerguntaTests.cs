using Bunit;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D162 (homologação do PR 108, 19/12/2026, F11.10): na prescrição de infusão, o Fechar do rodapé fechava sem
/// perguntar e a edição do Tempo se perdia; o × do mesmo formulário perguntava "Descartar o que foi digitado?".
/// Agora o Fechar do rodapé usa a mesma pergunta do Modal, e logo depois do Salvar rascunho fecha direto.
/// </summary>
public sealed class FecharDoRodapePerguntaTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public FecharDoRodapePerguntaTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddScoped<Dialogos>();
    }

    [Fact]
    public async Task Com_mudanca_o_fechar_pergunta_e_depois_de_gravar_fecha_direto()
    {
        var fechou = 0;
        var modal = _ctx.RenderComponent<Modal>(p => p
            .Add(m => m.Titulo, "Prescrição de infusão")
            .Add(m => m.AoFechar, EventCallback.Factory.Create(this, () => fechou++))
            .Add(m => m.ChildContent, (RenderFragment)(b =>
            {
                b.OpenElement(0, "input");
                b.AddAttribute(1, "class", "campo");
                b.CloseElement();
            })));
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();

        // O Tempo mudou de 30 para 40 min: fechar pergunta, e desistir mantém o formulário aberto.
        await modal.Find("input.campo").InputAsync(new ChangeEventArgs { Value = "40" });
        var pergunta = modal.InvokeAsync(() => modal.Instance.PedirParaFecharAsync());
        dialogos.Atual!.Titulo.Should().Be("Descartar o que foi digitado?");
        dialogos.Responder(dialogos.Atual!, confirmou: false);
        await pergunta;
        fechou.Should().Be(0);

        // O Salvar rascunho gravou: fechar logo depois não pergunta.
        await modal.InvokeAsync(() => modal.Instance.MarcarGravado());
        await modal.InvokeAsync(() => modal.Instance.PedirParaFecharAsync());
        dialogos.Atual.Should().BeNull();
        fechou.Should().Be(1);
    }

    [Fact]
    public void O_Fechar_do_rodape_da_prescricao_passa_pela_pergunta_do_Modal()
    {
        var form = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Formularios/Infusao/PrescricaoDeInfusaoForm.razor"));
        form.Should().Contain("<Modal @ref=\"_modal\"");
        form.Should().Contain("@onclick=\"FecharPeloRodapeAsync\">Fechar</button>");
        form.Should().NotContain("@onclick=\"FecharAsync\">Fechar</button>");
        form.Should().Contain("_modal.PedirParaFecharAsync()");
        form.Should().Contain("_modal?.MarcarGravado()");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }

    public void Dispose() => _ctx.Dispose();
}
