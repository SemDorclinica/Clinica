using AngleSharp.Dom;
using Bunit;
using Clinica.Application;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261212;

/// <summary>
/// G6-A1 (decisão do dono, 12/12/2026): o paciente que vem da importação com o sexo "não informado"
/// entra "a conferir". SÓ a guia de convênio dele trava (baixa e conferência da guia ANS), com a frase
/// do que falta; o cadastro abre com o sexo em branco, e gravar o sexo destrava a guia na hora.
/// Agenda, atendimento e particular seguem normais. Só dados fictícios.
/// </summary>
public sealed class SexoAConferirTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public SexoAConferirTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("S", true)]
    [InlineData("não informado", true)]
    [InlineData("F", false)]
    [InlineData("Feminino", false)]
    [InlineData("mulher", false)]
    [InlineData("M", false)]
    [InlineData("Homem", false)]
    public void G6A1_sexo_que_a_importacao_nao_entende_fica_a_conferir(string? texto, bool aConferir)
        => ImportacaoPacientesService.SexoFicaAConferir(texto).Should().Be(aConferir);

    [Fact]
    public void G6A1_reimportar_com_o_sexo_completa_a_ficha_a_conferir_e_nao_troca_o_sexo_ja_escolhido()
    {
        var aConferir = new Paciente { Nome = "Fictícia A Conferir", Sexo = Sexo.Masculino, SexoAConferir = true };
        ImportacaoPacientesService.Completar(aConferir, new Paciente { Nome = "x", Sexo = Sexo.Feminino })
            .Should().Contain("sexo");
        aConferir.Sexo.Should().Be(Sexo.Feminino);
        aConferir.SexoAConferir.Should().BeFalse();

        var escolhido = new Paciente { Nome = "Fictício Escolhido", Sexo = Sexo.Masculino };
        ImportacaoPacientesService.Completar(escolhido, new Paciente { Nome = "x", Sexo = Sexo.Feminino })
            .Should().NotContain("sexo");
        escolhido.Sexo.Should().Be(Sexo.Masculino);

        var outroEmBranco = new Paciente { Nome = "Fictícia Dupla", Sexo = Sexo.Masculino, SexoAConferir = true };
        ImportacaoPacientesService.Completar(outroEmBranco, new Paciente { Nome = "x", SexoAConferir = true })
            .Should().NotContain("sexo", "o arquivo sem sexo não responde a pergunta");
        outroEmBranco.SexoAConferir.Should().BeTrue();
    }

    [Fact]
    public void G6A1_cadastro_abre_com_o_sexo_em_branco_e_gravar_o_sexo_tira_a_marca()
    {
        var p = new Paciente { Nome = "Fictícia Importada", Sexo = Sexo.Masculino, SexoAConferir = true, Convenio = Convenio.Amil };
        var convenios = new[] { new Clinica.Domain.Regras.OpcaoDeConvenio("Amil", "Amil", Convenio.Amil, "", true, false) };

        var dados = CadastroPacienteNaTela.Da(p, convenios, []);
        dados.Sexo.Should().BeNull("o padrão da coluna não é resposta de ninguém");
        dados.SexoVeioAConferir.Should().BeTrue();
        CadastroPacienteNaTela.Conferir(dados).Mensagem.Should().Be(CadastroPacienteNaTela.EscolhaOSexo);
        RetratoDoCadastro.De(p).Sexo.Should().BeNull();

        dados.Sexo = Sexo.Feminino;
        CadastroPacienteNaTela.Aplicar(dados, p);
        p.Sexo.Should().Be(Sexo.Feminino);
        p.SexoAConferir.Should().BeFalse();
    }

    [Fact]
    public void G6A1_ficha_mostra_a_conferir_no_lugar_do_padrao()
    {
        var p = new Paciente { Nome = "Fictícia Ficha", Sexo = Sexo.Masculino, SexoAConferir = true };
        FichaClinicaNaTela.DadosDe(p, null, false, DateOnly.FromDateTime(DateTime.Today)).Sexo.Should().StartWith("A conferir");
    }

    [Fact]
    public async Task G6A1_guia_de_convenio_trava_com_a_frase_do_que_falta_e_destrava_quando_o_sexo_e_gravado()
    {
        var (paciente, codigo) = await LancarAsync(Convenio.UnimedIntercambio, aConferir: true);
        var faturamento = new FaturamentoService(_repo);
        var hoje = DateOnly.FromDateTime(DateTime.Today);

        // O atendimento foi lançado normalmente: a trava é só da guia.
        codigo.Status.Should().Be(StatusCodigo.Aberto);

        var baixa = () => faturamento.DarBaixaAsync(codigo.Id, hoje, "90123", "secretaria", null);
        (await baixa.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Be(FaturamentoService.RecusaSexoAConferir(paciente.Nome))
            .And.Contain("Falta o sexo").And.Contain("Editar cadastro");
        _db.ChangeTracker.Clear();
        (await _db.Codigos.AsNoTracking().SingleAsync(c => c.Id == codigo.Id)).Baixado.Should().BeFalse();

        // A recepção escolhe o sexo no cadastro: a mesma guia passa na hora.
        var ficha = await _db.Pacientes.SingleAsync(p => p.Id == paciente.Id);
        var dados = CadastroPacienteNaTela.Da(ficha, [new Clinica.Domain.Regras.OpcaoDeConvenio("UnimedIntercambio", "Unimed", Convenio.UnimedIntercambio, "", true, false)], []);
        dados.Sexo = Sexo.Feminino;
        CadastroPacienteNaTela.Aplicar(dados, ficha);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await faturamento.DarBaixaAsync(codigo.Id, hoje, "90123", "secretaria", null);
        (await _db.Codigos.AsNoTracking().SingleAsync(c => c.Id == codigo.Id)).Baixado.Should().BeTrue();
    }

    [Fact]
    public async Task G6A1_conferencia_da_guia_ans_tambem_trava()
    {
        var (paciente, codigo) = await LancarAsync(Convenio.Petrobras, aConferir: true, ModalidadeAtendimento.Consulta);
        var acao = () => new FaturamentoService(_repo).ConferirGuiaAnsAsync(codigo.Id, new DadosGuiaConsultaAns(), "secretaria");
        GuiaAnsNaBaixa.Exige(codigo).Should().BeTrue("a Petrobras pede a guia ANS na baixa");
        (await acao.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Be(FaturamentoService.RecusaSexoAConferir(paciente.Nome));
    }

    [Fact]
    public async Task G6A1_paciente_sem_marca_segue_como_antes()
    {
        var (_, codigo) = await LancarAsync(Convenio.UnimedIntercambio, aConferir: false);
        FaturamentoService.SexoTravaAGuia(codigo).Should().BeFalse();
        await new FaturamentoService(_repo).DarBaixaAsync(codigo.Id, DateOnly.FromDateTime(DateTime.Today), "90124", "secretaria", null);
    }

    private async Task<(Paciente Paciente, CodigoFaturamento Codigo)> LancarAsync(
        Convenio convenio, bool aConferir, ModalidadeAtendimento modalidade = ModalidadeAtendimento.AcupunturaComEletro)
    {
        var p = new Paciente
        {
            Nome = $"Fictícia {Guid.NewGuid():N}"[..20], Convenio = convenio, Sexo = Sexo.Masculino, SexoAConferir = aConferir,
            Carteirinha = "010203040509", ValidadeCarteirinha = DateOnly.FromDateTime(DateTime.Today).AddDays(90)
        };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, DateOnly.FromDateTime(DateTime.Today), modalidade);
        var codigo = r.Atendimento.Codigos.OrderBy(c => c.Ordem).First();
        _db.ChangeTracker.Clear();
        return (p, (await _repo.ObterCodigoAsync(codigo.Id))!);
    }
}

/// <summary>
/// G6-A1 clicando de verdade (bUnit): a baixa da guia do paciente "a conferir" mostra o aviso, o
/// Confirmar fica apagado e o atalho abre o cadastro POR CIMA da baixa; escolher o sexo e salvar
/// destrava a guia ali mesmo, sem fechar o formulário.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class SexoAConferirNaBaixaBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(30);
    private readonly BancoDasTelas _banco;

    public SexoAConferirNaBaixaBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void G6A1_baixa_avisa_o_que_falta_e_preencher_o_sexo_no_atalho_destrava_na_hora()
    {
        var marca = $"S{Guid.NewGuid():N}"[..10];
        var (pacienteId, codigoId) = Lancar(marca);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.PendenciasFaturamento)));
        Assentar(tela);

        Esperar(() => tela.FindAll("tr").Any(tr => tr.TextContent.Contains(marca)));
        var linha = tela.FindAll("tr").First(tr => tr.TextContent.Contains(marca));
        Clicar(tela, linha.QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Dar baixa"));
        Esperar(() => tela.FindAll("[data-sexo-a-conferir]").Count == 1);

        Assert.Contains("Falta o sexo", tela.Find("[data-sexo-a-conferir]").TextContent);
        tela.Find("input.numero-guia").Input("90125");
        Assentar(tela);
        Assert.True(ConfirmarBaixa(tela).HasAttribute("disabled"));

        // O atalho abre o cadastro, com o sexo em branco e a dica do porquê.
        Clicar(tela, tela.Find("[data-abrir-cadastro]"));
        Esperar(() => tela.FindAll("select[aria-label=Sexo]").Count == 1);
        Assert.Equal(string.Empty, tela.Find("select[aria-label=Sexo]").GetAttribute("value") ?? string.Empty);
        Assert.Contains(CadastroPacienteNaTela.SexoAConferirNoCadastro, tela.Markup);
        tela.Find("select[aria-label=Sexo]").Change(nameof(Sexo.Feminino));
        Assentar(tela);
        Clicar(tela, tela.FindAll("button").First(b => b.TextContent.Trim() == "Salvar cadastro"));
        Esperar(() => tela.FindAll("select[aria-label=Sexo]").Count == 0);

        // De volta à baixa, aberta: o aviso sumiu e o número digitado continua lá.
        Esperar(() => tela.FindAll("[data-sexo-a-conferir]").Count == 0);
        Assert.Equal("90125", tela.Find("input.numero-guia").GetAttribute("value"));
        Assert.False(ConfirmarBaixa(tela).HasAttribute("disabled"));

        using var db = Db();
        var ficha = db.Pacientes.AsNoTracking().Single(p => p.Id == pacienteId);
        Assert.False(ficha.SexoAConferir);
        Assert.Equal(Sexo.Feminino, ficha.Sexo);
        Assert.False(db.Codigos.AsNoTracking().Single(c => c.Id == codigoId).Baixado);
    }

    private static IElement ConfirmarBaixa(IRenderedComponent<Raiz> tela)
        => tela.FindAll(".modal-rodape button").Last(b => b.TextContent.Contains("Confirmar baixa"));

    private (int PacienteId, int CodigoId) Lancar(string marca)
    {
        using var db = Db();
        var repo = new ClinicaRepositorio(db);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var paciente = new Paciente
        {
            Nome = $"Importada {marca}", Convenio = Convenio.UnimedIntercambio, Documento = CpfFicticio(),
            Carteirinha = "010203040510", ValidadeCarteirinha = hoje.AddDays(90), Sexo = Sexo.Masculino, SexoAConferir = true
        };
        db.Add(paciente);
        db.SaveChanges();
        var codigo = new AtendimentoService(repo).LancarAsync(paciente.Id, hoje, ModalidadeAtendimento.AcupunturaComEletro)
            .GetAwaiter().GetResult().Atendimento.Codigos.OrderBy(c => c.Ordem).First();
        return (paciente.Id, codigo.Id);
    }

    /// <summary>Um CPF válido e inventado (o cadastro recusa CPF inválido no Salvar).</summary>
    private static string CpfFicticio()
    {
        var r = Random.Shared;
        var d = Enumerable.Range(0, 9).Select(_ => r.Next(10)).ToList();
        d[0] = 9; // nunca começa com dígitos repetidos
        for (var n = 9; n < 11; n++)
        {
            var soma = 0;
            for (var i = 0; i < n; i++) soma += d[i] * (n + 1 - i);
            var resto = soma * 10 % 11;
            d.Add(resto == 10 ? 0 : resto);
        }
        return string.Concat(d);
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext Contexto()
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
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
        using var escopo = ctx.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        escopo.ServiceProvider.GetRequiredService<ConvenioCatalogoService>().RecarregarCacheAsync().GetAwaiter().GetResult();
        escopo.ServiceProvider.GetRequiredService<ModalidadeCatalogoService>().RecarregarCacheAsync().GetAwaiter().GetResult();
        escopo.ServiceProvider.GetRequiredService<EspecialidadeCatalogoService>().RecarregarCacheAsync().GetAwaiter().GetResult();
        return ctx;
    }

    private static void Clicar(IRenderedComponent<Raiz> tela, IElement botao) { botao.Click(); Assentar(tela); }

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
        while (DateTime.UtcNow < prazo) { if (condicao()) return; Thread.Sleep(50); }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> cabecalho, IReadOnlyList<IReadOnlyList<string>> linhas, string nomeArquivo) => Task.FromResult<string?>(null);
        public Task<string?> SalvarEAbrirAsync(byte[] conteudo, string nomeSugerido, string filtro, string extensao) => Task.FromResult<string?>(null);
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string filtro, string titulo) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        public Task<bool> NavegarAsync(string chave) => Task.FromResult(false);
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}
