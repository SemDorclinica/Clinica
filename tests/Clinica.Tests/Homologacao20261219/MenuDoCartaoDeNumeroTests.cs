using Bunit;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D168 (homologação do PR 108, 19/12/2026, F7.4): o menu ⋯ dos cartões de número não fechava com Esc nem com
/// clique fora, as setas rolavam a página, dois menus ficavam abertos juntos e, dentro do Histórico, o Esc fechava
/// o pop-out inteiro. Agora segue o MenuDeContexto: Esc e Tab fecham só o menu, o fundo transparente fecha no
/// clique fora, e as setas são do menu. E o ⋯ de "O que já saiu" (Receitas e documentos) fecha no Esc e no Tab.
/// </summary>
public sealed class MenuDoCartaoDeNumeroTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public MenuDoCartaoDeNumeroTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
        _ctx.Services.AddScoped<Notificacoes>();
    }

    [Fact]
    public async Task O_Esc_fecha_so_o_menu_e_nao_o_pop_out_em_que_o_cartao_esta()
    {
        var fechouOPopOut = 0;
        var tela = _ctx.Render(b =>
        {
            b.OpenComponent<Modal>(0);
            b.AddAttribute(1, nameof(Modal.Titulo), "Histórico");
            b.AddAttribute(2, nameof(Modal.AoFechar), EventCallback.Factory.Create(this, () => fechouOPopOut++));
            b.AddAttribute(3, nameof(Modal.ChildContent), (RenderFragment)(b2 =>
            {
                b2.OpenComponent<Kpi>(0);
                b2.AddAttribute(1, nameof(Kpi.Rotulo), "Produzido");
                b2.AddAttribute(2, nameof(Kpi.Valor), "R$ 1.234,00");
                b2.CloseComponent();
            }));
            b.CloseComponent();
        });

        tela.Find(".kpi-menu-botao").Click();
        tela.FindAll(".kpi-menu-lista").Should().ContainSingle();

        await tela.Find(".kpi-menu").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });

        tela.FindAll(".kpi-menu-lista").Should().BeEmpty("o Esc fecha o menu");
        fechouOPopOut.Should().Be(0, "o Esc do menu não leva o pop-out junto");
    }

    [Fact]
    public async Task O_clique_fora_e_o_Tab_fecham_e_as_setas_ficam_no_menu()
    {
        var kpi = _ctx.RenderComponent<Kpi>(p => p.Add(k => k.Rotulo, "Sessões").Add(k => k.Valor, "42"));

        kpi.Find(".kpi-menu-botao").Click();
        kpi.Find(".kpi-menu-lista").Should().NotBeNull();
        // O fundo transparente cobre a página: o clique fora (até no ⋯ de outro cartão) só fecha este menu.
        kpi.Find(".menu-contexto-fundo").Click();
        kpi.FindAll(".kpi-menu-lista").Should().BeEmpty();

        kpi.Find(".kpi-menu-botao").Click();
        await kpi.Find(".kpi-menu").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" });
        kpi.FindAll(".kpi-menu-lista").Should().ContainSingle("a seta anda no menu, não o fecha");
        kpi.Find(".kpi-menu").GetAttribute("blazor:onkeydown:preventdefault").Should().NotBeNull();
        await kpi.Find(".kpi-menu").KeyDownAsync(new KeyboardEventArgs { Key = "Tab" });
        kpi.FindAll(".kpi-menu-lista").Should().BeEmpty("o Tab fecha o menu");
    }

    [Fact]
    public void O_menu_de_O_que_ja_saiu_fecha_no_Esc_e_no_Tab()
    {
        var tela = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Telas/Recepcao/DocumentosDaRecepcao.razor"));
        tela.Should().Contain("<span class=\"rd-menu\" @onkeydown=\"TeclaNoMenu\">");
        tela.Should().Contain("role=\"menu\" aria-label=\"Ações de @linhaDoMenu.Folha.Numero\" style=\"@_estiloDoMenu\" @onkeydown=\"TeclaNoMenu\"");
        tela.Should().Contain("if (e.Key is \"Escape\" or \"Tab\") _menu = null;");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }

    public void Dispose() => _ctx.Dispose();

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
