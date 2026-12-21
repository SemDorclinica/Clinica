using Bunit;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261221;

/// <summary>
/// Homologação de 21/12/2026 (2ª rodada, Administração › Configurações): os formulários que as Configurações abrem
/// (Termos do procedimento, Campos do prontuário, O que a clínica atende por convênio) gravam SEM fechar. A marca
/// genérica do Modal — "algo foi digitado desde que abriu" — seguia acesa depois do Salvar, e acendia só de trocar o
/// convênio ou o procedimento na lista: o × e o Esc perguntavam "Descartar o que foi digitado?" e o F5 do navegador
/// avisava de alterações não salvas, sem nada a perder. Agora o formulário diz o que falta gravar (Modal.Alterado).
/// </summary>
public sealed class FormulariosDaClinicaSemFalsoNaoGravadoTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public FormulariosDaClinicaSemFalsoNaoGravadoTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddScoped<Dialogos>();
    }

    public void Dispose() => _ctx.Dispose();

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }

    private static string Ler(string relativo) => File.ReadAllText(Path.Combine(Raiz(), relativo));

    private IRenderedComponent<Modal> Modal(bool? alterado, Action fechou)
        => _ctx.RenderComponent<Modal>(p => p
            .Add(m => m.Titulo, "Termos do procedimento")
            .Add(m => m.Alterado, alterado)
            .Add(m => m.AoFechar, EventCallback.Factory.Create(this, fechou))
            .Add(m => m.ChildContent, (RenderFragment)(b =>
            {
                b.OpenElement(0, "select");
                b.AddAttribute(1, "class", "campo");
                b.CloseElement();
            })));

    [Fact]
    public async Task Com_o_formulario_dizendo_que_nada_falta_gravar_o_X_fecha_sem_perguntar()
    {
        var fechou = 0;
        var modal = Modal(alterado: false, () => fechou++);
        // Trocar o convênio (ou o procedimento) na lista dispara o change do corpo: antes, isso bastava para perguntar.
        await modal.Find("select.campo").ChangeAsync(new ChangeEventArgs { Value = "PETROBRAS" });
        await modal.InvokeAsync(() => modal.Instance.PedirParaFecharAsync());
        _ctx.Services.GetRequiredService<Dialogos>().Atual.Should().BeNull();
        fechou.Should().Be(1);
        modal.Find(".modal").GetAttribute("data-alterado").Should().Be("nao");
    }

    [Fact]
    public async Task Com_algo_por_gravar_o_X_pergunta_e_a_marca_do_navegador_acende()
    {
        var fechou = 0;
        var modal = Modal(alterado: true, () => fechou++);
        modal.Find(".modal").GetAttribute("data-alterado").Should().Be("sim");
        var pergunta = modal.InvokeAsync(() => modal.Instance.PedirParaFecharAsync());
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();
        dialogos.Atual!.Titulo.Should().Be("Descartar o que foi digitado?");
        dialogos.Responder(dialogos.Atual!, confirmou: false);
        await pergunta;
        fechou.Should().Be(0);
    }

    [Fact]
    public async Task Sem_o_formulario_dizer_vale_a_marca_generica_de_sempre()
    {
        var fechou = 0;
        var modal = Modal(alterado: null, () => fechou++);
        modal.Find(".modal").HasAttribute("data-alterado").Should().BeFalse();
        await modal.Find("select.campo").ChangeAsync(new ChangeEventArgs { Value = "x" });
        var pergunta = modal.InvokeAsync(() => modal.Instance.PedirParaFecharAsync());
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();
        dialogos.Atual!.Titulo.Should().Be("Descartar o que foi digitado?");
        dialogos.Responder(dialogos.Atual!, confirmou: true);
        await pergunta;
        fechou.Should().Be(1);
    }

    [Fact]
    public void O_termo_so_conta_como_alterado_quando_difere_do_gravado()
    {
        var gravado = new ModeloDocumento
        {
            Id = 3, Nome = "Termo do BSV", Titulo = null, Corpo = "Texto",
            Itens = [new ItemModelo { Ordem = 2, Descricao = "Jejum?" }, new ItemModelo { Ordem = 1, Descricao = "Alergias?" }]
        };
        AlteracoesDosFormulariosDaClinica.TermoAlterado("Termo do BSV", "", "Texto", ["Alergias?", "Jejum?"], "", gravado).Should().BeFalse();
        AlteracoesDosFormulariosDaClinica.TermoAlterado("Termo do BSV", "", "Texto mudado", ["Alergias?", "Jejum?"], "", gravado).Should().BeTrue();
        AlteracoesDosFormulariosDaClinica.TermoAlterado("Termo do BSV", "", "Texto", ["Jejum?", "Alergias?"], "", gravado).Should().BeTrue();
        // A declaração digitada e ainda não acrescentada se perderia: conta.
        AlteracoesDosFormulariosDaClinica.TermoAlterado("Termo do BSV", "", "Texto", ["Alergias?", "Jejum?"], "Medicações?", gravado).Should().BeTrue();
        // Termo novo: só o que foi escrito conta.
        AlteracoesDosFormulariosDaClinica.TermoAlterado("", "", "", [], null, null).Should().BeFalse();
        AlteracoesDosFormulariosDaClinica.TermoAlterado("Novo", "", "", [], null, null).Should().BeTrue();
    }

    [Fact]
    public void O_campo_so_conta_como_alterado_quando_difere_do_gravado_ou_do_novo_em_branco()
    {
        AlteracoesDosFormulariosDaClinica.CampoAlterado(null, TipoCampoPersonalizado.Texto, null, null, null, true, null).Should().BeFalse();
        AlteracoesDosFormulariosDaClinica.CampoAlterado("Nº de agulhas", TipoCampoPersonalizado.Texto, null, null, null, true, null).Should().BeTrue();
        var gravado = new CampoPersonalizadoProntuario { Id = 4, Rotulo = "Aparelho", Tipo = TipoCampoPersonalizado.Lista, Opcoes = "A\nB", Ativo = true };
        AlteracoesDosFormulariosDaClinica.CampoAlterado("Aparelho", TipoCampoPersonalizado.Lista, "A\nB", "", null, true, gravado).Should().BeFalse();
        AlteracoesDosFormulariosDaClinica.CampoAlterado("Aparelho", TipoCampoPersonalizado.Lista, "A\nB\nC", null, null, true, gravado).Should().BeTrue();
        AlteracoesDosFormulariosDaClinica.CampoAlterado("Aparelho", TipoCampoPersonalizado.Lista, "A\nB", null, null, false, gravado).Should().BeTrue();
    }

    [Fact]
    public void A_cobertura_so_conta_como_alterada_quando_difere_da_gravada()
    {
        AlteracoesDosFormulariosDaClinica.CoberturaAlterada([], [], "0", null).Should().BeFalse();
        AlteracoesDosFormulariosDaClinica.CoberturaAlterada(["ACUPUNTURA"], [], "0", null).Should().BeTrue();
        var gravada = new CoberturaDoConvenio(["ACUPUNTURA"], ["GERIATRIA", "PSIQUIATRIA"], 7);
        AlteracoesDosFormulariosDaClinica.CoberturaAlterada(["acupuntura"], ["PSIQUIATRIA", "GERIATRIA"], "7", gravada).Should().BeFalse();
        AlteracoesDosFormulariosDaClinica.CoberturaAlterada(["ACUPUNTURA"], ["GERIATRIA"], "7", gravada).Should().BeTrue();
        AlteracoesDosFormulariosDaClinica.CoberturaAlterada(["ACUPUNTURA"], ["GERIATRIA", "PSIQUIATRIA"], "8", gravada).Should().BeTrue();
        AlteracoesDosFormulariosDaClinica.CoberturaAlterada(["ACUPUNTURA"], ["GERIATRIA", "PSIQUIATRIA"], "", gravada).Should().BeTrue();
    }

    [Theory]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/ModelosTermoForm.razor")]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/CamposPersonalizadosForm.razor")]
    [InlineData("src/Clinica.Ui.Blazor/Formularios/Gestao/CoberturaDoConvenioForm.razor")]
    public void Os_formularios_que_gravam_sem_fechar_dizem_ao_Modal_o_que_falta_gravar(string arquivo)
        => Ler(arquivo).Should().Contain("Alterado=\"@NaoGravado\"");

    [Fact]
    public void O_navegador_da_gestao_le_a_marca_do_formulario()
    {
        var js = Ler("src/Clinica.Gestao.Web/wwwroot/gestao-web.js");
        js.Should().Contain("formularioAlterado.dataset.alterado === 'nao'");
        js.Should().Contain(".modal[data-alterado=\"sim\"]");
    }
}
