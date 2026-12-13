using Bunit;
using Clinica.Application.CentroDeComando;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Infrastructure.CentroDeComando;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas.CentroDeComando;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PreviaBlazor;
using Xunit;

namespace Clinica.Tests.CentroDeComando;

/// <summary>
/// O centro de comando na MESMA <see cref="Raiz"/> do app, sobre as sementes da prévia: abre com os
/// seis números, cada número abre a origem, as áreas trocam, "Todos os recursos" lista e procura as
/// funções de hoje, a volta à Mesa existe, e sem Ver financeiro a leitura NEM É FEITA.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class CentroDeComandoNaTelaBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly TestContext _ctx = new();
    private readonly BancoDasTelas _banco;
    private readonly HostQueAnota _host = new();
    private readonly LeituraContada _leituras = new();
    private readonly TabelasContadas _tabelas = new();

    public CentroDeComandoNaTelaBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext) ||
                     d.ServiceType == typeof(ILeituraDoCentroDeComando) ||
                     d.ServiceType == typeof(ILeituraDasTabelasDoCentro)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(banco.Conexao));
        // A leitura de verdade, contada: prova que sem Ver financeiro ela não é chamada.
        _ctx.Services.AddSingleton(_leituras);
        _ctx.Services.AddScoped<ILeituraDoCentroDeComando>(sp =>
        {
            _leituras.Chamadas++;
            return new LeituraDoCentroDeComando(sp.GetRequiredService<ClinicaDbContext>());
        });
        // As tabelas da agenda (preços, pacotes, profissionais), contadas e com falha sob encomenda.
        _ctx.Services.AddScoped<ILeituraDasTabelasDoCentro>(sp =>
        {
            _tabelas.Chamadas++;
            return _tabelas.Falhar
                ? new TabelasQueFalham()
                : new LeituraDasTabelasDoCentro(sp.GetRequiredService<ClinicaDbContext>());
        });
        CrmDeMentira.Registrar(_ctx.Services);
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(_host);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
    }

    private IRenderedComponent<Raiz> Renderizar()
    {
        var tipo = typeof(IHostDaTela).Assembly.GetType("Clinica.Ui.Blazor.Telas.CentroDeComandoDoGerente")!;
        tipo.Should().NotBeNull("a tela mora no namespace que o TelasBlazorAbremTests procura");
        return _ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, tipo));
    }

    private IRenderedComponent<Raiz> AbrirComNumeros()
    {
        var tela = Renderizar();
        tela.WaitForAssertion(() => tela.FindAll(".cc-indicador").Should().HaveCount(6), Prazo);
        return tela;
    }

    private static void IrPara(IRenderedComponent<Raiz> tela, string rotulo)
        => tela.Clicar(() => tela.FindAll(".cc-area").First(b => b.TextContent.Trim() == rotulo));

    [Fact]
    public void Abre_na_visao_geral_com_os_seis_numeros_e_as_oito_areas()
    {
        var tela = AbrirComNumeros();

        tela.FindAll(".cc-area").Select(b => b.TextContent.Trim()).Should().Equal(
            "Visão geral", "Pendências", "Produção", "Convênios", "Financeiro", "Repasses", "Desempenho", "Todos os recursos");
        tela.Find(".cc-area.ativo").TextContent.Trim().Should().Be("Visão geral");
        tela.FindAll(".cc-indicador-rotulo").Select(s => s.TextContent.Trim()).Should().Equal(
            Enum.GetValues<IndicadorExecutivo>().Select(CentroDeComandoNaTela.Titulo));
        tela.FindAll(".vazio-estado.falha").Should().BeEmpty();
        tela.Markup.Should().NotContain("fictíci", "a tela não mostra nome de paciente");
    }

    [Fact]
    public void Cada_numero_abre_a_origem_e_o_segundo_clique_fecha()
    {
        var tela = AbrirComNumeros();
        foreach (var i in Enumerable.Range(0, 6))
        {
            tela.Clicar(() => tela.FindAll(".cc-indicador")[i]);
            tela.WaitForAssertion(() => tela.FindAll(".cc-origem").Should().HaveCount(1), Prazo);
            tela.FindAll(".cc-indicador")[i].GetAttribute("aria-expanded").Should().Be("true");
            tela.Find(".cc-origem h2").TextContent.Should().EndWith("de onde vem");

            tela.Clicar(() => tela.FindAll(".cc-indicador")[i]);
            tela.WaitForAssertion(() => tela.FindAll(".cc-origem").Should().BeEmpty(), Prazo);
        }
    }

    [Fact]
    public void Trocar_de_area_mostra_os_numeros_dela_e_fecha_a_origem_que_nao_cabe()
    {
        var tela = AbrirComNumeros();
        // Abre "Recebido" e vai a Repasses, que não o mostra: a origem fecha.
        tela.Clicar(() => tela.FindAll(".cc-indicador").First(b => b.TextContent.Contains(CentroDeComandoNaTela.Titulo(IndicadorExecutivo.Recebido))));
        tela.WaitForAssertion(() => tela.FindAll(".cc-origem").Should().HaveCount(1), Prazo);

        IrPara(tela, "Repasses");
        tela.WaitForAssertion(() => tela.FindAll(".cc-indicador").Should().HaveCount(1), Prazo);
        tela.FindAll(".cc-origem").Should().BeEmpty();

        IrPara(tela, "Convênios");
        tela.WaitForAssertion(() => tela.FindAll(".cc-indicador").Should().HaveCount(3), Prazo);
        tela.Markup.Should().Contain("Por pagador");

        IrPara(tela, "Produção");
        tela.WaitForAssertion(() => tela.FindAll(".cc-agenda").Should().HaveCount(1), Prazo);

        // Voltar à mesma área duas vezes (clique repetido) não quebra nada.
        IrPara(tela, "Produção");
        tela.Find(".cc-area.ativo").TextContent.Trim().Should().Be("Produção");
    }

    [Fact]
    public void Todos_os_recursos_lista_as_funcoes_de_hoje_e_procura_sem_acento()
    {
        var tela = AbrirComNumeros();
        IrPara(tela, "Todos os recursos");
        tela.WaitForAssertion(() => tela.FindAll(".cc-recurso").Should().HaveCount(CatalogoDeRecursosDoGerente.Todos.Count), Prazo);
        tela.Find(".resumo-filtro").TextContent.Should().Contain($"{CatalogoDeRecursosDoGerente.Todos.Count} funções");

        tela.Find(".cc-todos input").Input("conciliacao");
        tela.WaitForAssertion(() => tela.FindAll(".cc-recurso").Should().NotBeEmpty().And.HaveCountLessThan(CatalogoDeRecursosDoGerente.Todos.Count), Prazo);

        tela.Find(".cc-todos input").Input("xyzxyz-nada");
        tela.WaitForAssertion(() => tela.Markup.Should().Contain("Nenhuma função com esse nome"), Prazo);

        tela.Clicar(() => tela.FindAll("button").First(b => b.TextContent.Trim() == "Limpar"));
        tela.WaitForAssertion(() => tela.FindAll(".cc-recurso").Should().HaveCount(CatalogoDeRecursosDoGerente.Todos.Count), Prazo);

        // Abrir uma função passa pelo host, com a chave de sempre.
        tela.Clicar(() => tela.FindAll(".cc-recurso:not([disabled])").First());
        _host.Navegacoes.Should().ContainSingle().Which.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void A_volta_a_mesa_da_direcao_existe_e_navega_para_ela()
    {
        var tela = AbrirComNumeros();
        tela.Clicar(() => tela.FindAll("button").First(b => b.TextContent.Contains("Mesa da direção")));
        _host.Navegacoes.Should().Equal(CatalogoDeRecursosDoGerente.ChaveDaMesa);
    }

    [Fact]
    public void Registrar_recebimento_abre_a_tela_do_deposito()
    {
        var tela = AbrirComNumeros();
        tela.Clicar(() => tela.FindAll("button.primario").Single(b => b.TextContent.Contains("Registrar recebimento")));
        _host.Navegacoes.Should().Equal("recebimentos-convenio");
    }

    [Fact]
    public void Sem_ver_financeiro_nada_e_lido_e_as_telas_continuam_acessiveis()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Id = _banco.Gerente.Id, Nome = _banco.Gerente.Nome, Login = _banco.Gerente.Login, Perfil = _banco.Gerente.Perfil,
            SenhaHash = _banco.Gerente.SenhaHash, SenhaSalt = _banco.Gerente.SenhaSalt, Ativo = true,
            PermissoesNegadas = Permissao.VerFinanceiro,
        });
        var tela = Renderizar();
        tela.WaitForAssertion(() => tela.FindAll(".cc-sem-acesso").Should().HaveCount(1), Prazo);

        tela.FindAll(".cc-indicador").Should().BeEmpty();
        tela.Markup.Should().NotContain("R$");
        tela.Markup.Should().NotContain("Registrar recebimento", "a tela de destino pede Ver financeiro: sem ele o botão não aparece");
        _leituras.Chamadas.Should().Be(0, "sem Ver financeiro a leitura não é feita");
        _tabelas.Chamadas.Should().Be(0, "nem a das tabelas da agenda");

        IrPara(tela, "Todos os recursos");
        tela.WaitForAssertion(() => tela.FindAll(".cc-recurso").Should().HaveCount(CatalogoDeRecursosDoGerente.Todos.Count), Prazo);
        _leituras.Chamadas.Should().Be(0);
    }

    [Fact]
    public void Producao_mostra_a_producao_pela_agenda_por_convenio_profissional_e_procedimento()
    {
        var tela = AbrirComNumeros();
        IrPara(tela, "Produção");
        tela.WaitForAssertion(() => tela.FindAll(".cc-producao table.cc-recorte").Should().HaveCount(1), Prazo);
        tela.FindAll(".cc-recortes button").Select(b => b.TextContent.Trim()).Should().Equal("Convênio", "Profissional", "Procedimento");
        tela.Find(".cc-recortes button[aria-pressed=true]").TextContent.Trim().Should().Be("Convênio");
        tela.Find(".cc-recorte tfoot th").TextContent.Trim().Should().Be("Total");
        // As sementes têm sessões sem valor completo: o detalhamento não bate com o cartão e DIZ isso.
        tela.Find(".cc-conciliacao .aviso").TextContent.Should().Contain("O cartão é o número oficial");

        foreach (var rotulo in new[] { "Profissional", "Procedimento" })
        {
            tela.Clicar(() => tela.FindAll(".cc-recortes button").First(b => b.TextContent.Trim() == rotulo));
            tela.WaitForAssertion(() => tela.Find(".cc-recortes button[aria-pressed=true]").TextContent.Trim().Should().Be(rotulo), Prazo);
            tela.Find(".cc-recorte thead th").TextContent.Trim().Should().Be(rotulo);
        }
        tela.Markup.Should().NotContain("fictíci");
        tela.FindAll(".vazio-estado.falha").Should().BeEmpty();
    }

    [Fact]
    public void Pendencias_mostra_as_perdas_e_cada_uma_abre_a_origem_uma_por_vez()
    {
        var tela = AbrirComNumeros();
        IrPara(tela, "Pendências");
        tela.WaitForAssertion(() => tela.FindAll(".cc-perda").Should().HaveCount(4), Prazo);
        tela.FindAll(".cc-perda .cc-indicador-rotulo").Select(s => s.TextContent.Trim()).Should().Equal(
            Enum.GetValues<PerdaDoMes>().Select(CentroDeComandoNaTela.Titulo));

        foreach (var i in Enumerable.Range(0, 4))
        {
            tela.Clicar(() => tela.FindAll(".cc-perda")[i]);
            tela.WaitForAssertion(() => tela.FindAll(".cc-origem").Should().HaveCount(1), Prazo);
            tela.FindAll(".cc-perda")[i].GetAttribute("aria-expanded").Should().Be("true");
            tela.Find(".cc-origem h2").TextContent.Should().Be($"{CentroDeComandoNaTela.Titulo(Enum.GetValues<PerdaDoMes>()[i])}: de onde vem");
        }

        // Abrir um dos números do topo fecha a perda: uma origem por vez.
        tela.Clicar(() => tela.FindAll(".cc-indicador")[0]);
        tela.WaitForAssertion(() => tela.FindAll(".cc-origem").Should().HaveCount(1), Prazo);
        tela.FindAll(".cc-perda[aria-expanded=true]").Should().BeEmpty();
        tela.Markup.Should().NotContain("fictíci");
    }

    [Fact]
    public void Falha_na_agenda_mostra_falha_de_leitura_e_os_seis_numeros_continuam()
    {
        _tabelas.Falhar = true;
        var tela = AbrirComNumeros();
        tela.FindAll(".vazio-estado.falha").Should().BeEmpty("a visão geral não depende da agenda");

        IrPara(tela, "Produção");
        tela.WaitForAssertion(() => tela.FindAll(".cc-producao .vazio-estado.falha").Should().HaveCount(1), Prazo);
        tela.FindAll(".cc-recorte").Should().BeEmpty("falha não vira tabela zerada");
        tela.FindAll(".cc-indicador").Should().HaveCount(2);

        IrPara(tela, "Pendências");
        tela.WaitForAssertion(() => tela.FindAll(".cc-perdas .vazio-estado.falha").Should().HaveCount(1), Prazo);
        tela.FindAll(".cc-perda").Should().BeEmpty("falha não vira perda zero");

        // "Tentar de novo" relê; com a leitura de volta, as perdas aparecem.
        _tabelas.Falhar = false;
        tela.Clicar(() => tela.FindAll(".cc-perdas button").First(b => b.TextContent.Contains("Tentar de novo")));
        tela.WaitForAssertion(() => tela.FindAll(".cc-perda").Should().HaveCount(4), Prazo);
    }

    private sealed class TabelasContadas { public int Chamadas; public bool Falhar; }

    private sealed class TabelasQueFalham : ILeituraDasTabelasDoCentro
    {
        public Task<TabelasDoCentro> LerAsync(IReadOnlyCollection<int> pacientes, CancellationToken ct = default)
            => throw new InvalidOperationException("tabelas indisponíveis (teste)");
    }

    private sealed class LeituraContada { public int Chamadas; }

    private sealed class HostQueAnota : IHostDaTela
    {
        public List<string> Navegacoes { get; } = [];
        public bool TemTela(string chave) => true;
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho, IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) { Navegacoes.Add(chave); return Task.FromResult(true); }
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
