using System.Text.RegularExpressions;
using Bunit;
using Clinica.Tests.Homologacao20261222;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D276 (homologação do PR 112): o Cancelar e o Fechar do rodapé dos formulários jogavam fora o que foi digitado sem
/// perguntar, enquanto o × e o Esc da mesma janela perguntavam. O botão comum <see cref="FecharDoFormulario"/> chama a
/// pergunta do <see cref="Modal"/>, e a varredura reprova o formulário novo que volte a fechar direto.
/// </summary>
public sealed class FecharDoFormularioTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public FecharDoFormularioTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddScoped<Dialogos>();
    }

    public void Dispose() => _ctx.Dispose();

    /// <summary>
    /// Quem pode fechar direto, e por quê. Entra aqui só o formulário em que fechar não perde nada ou que já pergunta
    /// sozinho; o que não tem nada a gravar (busca, escolha) diz <c>Alterado="false"</c> no Modal e não precisa da lista.
    /// </summary>
    private static readonly Dictionary<string, string> FechaDiretoPorque = new()
    {
        ["Formularios/Atendimento/DetalheDaSessaoForm"] = "escreve no rascunho da sessão, que continua na página",
        ["Formularios/Atendimento/MapaCorporalForm"] = "escreve no rascunho da sessão, que continua na página",
        ["Componentes/SecoesDoPaciente/Enfermagem/ConsultaDeEnfermagemForm"] = "escreve no rascunho da passagem, que continua na página",
        ["Formularios/Faturamento/ConvenioForm"] = "o que muda fica na página de convênios até gravar",
        ["Formularios/Faturamento/RegrasFamiliaForm"] = "o que muda fica na página de convênios até gravar",
        ["Formularios/Assinatura/EscolherCertificadoForm"] = "só interrompe a busca do certificado; a senha não é guardada",
        ["Componentes/SecoesDoPaciente/Atendimento/HistoricoDaConsulta"] = "só leitura: o campo é a busca do histórico",
        ["Formularios/Documentos/DocumentoForm"] = "o fechar dele já pergunta (D13)",
        ["Formularios/Recepcao/HorariosDeAtendimentoForm"] = "o fechar dele já pergunta (PerguntaAoFechar)",
    };

    private static readonly Regex Campo = new(
        @"<(input|textarea|select|CampoDe\w+|CampoCom\w+|Escolha(?:De|Da|Do)\w+|SeletorDe\w+|EditorTexto\w*|BuscaDe\w+)\b");

    [Fact]
    public void Formulario_com_campo_de_digitar_nao_fecha_direto_pelo_rodape()
    {
        var pasta = Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor");
        var janelas = 0;
        var diretos = new List<string>();
        foreach (var arquivo in Directory.EnumerateFiles(pasta, "*.razor", SearchOption.AllDirectories))
        {
            var nome = Path.GetRelativePath(pasta, arquivo).Replace('\\', '/')[..^".razor".Length];
            if (nome.StartsWith("obj/", StringComparison.Ordinal) || nome == "Componentes/Modal") continue;
            foreach (var janela in Janelas(File.ReadAllText(arquivo)))
            {
                janelas++;
                if (FechaDireto(janela) && !FechaDiretoPorque.ContainsKey(nome)) diretos.Add(nome);
            }
        }

        janelas.Should().BeGreaterThan(100, "a varredura precisa ler as janelas de verdade");
        diretos.Should().BeEmpty("o rodapé do formulário usa <FecharDoFormulario Janela=\"_modal\">, que pergunta antes de descartar");
    }

    [Fact]
    public void A_lista_de_quem_fecha_direto_nao_guarda_formulario_que_ja_mudou()
    {
        var pasta = Path.Combine(ClassesSoCompactoTests.Raiz(), "src/Clinica.Ui.Blazor");
        foreach (var nome in FechaDiretoPorque.Keys)
        {
            var arquivo = Path.Combine(pasta, nome + ".razor");
            File.Exists(arquivo).Should().BeTrue($"{nome} está na lista");
            Janelas(File.ReadAllText(arquivo)).Any(FechaDireto).Should().BeTrue($"{nome} não fecha mais direto: tire da lista");
        }
    }

    [Theory]
    [InlineData("<Modal AoFechar=\"AoFechar\"><ChildContent><input /></ChildContent><Rodape><button @onclick=\"AoFechar\">Cancelar</button></Rodape>", true)]
    [InlineData("<Modal AoFechar=\"FecharAsync\"><ChildContent><textarea /></ChildContent><Rodape><button @onclick=\"() => FecharAsync()\">Fechar</button></Rodape>", true)]
    [InlineData("<Modal AoFechar=\"AoFechar\"><ChildContent><input /></ChildContent><Rodape><button @onclick=\"() => AoFechar.InvokeAsync()\">Fechar</button></Rodape>", true)]
    [InlineData("<Modal @ref=\"_modal\" AoFechar=\"AoFechar\"><ChildContent><input /></ChildContent><Rodape><FecharDoFormulario Janela=\"_modal\">Cancelar</FecharDoFormulario></Rodape>", false)]
    [InlineData("<Modal AoFechar=\"AoFechar\" Alterado=\"false\"><ChildContent><input /></ChildContent><Rodape><button @onclick=\"AoFechar\">Fechar</button></Rodape>", false)]
    [InlineData("<Modal AoFechar=\"AoFechar\"><ChildContent><p>Só leitura</p></ChildContent><Rodape><button @onclick=\"AoFechar\">Fechar</button></Rodape>", false)]
    public void A_varredura_reconhece_o_rodape_que_fecha_direto(string janela, bool direto) => FechaDireto(janela).Should().Be(direto);

    [Fact]
    public async Task Com_algo_digitado_o_botao_pergunta_e_desistir_mantem_o_formulario()
    {
        var (form, fechou) = Formulario();
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();
        await form.Find("input.campo").InputAsync(new ChangeEventArgs { Value = "R$ 180,00" });

        var clique = form.Find("footer button").ClickAsync(new());
        dialogos.Atual!.Titulo.Should().Be("Descartar o que foi digitado?");
        dialogos.Responder(dialogos.Atual!, confirmou: false);
        await clique;
        fechou().Should().Be(0);

        clique = form.Find("footer button").ClickAsync(new());
        dialogos.Responder(dialogos.Atual!, confirmou: true);
        await clique;
        fechou().Should().Be(1);
    }

    [Fact]
    public async Task Sem_nada_digitado_ou_depois_de_gravar_o_botao_fecha_direto()
    {
        var (form, fechou) = Formulario();
        var dialogos = _ctx.Services.GetRequiredService<Dialogos>();
        await form.Find("footer button").ClickAsync(new());
        dialogos.Atual.Should().BeNull();
        fechou().Should().Be(1);

        await form.Find("input.campo").InputAsync(new ChangeEventArgs { Value = "R$ 180,00" });
        await form.InvokeAsync(() => form.FindComponent<Modal>().Instance.MarcarGravado());
        await form.Find("footer button").ClickAsync(new());
        dialogos.Atual.Should().BeNull();
        fechou().Should().Be(2);
    }

    [Fact]
    public void O_botao_repassa_a_classe_e_os_atributos()
    {
        var botao = _ctx.RenderComponent<FecharDoFormulario>(p => p
            .Add(b => b.Classe, "botao primario")
            .AddUnmatched("disabled", true)
            .AddUnmatched("data-fechar", "")
            .AddChildContent("Voltar para a lista")).Find("button");
        botao.GetAttribute("type").Should().Be("button");
        botao.ClassName.Should().Be("botao primario");
        botao.HasAttribute("disabled").Should().BeTrue();
        botao.HasAttribute("data-fechar").Should().BeTrue();
        botao.TextContent.Should().Be("Voltar para a lista");
    }

    /// <summary>Um formulário de verdade: o Modal com @ref, o campo no miolo e o botão comum no rodapé.</summary>
    private (IRenderedComponent<FormularioDeTeste> Form, Func<int> Fechou) Formulario()
    {
        var vezes = 0;
        var form = _ctx.RenderComponent<FormularioDeTeste>(p => p.Add(f => f.AoFechar, EventCallback.Factory.Create(this, () => vezes++)));
        return (form, () => vezes);
    }

    private sealed class FormularioDeTeste : ComponentBase
    {
        [Parameter] public EventCallback AoFechar { get; set; }
        private Modal? _modal;

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder b)
        {
            b.OpenComponent<Modal>(0);
            b.AddAttribute(1, nameof(Modal.Titulo), "Novo lançamento");
            b.AddAttribute(2, nameof(Modal.AoFechar), AoFechar);
            b.AddAttribute(3, nameof(Modal.ChildContent), (RenderFragment)(c =>
            {
                c.OpenElement(0, "input");
                c.AddAttribute(1, "class", "campo");
                c.CloseElement();
            }));
            b.AddAttribute(4, nameof(Modal.Rodape), (RenderFragment)(r =>
            {
                r.OpenComponent<FecharDoFormulario>(0);
                r.AddAttribute(1, nameof(FecharDoFormulario.Janela), _modal);
                r.AddAttribute(2, nameof(FecharDoFormulario.ChildContent), (RenderFragment)(t => t.AddContent(0, "Cancelar")));
                r.CloseComponent();
            }));
            b.AddComponentReferenceCapture(5, m => _modal = (Modal)m);
            b.CloseComponent();
        }
    }

    // ---------- a leitura do .razor ----------

    private static IEnumerable<string> Janelas(string razor)
    {
        foreach (Match m in Regex.Matches(razor, @"<Modal(?=[\s>])"))
        {
            var fim = razor.IndexOf("</Modal>", m.Index, StringComparison.Ordinal);
            if (fim > 0) yield return razor[m.Index..fim];
        }
    }

    private static bool FechaDireto(string janela)
    {
        var abertura = Abertura(janela);
        if (abertura.Contains(" Alterado=\"false\"", StringComparison.Ordinal)) return false;
        var fechar = Regex.Match(abertura, @"\bAoFechar=""@?([^""]*)""").Groups[1].Value;
        var rodape = Regex.Match(janela, @"<Rodape>(.*?)</Rodape>", RegexOptions.Singleline);
        if (fechar.Length == 0 || !rodape.Success) return false;
        var corpo = Regex.Replace(janela[abertura.Length..].Replace(rodape.Value, string.Empty), @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);
        if (!Campo.IsMatch(corpo)) return false;
        var direto = new Regex($@"@onclick=""@?(\(\) => )?{Regex.Escape(fechar)}(\(\)|\.InvokeAsync\(\))?""");
        return direto.IsMatch(rodape.Groups[1].Value);
    }

    /// <summary>A tag de abertura do Modal; o &gt; dentro de aspas não a encerra.</summary>
    private static string Abertura(string janela)
    {
        var aspas = false;
        for (var i = 0; i < janela.Length; i++)
        {
            if (janela[i] == '"') aspas = !aspas;
            else if (janela[i] == '>' && !aspas) return janela[..(i + 1)];
        }
        return janela;
    }
}
