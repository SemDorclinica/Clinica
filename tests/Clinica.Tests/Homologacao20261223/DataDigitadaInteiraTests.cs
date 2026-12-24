using System.Text.RegularExpressions;
using Bunit;
using Clinica.Application;
using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Avaliacoes;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Formularios.Recepcao;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D259 (homologação de 23/12/2026): digitando 05/02/2027 em Data do pagamento, a tela gravava 05/01/2027. O campo do
/// navegador avisa a cada tecla, o "0" do mês chega vazio, e o @bind num DateOnly escrevia 01/01/0001 por cima da digitação.
/// O js/campo-de-data.js segura o aviso até a data ficar pronta (a digitação real é do robô tools/responsivo/data-digitada.mjs,
/// no CI), e o CampoDeData deixa o campo apagado vazio, que quem grava recusa.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class DataDigitadaInteiraTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);
    private readonly BancoDasTelas _banco;
    private readonly TestContext _ctx = new();

    public DataDigitadaInteiraTests(BancoDasTelas banco)
    {
        _banco = banco;
        new SessaoUsuario().Entrar(banco.Gerente);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        _ctx.Services.AddTelasBlazor();
    }

    public void Dispose()
    {
        _ctx.Dispose();
        new SessaoUsuario().Entrar(new UsuarioSistema());
    }

    // ---------------------------------------------------------------- o campo

    [Fact]
    public async Task O_campo_apagado_fica_vazio_e_a_data_digitada_chega_inteira()
    {
        var recebidas = new List<DateOnly>();
        var campo = _ctx.RenderComponent<CampoDeData>(p => p
            .Add(c => c.Valor, new DateOnly(2026, 12, 23))
            .Add(c => c.ValorChanged, (DateOnly d) => recebidas.Add(d))
            .AddUnmatched("aria-label", "Data do pagamento"));
        campo.Find("input").GetAttribute("value").Should().Be("2026-12-23");
        campo.Find("input").GetAttribute("aria-label").Should().Be("Data do pagamento");

        await campo.InvokeAsync(() => campo.Find("input").Change("2027-02-05"));
        await campo.InvokeAsync(() => campo.Find("input").Change(""));
        recebidas.Should().Equal(new DateOnly(2027, 2, 5), default);

        campo.SetParametersAndRender(p => p.Add(c => c.Valor, default));
        campo.Find("input").GetAttribute("value").Should().BeNullOrEmpty("01/01/0001 não é data que alguém digitou");
    }

    /// <summary>O @bind direto num DateOnly é o defeito: a data opcional usa DateOnly?, a obrigatória usa o CampoDeData.</summary>
    [Fact]
    public void Nenhuma_tela_volta_a_ligar_o_campo_de_data_direto_a_uma_data_que_nao_pode_ser_vazia()
    {
        var pasta = Path.Combine(Raiz(), "src", "Clinica.Ui.Blazor");
        var ruins = new List<string>();
        var campos = 0;
        foreach (var arquivo in Directory.EnumerateFiles(pasta, "*.razor", SearchOption.AllDirectories))
        {
            var texto = File.ReadAllText(arquivo);
            foreach (Match m in Regex.Matches(texto, "<input[^>]*type=\"date\"[^>]*>"))
            {
                if (Regex.Match(m.Value, "@bind=\"@?([\\w.]+)\"") is not { Success: true } liga) continue;
                campos++;
                var nome = liga.Groups[1].Value;
                // Campo privado da própria tela (com um ou vários na mesma linha). O que vem de um modelo ("r.Data") é olhado à mão.
                if (Regex.IsMatch(texto, $@"\bDateOnly\s+(?:\w+\s*(?:=[^,;]+)?,\s*)*{Regex.Escape(nome)}\b"))
                    ruins.Add($"{Path.GetFileName(arquivo)}: {nome}");
            }
        }
        campos.Should().BeGreaterThan(20, "a varredura tem de achar os campos de data das telas");
        ruins.Should().BeEmpty();
    }

    /// <summary>
    /// "Enviar mais tarde" da conversa do WhatsApp: ouvindo cada tecla, a data pela metade chegava vazia e apagava o campo; sem o
    /// limite, o ano aceita 6 dígitos e engole a hora. Todo campo de data com hora avisa só a data pronta e para o ano em 4.
    /// </summary>
    [Fact]
    public void O_campo_de_data_com_hora_nao_ouve_cada_tecla_e_o_ano_para_em_quatro_digitos()
    {
        var campos = Directory.EnumerateFiles(Path.Combine(Raiz(), "src", "Clinica.Ui.Blazor"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(a => Regex.Matches(File.ReadAllText(a), "<input[^>]*type=\"datetime-local\"[^>]*>").Select(m => (Arquivo: Path.GetFileName(a), Campo: m.Value)))
            .ToList();
        campos.Should().NotBeEmpty("a varredura tem de achar o campo do Enviar mais tarde");
        campos.Where(c => c.Campo.Contains("oninput") || !c.Campo.Contains("max=\"9999-12-31T23:59\"")).Should().BeEmpty();
    }

    // ---------------------------------------------------------------- o script

    /// <summary>A página que não carrega o script volta ao defeito em silêncio. Ele ouve antes do Blazor.</summary>
    [Theory]
    [InlineData("src/Clinica.Ui.Blazor/Ativos/index.html", "js/campo-de-data.js", "_framework/blazor")]
    [InlineData("src/Clinica.Gestao.Web/Componentes/App.razor", "@Arquivos.Endereco(\"js/campo-de-data.js\")", "ArquivosDaGestao.ScriptDoBlazor")]
    [InlineData("tools/PreviaBlazor/Componentes/App.razor", "js/campo-de-data.js", "_framework/blazor")]
    public void Toda_pagina_que_hospeda_as_telas_carrega_o_script_antes_do_Blazor(string pagina, string endereco, string blazor)
    {
        var html = File.ReadAllText(Path.Combine(Raiz(), pagina));
        var script = html.IndexOf($"<script src=\"{endereco}\"></script>", StringComparison.Ordinal);
        script.Should().BePositive();
        script.Should().BeLessThan(html.LastIndexOf(blazor, StringComparison.Ordinal));
    }

    [Fact]
    public void O_script_solta_o_aviso_ao_sair_do_campo_e_no_Enter()
    {
        var js = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/js/campo-de-data.js"));
        js.Should().Contain("alvo.type === 'date'").And.Contain("alvo.type === 'datetime-local'").And.Contain("'focusout'").And.Contain("'Enter'")
            .And.Contain("validity.badInput").And.Contain("stopImmediatePropagation");
    }

    // ---------------------------------------------------------------- a data apagada é recusada

    [Fact]
    public void Fechar_a_sessao_sem_a_data_pede_a_data()
    {
        static EntradaDoFechamento Entrada(bool aReceber, DateOnly pagamento, DateOnly vencimento)
            => new(7, false, true, true, aReceber, "120,00", FormaPagamento.Pix, "1", pagamento, vencimento, null, null, 3, []);

        FechamentoSessaoNaTela.Montar(Entrada(false, default, Hoje), out var erro).Should().BeNull();
        erro.Should().Be("Informe a data do pagamento.");
        FechamentoSessaoNaTela.Montar(Entrada(true, Hoje, default), out erro).Should().BeNull();
        erro.Should().Be("Informe a data em que a cobrança vence.");

        // A data que não vale para a escolha não atrapalha: "a receber" não olha o pagamento, "pago" não olha o vencimento.
        FechamentoSessaoNaTela.Montar(Entrada(false, Hoje, default), out erro).Should().NotBeNull();
        erro.Should().BeNull();
        FechamentoSessaoNaTela.Montar(Entrada(true, default, Hoje.AddDays(30)), out erro).Should().NotBeNull();
        erro.Should().BeNull();
    }

    [Fact]
    public void Vender_o_pacote_a_prazo_sem_o_1o_vencimento_pede_a_data()
    {
        static PacotesNaTela.EscolhaDePagamento Escolha(bool aVista, DateOnly vencimento)
            => new(aVista, FormaPagamento.Pix, null, null, "1", null, "3", vencimento);

        ((Action)(() => PacotesNaTela.Pagamento(Escolha(false, default)))).Should().Throw<InvalidOperationException>()
            .WithMessage("Informe a data do 1º vencimento.");
        PacotesNaTela.Pagamento(Escolha(true, default)).TudoAgora.Should().BeTrue("à vista não há vencimento a pedir");
        PacotesNaTela.Pagamento(Escolha(false, Hoje.AddDays(30))).TudoAgora.Should().BeFalse();
    }

    [Fact]
    public void O_orcamento_sem_data_pede_a_data()
    {
        LinhaDoOrcamentoLivre[] linhas = [new() { Descricao = "TESTE", Quantidade = "1", ValorUnitario = "10,00" }];
        OrcamentoLivreNaTela.Montar(linhas, default, Hoje).Erro.Should().Be("Informe a data do orçamento.");
        OrcamentoLivreNaTela.Montar(linhas, Hoje, default).Erro.Should().Be("Informe a data de validade do orçamento.");
        OrcamentoLivreNaTela.Montar(linhas, Hoje, Hoje.AddDays(30)).Erro.Should().BeNull();
    }

    [Fact]
    public async Task A_conta_sem_a_competencia_pede_a_competencia()
    {
        var gravou = 0;
        var form = _ctx.RenderComponent<ContaForm>(p => p.Add(f => f.ComecaComoSaida, true).Add(f => f.AoConcluir, (bool _) => gravou++));
        await form.InvokeAsync(() => form.Find("input.campo[maxlength='200']").InputAsync(new ChangeEventArgs { Value = "TESTE D259" }));
        await form.InvokeAsync(() => form.Find("input.campo.valor").InputAsync(new ChangeEventArgs { Value = "10,00" }));
        await ApagarADataAsync(form, "Competência");

        await SalvarAsync(form);

        form.Markup.Should().Contain("Informe a competência.").And.NotContain("0001-01-01");
        gravou.Should().Be(0);
    }

    [Fact]
    public async Task O_bloqueio_da_agenda_sem_o_primeiro_dia_pede_a_data()
    {
        var gravou = 0;
        var form = _ctx.RenderComponent<BloqueioForm>(p => p.Add(f => f.AoConcluir, (IReadOnlyList<string> _) => gravou++));
        await ApagarADataAsync(form, "De");
        await form.InvokeAsync(() => form.Find("input.campo[maxlength]").InputAsync(new ChangeEventArgs { Value = "TESTE D259" }));

        await SalvarAsync(form);

        form.Markup.Should().Contain("Informe o primeiro dia do bloqueio (De).").And.NotContain("0001-01-01");
        gravou.Should().Be(0);
    }

    // ---------------------------------------------------------------------------------------- apoio

    private static async Task ApagarADataAsync<T>(IRenderedComponent<T> form, string rotulo) where T : IComponent
    {
        await form.InvokeAsync(() => form.FindAll("label.campo-bloco")
            .Single(l => l.QuerySelector(".campo-rotulo")?.TextContent.Trim() == rotulo)
            .QuerySelector("input[type=date]")!.ChangeAsync(new ChangeEventArgs { Value = "" }));
    }

    private static Task SalvarAsync<T>(IRenderedComponent<T> form) where T : IComponent
        => form.InvokeAsync(() => form.Find(".modal-rodape .botao.primario").ClickAsync(new()));

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d!.FullName;
    }
}
