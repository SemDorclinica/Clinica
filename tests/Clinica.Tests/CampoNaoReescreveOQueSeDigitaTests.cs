#pragma warning disable BL0006 // Os tipos de RenderTree são o que o servidor manda ao navegador, e é isso que se confere aqui.
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using Bunit;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Formularios.Infusao;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// D238 (homologação do PR 112, 23/12/2026): em Valores do repasse, "157,30" digitado no ritmo comum virava "7,30" e podia
/// ser gravado. O campo se redesenhava com o texto de ANTES, que a tela ainda não tinha devolvido, e o servidor mandava
/// escrever no campo o que o navegador já tinha passado. O bUnit só vê o fim do desenho, onde o texto está certo; por isso
/// aqui se conta o que o servidor MANDA escrever: enquanto a pessoa digita, nada.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class CampoNaoReescreveOQueSeDigitaTests : IDisposable
{
    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly TestContext _ctx = new();

    public CampoNaoReescreveOQueSeDigitaTests()
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = new("pt-BR");
        _conexao.Open();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d => d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>)
                     || d.ServiceType == typeof(DbContextOptions) || d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conexao));
        _ctx.Services.AddTelasBlazor();
        using var escopo = _ctx.Services.CreateScope();
        escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>().Database.EnsureCreated();
        new SessaoUsuario().Entrar(new UsuarioSistema { Nome = "Gestão fictícia", Login = "gestao.digita", Perfil = PerfilAcesso.Gerente, Ativo = true });
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
        _conexao.Dispose();
    }

    [Theory]
    [InlineData("157,30")]
    [InlineData("1234,56")]
    public async Task No_valor_do_repasse_o_servidor_nao_escreve_no_campo_enquanto_se_digita(string valor)
    {
        await using var navegador = new Navegador(_ctx.Services);
        await navegador.MontarAsync<ValorDoRepasseForm>(new()
        {
            [nameof(ValorDoRepasseForm.ProfissionalId)] = 1, [nameof(ValorDoRepasseForm.Profissional)] = "Dr. Marcos Fictício",
            [nameof(ValorDoRepasseForm.Tipo)] = TipoCodigo.Acupuntura, [nameof(ValorDoRepasseForm.Mes)] = new DateOnly(2026, 12, 1),
            [nameof(ValorDoRepasseForm.Regras)] = new List<RegraRepasse>()
        });

        (await navegador.DigitarAsync("Valor padrão", valor)).Should().BeEmpty();
    }

    [Fact]
    public async Task O_valor_ou_percentual_so_e_reescrito_para_tirar_o_sinal_de_porcento()
    {
        await using var navegador = new Navegador(_ctx.Services);
        var pai = await navegador.MontarAsync<Pai>(Com(p => Campo<ValorOuPercentual>(p, nameof(ValorOuPercentual.Texto), ("Rotulo", "Valor"))));

        (await navegador.DigitarAsync("Valor", "37,5")).Should().BeEmpty();
        pai.Texto.Should().Be("37,5");

        (await navegador.DigitarAsync("Valor", "%", depoisDe: "37,5")).Should().OnlyContain(v => v == "37,5");
        pai.Texto.Should().Be("37,5");
    }

    [Fact]
    public async Task A_maquininha_e_a_bandeira_em_texto_livre_nao_perdem_letra_nem_o_espaco()
    {
        await using var navegador = new Navegador(_ctx.Services);
        var pai = await navegador.MontarAsync<Pai>(Com(p => Campo<EscolhaDaMaquininha>(p, nameof(EscolhaDaMaquininha.Adquirente))));
        (await navegador.DigitarAsync(0, "Cielo Loja 2")).Should().BeEmpty();
        pai.Texto.Should().Be("Cielo Loja 2");

        await using var outro = new Navegador(_ctx.Services);
        pai = await outro.MontarAsync<Pai>(Com(p => Campo<EscolhaDaMaquininha>(p, nameof(EscolhaDaMaquininha.Bandeira))));
        (await outro.DigitarAsync(1, "Visa Electron")).Should().BeEmpty();
        pai.Texto.Should().Be("Visa Electron");
    }

    [Fact]
    public async Task O_motivo_da_diferenca_nao_perde_letra()
    {
        await using var navegador = new Navegador(_ctx.Services);
        var pai = await navegador.MontarAsync<Pai>(Com(p => Campo<DestinoDaDiferencaCampo>(p, nameof(DestinoDaDiferencaCampo.Motivo), ("Glosa", true))));

        (await navegador.DigitarAsync("Motivo da diferença", "Sessão negada")).Should().BeEmpty();
        pai.Texto.Should().Be("Sessão negada");
    }

    [Fact]
    public async Task O_medicamento_da_prescricao_nao_perde_letra()
    {
        await using var navegador = new Navegador(_ctx.Services);
        var pai = await navegador.MontarAsync<Pai>(Com(p => Campo<BuscaDeMedicamento>(p, nameof(BuscaDeMedicamento.Texto))));

        (await navegador.DigitarAsync("Medicamento", "Vitamina C 500 mg")).Should().BeEmpty();
        pai.Texto.Should().Be("Vitamina C 500 mg");
    }

    [Fact]
    public async Task Quando_a_tela_muda_o_texto_o_campo_acompanha()
    {
        await using var navegador = new Navegador(_ctx.Services);
        var pai = await navegador.MontarAsync<Pai>(Com(p => Campo<ValorOuPercentual>(p, nameof(ValorOuPercentual.Texto), ("Rotulo", "Valor"))));
        await navegador.DigitarAsync("Valor", "65,00");

        // Como depois do Adicionar: a tela limpa o campo, e o mesmo valor digitado de novo volta a valer.
        (await navegador.TrocarAsync(() => pai.Mudar(null))).Should().ContainSingle().Which.Should().BeNullOrEmpty();
        (await navegador.DigitarAsync("Valor", "65,00")).Should().BeEmpty();
        (await navegador.TrocarAsync(() => pai.Mudar("80,00"))).Should().Equal("80,00");
        (await navegador.TrocarAsync(() => pai.Mudar("65,00"))).Should().Equal("65,00");
    }

    /// <summary>
    /// A regra para a próxima peça: campo que grava a cada tecla não lê o texto direto de um <c>[Parameter]</c>. Ou a peça é
    /// dona do texto, ou o guarda num <see cref="TextoDoCampo"/>.
    /// </summary>
    [Fact]
    public void Nenhum_campo_de_digitar_le_o_texto_direto_do_parametro()
    {
        var parametro = new Regex(@"\[Parameter[^\]]*\]\s*public\s+[\w<>?.]+\s+(\w+)\s*\{");
        var ligacao = new Regex(@"@bind(?::get)?=""@?(\w+)""[^\n]*?@bind:event=""oninput""");
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "Clinica.sln"))) raiz = raiz.Parent;

        var achados = Directory.EnumerateFiles(Path.Combine(raiz!.FullName, "src"), "*.razor", SearchOption.AllDirectories)
            .Select(f => (Arquivo: Path.GetFileName(f), Texto: File.ReadAllText(f)))
            .SelectMany(f =>
            {
                var parametros = parametro.Matches(f.Texto).Select(m => m.Groups[1].Value).ToHashSet();
                return ligacao.Matches(f.Texto).Where(m => parametros.Contains(m.Groups[1].Value)).Select(m => $"{f.Arquivo}: {m.Groups[1].Value}");
            });

        achados.Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------- apoio

    private static Dictionary<string, object?> Com(Func<Pai, RenderFragment> corpo) => new() { [nameof(Pai.Corpo)] = corpo };

    /// <summary>A peça ligada ao texto da tela, como o <c>@bind-Texto</c> liga.</summary>
    private static RenderFragment Campo<T>(Pai pai, string texto, params (string Nome, object Valor)[] outros) where T : IComponent => b =>
    {
        b.OpenComponent<T>(0);
        b.AddAttribute(1, texto, pai.Texto);
        b.AddAttribute(2, texto + "Changed", EventCallback.Factory.Create<string?>(pai, v => pai.Texto = v));
        foreach (var (nome, valor) in outros) b.AddAttribute(3, nome, valor);
        b.CloseComponent();
    };

    /// <summary>A tela dona do texto, com a peça dentro da moldura das janelas (Modal), como nos formulários.</summary>
    private sealed class Pai : ComponentBase
    {
        [Parameter] public Func<Pai, RenderFragment> Corpo { get; set; } = null!;
        public string? Texto { get; set; }

        public void Mudar(string? texto)
        {
            Texto = texto;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            b.OpenComponent<Modal>(0);
            b.AddAttribute(1, nameof(Modal.Titulo), "Janela");
            b.AddAttribute(2, nameof(Modal.ChildContent), Corpo(this));
            b.CloseComponent();
        }
    }

    /// <summary>O outro lado da linha: digita como o navegador (com o texto do campo no evento) e anota o que o servidor manda escrever.</summary>
    private sealed class Navegador(IServiceProvider servicos) : Renderer(servicos, NullLoggerFactory.Instance), IAsyncDisposable
    {
        private readonly List<string?> _escritas = new();
        private int _raiz;

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task<T> MontarAsync<T>(Dictionary<string, object?> parametros) where T : IComponent
            => Dispatcher.InvokeAsync(async () =>
            {
                var peca = (T)InstantiateComponent(typeof(T));
                _raiz = AssignRootComponentId(peca);
                await RenderRootComponentAsync(_raiz, ParameterView.FromDictionary(parametros));
                return peca;
            });

        public Task<List<string?>> DigitarAsync(string rotulo, string texto, string depoisDe = "")
            => DigitarAsync(c => c.Rotulo == rotulo, texto, depoisDe);

        /// <summary>O campo pela ordem na tela, para o que tem o nome no rótulo de fora.</summary>
        public Task<List<string?>> DigitarAsync(int ordem, string texto)
            => DigitarAsync(c => c.Ordem == ordem, texto, "");

        private Task<List<string?>> DigitarAsync(Func<CampoNaTela, bool> qual, string texto, string depoisDe)
            => Dispatcher.InvokeAsync(async () =>
            {
                _escritas.Clear();
                for (var i = 1; i <= texto.Length; i++)
                {
                    var noCampo = depoisDe + texto[..i];
                    var campo = Campos().Single(qual);
                    await DispatchEventAsync(campo.Evento, new EventFieldInfo { ComponentId = campo.Componente, FieldValue = noCampo },
                        new ChangeEventArgs { Value = noCampo });
                }
                return _escritas.ToList();
            });

        public Task<List<string?>> TrocarAsync(Action acao)
            => Dispatcher.InvokeAsync(() =>
            {
                _escritas.Clear();
                acao();
                return _escritas.ToList();
            });

        private sealed record CampoNaTela(int Ordem, int Componente, ulong Evento, string? Rotulo);

        private List<CampoNaTela> Campos()
        {
            var achados = new List<CampoNaTela>();
            Andar(_raiz);
            return achados;

            void Andar(int componente)
            {
                var quadros = GetCurrentRenderTreeFrames(componente);
                for (var i = 0; i < quadros.Count; i++)
                {
                    ref var q = ref quadros.Array[i];
                    if (q.FrameType == RenderTreeFrameType.Component) Andar(q.ComponentId);
                    else if (q.FrameType == RenderTreeFrameType.Element && q.ElementName == "input")
                    {
                        string? rotulo = null;
                        ulong evento = 0;
                        for (var j = i + 1; j < quadros.Count && quadros.Array[j].FrameType == RenderTreeFrameType.Attribute; j++)
                        {
                            if (quadros.Array[j].AttributeName == "aria-label") rotulo = quadros.Array[j].AttributeValue as string;
                            if (quadros.Array[j].AttributeName == "oninput") evento = quadros.Array[j].AttributeEventHandlerId;
                        }
                        if (evento != 0) achados.Add(new CampoNaTela(achados.Count, componente, evento, rotulo));
                    }
                }
            }
        }

        protected override Task UpdateDisplayAsync(in RenderBatch lote)
        {
            for (var i = 0; i < lote.UpdatedComponents.Count; i++)
                foreach (var edicao in lote.UpdatedComponents.Array[i].Edits)
                {
                    if (edicao.Type == RenderTreeEditType.RemoveAttribute && edicao.RemovedAttributeName == "value") _escritas.Add(null);
                    if (edicao.Type != RenderTreeEditType.SetAttribute) continue;
                    var atributo = lote.ReferenceFrames.Array[edicao.ReferenceFrameIndex];
                    if (atributo.AttributeName == "value") _escritas.Add(atributo.AttributeValue as string);
                }
            return Task.CompletedTask;
        }

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();
    }
}
