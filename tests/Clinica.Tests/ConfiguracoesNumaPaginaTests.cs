using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// As Configurações da Gestão numa página só (21/12/2026): o índice e a busca de <see cref="IndiceDasConfiguracoes"/>,
/// nenhuma aba dentro de aba, o catálogo TISS embutido e o que cada acesso vê.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ConfiguracoesNumaPaginaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public ConfiguracoesNumaPaginaTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    // ----- o índice e a busca -----

    [Fact]
    public void As_secoes_e_os_blocos_tem_chave_unica()
    {
        IndiceDasConfiguracoes.Secoes.Select(s => s.Titulo).Should().Equal(
            "A clínica", "Agenda e marcação", "Atendimentos", "Maquininhas e taxas", "Convênios e códigos", "Mensagens e integrações", "Cópia de segurança");
        IndiceDasConfiguracoes.Secoes.Select(s => s.Chave).Should().OnlyHaveUniqueItems();
        IndiceDasConfiguracoes.Secoes.SelectMany(s => s.Blocos).Select(b => b.Chave).Should().OnlyHaveUniqueItems();
        IndiceDasConfiguracoes.Secoes.SelectMany(s => s.Blocos)
            .Should().NotContain(b => (b.Titulo + b.Palavras).Contains("saldo") || (b.Titulo + b.Palavras).Contains("conta bancária"));
    }

    [Theory]
    [InlineData("chave pix", "clinica-dados")]
    [InlineData("RECALL", "operacao")]
    [InlineData("tuss", "tuss")]
    [InlineData("glosa", "regras-faturamento")]
    [InlineData("qr code", "publicacao")]
    [InlineData("backup pasta", "copia-automatica")]
    [InlineData("maquininha", "taxas-maquininha")]
    [InlineData("taxas e impostos", "taxas-maquininha")]
    public void A_busca_acha_o_bloco_pela_palavra_de_quem_procura(string busca, string bloco)
        => IndiceDasConfiguracoes.Achar(busca, _ => true).Should().Contain(bloco);

    [Fact]
    public void A_busca_ignora_acento_exige_todas_as_palavras_e_vazia_mostra_tudo()
    {
        IndiceDasConfiguracoes.Achar("convenios", _ => true).Should().Contain("convenios-lista").And.Contain("tuss");
        IndiceDasConfiguracoes.Achar("tuss backup", _ => true).Should().BeEmpty();
        IndiceDasConfiguracoes.Achar("  ", _ => true).Should().HaveCount(IndiceDasConfiguracoes.Secoes.Sum(s => s.Blocos.Count));
        IndiceDasConfiguracoes.Achar(null, b => b == "crm").Should().Equal("crm");
    }

    [Fact]
    public void Cada_acesso_ve_o_que_ja_via()
    {
        string[] catalogo = ["convenios-lista", "modalidades", "especialidades", "tuss"];
        var todos = IndiceDasConfiguracoes.Secoes.SelectMany(s => s.Blocos).Select(b => b.Chave).ToList();
        todos.Where(b => IndiceDasConfiguracoes.PodeVer(b, administra: true, configuraFaturamento: true, veFinanceiro: true)).Should().Equal(todos);
        todos.Where(b => IndiceDasConfiguracoes.PodeVer(b, administra: true, configuraFaturamento: false, veFinanceiro: true))
            .Should().Equal(todos.Except(catalogo), "o catálogo TISS continua pedindo o bit do faturamento");
        todos.Where(b => IndiceDasConfiguracoes.PodeVer(b, administra: false, configuraFaturamento: true, veFinanceiro: false))
            .Should().Equal(catalogo.Prepend("regras-faturamento"));
        // As maquininhas (22/12/2026) seguem o bit que a tela delas pedia: o de ver o financeiro.
        todos.Where(b => IndiceDasConfiguracoes.PodeVer(b, administra: true, configuraFaturamento: true, veFinanceiro: false))
            .Should().Equal(todos.Where(b => b != "taxas-maquininha"));
        todos.Where(b => IndiceDasConfiguracoes.PodeVer(b, administra: false, configuraFaturamento: false, veFinanceiro: true))
            .Should().Equal("taxas-maquininha");
    }

    // ----- a tela -----

    [Fact]
    public void Todos_os_blocos_do_indice_estao_na_pagina_e_nao_ha_aba()
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        Assert.Empty(tela.FindAll("[role=tab]"));
        Assert.Single(tela.FindAll("h1"));
        foreach (var secao in IndiceDasConfiguracoes.Secoes)
        {
            Assert.False(tela.Find($"#cfg-{secao.Chave}").HasAttribute("hidden"));
            foreach (var bloco in secao.Blocos) Assert.Contains(bloco.Titulo, tela.Markup);
        }
        // O que a página já tem não se repete no catálogo embutido.
        Assert.DoesNotContain("Esta aba grava pelo próprio botão", tela.Markup);
        Assert.Single(Botoes(tela, "Salvar convênios e códigos"));
        Assert.Empty(Botoes(tela, "Salvar configurações"));
    }

    [Fact]
    public void A_busca_deixa_so_o_que_responde_e_nao_perde_o_que_foi_digitado()
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        tela.Find("#cfg-clinica input").Change("Clínica Digitada");
        tela.Find("input[type=search]").Input("backup");
        Assert.True(tela.Find("#cfg-clinica").HasAttribute("hidden"));
        Assert.False(tela.Find("#cfg-copia").HasAttribute("hidden"));
        tela.FindAll(".cfg-indice nav button").Select(b => b.TextContent.Trim()).Should().Equal("Cópia de segurança");

        tela.Find("input[type=search]").Input("palavra que não existe");
        Assert.Contains("Nenhuma configuração com esse nome", tela.Markup);

        tela.Find("input[type=search]").Input("");
        Assert.Equal("Clínica Digitada", tela.Find("#cfg-clinica input").GetAttribute("value"));
        Assert.Contains("Alterações não salvas", tela.Markup);
    }

    [Fact]
    public void Mexer_no_catalogo_tiss_acende_o_nao_salvo_da_pagina()
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        Assert.DoesNotContain("Alterações não salvas", tela.Markup);
        Botao(tela, "Nova especialidade").Click();
        Esperar(() => tela.Markup.Contains("Alterações não salvas"));
        Assert.Single(tela.FindAll("[data-secao=cfg-convenios] .cfg-aba-pendente"));
    }

    [Fact]
    public void Salvar_nao_desfaz_o_que_outra_pessoa_mudou_e_recusa_o_que_as_duas_mudaram()
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        AngleSharp.Dom.IElement Campo(int i) => Botao(tela, "Salvar regras da agenda").Closest("section")!
            .QuerySelectorAll("input[inputmode=numeric]")[i]; // 0 = jornada, 1 = recall

        // Outra pessoa muda o recall com esta tela aberta; aqui só a jornada muda.
        Parametros(p => p.SalvarDiasInatividadeRecallAsync(77));
        Campo(0).Input("400");
        Botao(tela, "Salvar regras da agenda").Click();
        Esperar(() => tela.Markup.Contains("Regras da agenda e da marcação salvas."));
        Assert.Equal("77", Campo(1).GetAttribute("value"));

        // As duas mudam a jornada: nada é gravado, e a tela diz em quê.
        Parametros(p => p.SalvarJornadaDiariaAsync(300));
        Campo(0).Input("420");
        Botao(tela, "Salvar regras da agenda").Click();
        Esperar(() => tela.Markup.Contains("mudou a jornada diária depois que você abriu"));
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
        var gravados = db.Configuracoes.AsNoTracking().Select(c => c.Valor).ToList();
        gravados.Should().Contain("77").And.Contain("300").And.NotContain("420");
    }

    private void Parametros(Func<ParametrosService, Task> mudar)
    {
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);
        mudar(new ParametrosService(new ClinicaRepositorio(db))).GetAwaiter().GetResult();
    }

    [Fact]
    public void Quem_so_configura_o_faturamento_ve_so_convenios_e_codigos()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Id = _banco.Gerente.Id, Nome = "Faturista Teste", Login = "faturista.teste", Ativo = true, Perfil = PerfilAcesso.Gerente,
            PermissoesNegadas = Permissao.GerenciarUsuarios | Permissao.VerFinanceiro
        });
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        tela.FindAll(".cfg-indice nav button").Select(b => b.TextContent.Trim()).Should().Equal("Convênios e códigos");
        Assert.True(tela.Find("#cfg-integracoes").HasAttribute("hidden"));
        Assert.False(tela.Find("#cfg-convenios fieldset").HasAttribute("disabled"));
        Assert.True(tela.Find("#cfg-clinica fieldset").HasAttribute("disabled"));
    }

    // ----- as maquininhas (22/12/2026) -----

    [Fact]
    public void As_maquininhas_se_cadastram_nas_configuracoes_e_passam_a_valer_no_recebimento()
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        Botao(tela, "Cadastrar maquininha").Click();
        Esperar(() => tela.FindComponents<Clinica.Ui.Blazor.Formularios.TaxaForm>().Count == 1);
        tela.InvokeAsync(() => tela.FindComponent<Clinica.Ui.Blazor.Formularios.TaxaForm>().Instance.AoFechar.InvokeAsync());
        Esperar(() => tela.FindComponents<Clinica.Ui.Blazor.Formularios.TaxaForm>().Count == 0);

        using (var escopo = ctx.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            db.Add(new TaxaCartao { Adquirente = "Maquininha Teste", Percentual = 2.5m, DiasParaReceber = 30 });
            db.SaveChanges();
        }
        Botao(tela, "Atualizar").Click();
        Esperar(() => tela.Find("#cfg-maquininhas").TextContent.Contains("Maquininha Teste"));
        Assert.Contains("valendo", tela.Find("#cfg-maquininhas").TextContent);
        // Nada de saldo nem de conta de banco (decisão do dono).
        tela.Find("#cfg-maquininhas").TextContent.ToLowerInvariant().Should().NotContain("saldo").And.NotContain("conta bancária");
    }

    [Theory]
    [InlineData("taxas", false)]
    [InlineData("nova-maquininha", true)]
    public void O_endereco_antigo_e_o_Ctrl_K_chegam_na_secao(string pedido, bool abreFormulario)
    {
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        tela.Find("input[type=search]").Input("backup");
        Assert.True(tela.Find("#cfg-maquininhas").HasAttribute("hidden"));
        ctx.Services.GetRequiredService<PedidoDeAcao>().Definir(pedido);
        Esperar(() => !tela.Find("#cfg-maquininhas").HasAttribute("hidden"));
        Esperar(() => ctx.JSInterop.Invocations["clinicaJanela.irPara"].Any(i => i.Arguments[0] as string == "cfg-maquininhas"));
        Esperar(() => tela.FindComponents<Clinica.Ui.Blazor.Formularios.TaxaForm>().Count == (abreFormulario ? 1 : 0));
    }

    [Fact]
    public void Quem_so_ve_o_financeiro_ve_so_as_maquininhas_e_nao_mexe()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Id = _banco.Gerente.Id, Nome = "Caixa Teste", Login = "caixa.teste", Ativo = true, Perfil = PerfilAcesso.Gerente,
            PermissoesNegadas = Permissao.GerenciarUsuarios | Permissao.ConfigurarFaturamento | Permissao.EditarFinanceiro
        });
        using var ctx = Contexto(new HostQueNavega([]));
        var tela = Abrir(ctx);
        tela.FindAll(".cfg-indice nav button").Select(b => b.TextContent.Trim()).Should().Equal("Maquininhas e taxas");
        Assert.True(Botao(tela, "Cadastrar maquininha").HasAttribute("disabled"));
    }

    private static IRenderedComponent<Raiz> Abrir(TestContext ctx)
    {
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ConfiguracoesDaClinica)));
        Assentar(tela);
        return tela;
    }

    private static AngleSharp.Dom.IElement Botao(IRenderedComponent<Raiz> tela, string rotulo)
        => Assert.Single(Botoes(tela, rotulo));

    private static List<AngleSharp.Dom.IElement> Botoes(IRenderedComponent<Raiz> tela, string rotulo)
        => tela.FindAll("button").Where(b => b.TextContent.Trim() == rotulo).ToList();

    private TestContext Contexto(IHostDaTela host)
    {
        var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(host);
        return ctx;
    }

    private static void Assentar(IRenderedComponent<Raiz> tela)
    {
        var prazo = DateTime.UtcNow + Prazo;
        var anterior = string.Empty;
        var estavel = 0;
        while (DateTime.UtcNow < prazo)
        {
            Thread.Sleep(50);
            var agora = tela.Markup;
            estavel = agora == anterior ? estavel + 1 : 0;
            anterior = agora;
            if (estavel >= 3 && !agora.Contains("class=\"esqueleto\"")) return;
        }
        throw new TimeoutException("A tela não terminou de carregar.");
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            if (condicao()) return;
            Thread.Sleep(50);
        }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    /// <summary>Conhece só as chaves dadas e anota cada navegação pedida; <see cref="Recusa"/> faz o app dizer não.</summary>
    private sealed class HostQueNavega(IReadOnlyCollection<string> existem) : IHostDaTela
    {
        public List<string> Pedidas { get; } = [];
        public bool Recusa { get; init; }

        public bool TemTela(string chave) => existem.Contains(chave);
        public Task<bool> NavegarAsync(string chave)
        {
            Pedidas.Add(chave);
            return Task.FromResult(!Recusa);
        }
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
