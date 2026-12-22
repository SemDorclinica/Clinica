using System.Net;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Gestao.Web.Hospedagem;
using Clinica.Infrastructure;
using Clinica.Infrastructure.Tablet;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Gestao.Web.Tests;

/// <summary>
/// A PORTA da gestão no navegador (nov/2026): quem entra, por onde, com que cabeçalhos. A sessão é
/// a do portal (senha + segundo fator na API); aqui ela é semeada direto no banco de teste, com o
/// cookie do aparelho cifrado pelo MESMO anel de chaves que a gestão lê.
/// </summary>
public sealed class PortaDaGestaoTests : IAsyncLifetime
{
    private const string Origem = "https://portal.exemplo.invalid";
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "gestao-web-" + Guid.NewGuid().ToString("N"));
    private SqliteConnection _conn = null!;
    private WebApplicationFactory<Program> _fabrica = null!;
    private IDataProtector _protetor = null!;
    private bool _catalogosRegistrados;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_pasta);
        var chaves = Path.Combine(_pasta, "chaves");
        // O anel de chaves nasce aqui (como a API faz); a gestão só o lê (DisableAutomaticKeyGeneration).
        var sc = new ServiceCollection();
        sc.AddDataProtection().SetApplicationName(CookiesDoPortal.AplicacaoDaProtecao).PersistKeysToFileSystem(new DirectoryInfo(chaves));
        _protetor = sc.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>().CreateProtector(CookiesDoPortal.PropositoDispositivo);
        _protetor.Protect("aquecer");

        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:Clinica", "Host=nao-usado;Database=nao-usado");
            b.UseSetting("Gestao:DiretorioChaves", chaves);
            b.UseSetting("Gestao:Origem", Origem);
            b.ConfigureServices(s =>
            {
                foreach (var d in s.Where(d => d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) || d.ServiceType == typeof(DbContextOptions)
                                               || d.ServiceType == typeof(ClinicaDbContext)).ToList())
                    s.Remove(d);
                s.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conn));
                // A releitura periódica dos catálogos fica fora: ela usaria a MESMA conexão SQLite em
                // outra thread, no meio dos testes. O registro é conferido; a carga, chamada à mão.
                var catalogos = s.Where(d => d.ImplementationType == typeof(CatalogosDaGestao)).ToList();
                _catalogosRegistrados = catalogos.Count == 1 && catalogos[0].ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService);
                foreach (var d in catalogos) s.Remove(d);
                // A escuta do banco tentaria conectar no Postgres que o teste não tem.
                foreach (var d in s.Where(d => d.ImplementationType == typeof(EscutaDoBancoDaGestao)).ToList()) s.Remove(d);
            });
        });
        using var escopo = _fabrica.Services.CreateScope();
        var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _fabrica.DisposeAsync();
        await _conn.DisposeAsync();
        try { Directory.Delete(_pasta, true); } catch (IOException) { }
    }

    private async Task<(string Token, string Aparelho)> Sessao(PerfilAcesso perfil, string modo = "equipe", long? expira = null, bool senhaTrocada = false)
    {
        using var escopo = _fabrica.Services.CreateScope();
        var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
        var (hash, sal) = HashSenha.Gerar("Teste#Gestao2026");
        var u = new UsuarioSistema { Nome = "Pessoa " + perfil, Login = "p" + Guid.NewGuid().ToString("N")[..8], SenhaHash = hash, SenhaSalt = sal, Perfil = perfil, Ativo = true };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var aparelho = "aparelho-" + u.Login;
        db.SessoesTablet.Add(new SessaoTablet
        {
            Id = ContratoTablet.Hash(token), UsuarioId = u.Id, Dispositivo = aparelho, Modo = modo,
            CredencialVersao = ContratoTablet.Hash(senhaTrocada ? "senha-antiga" : u.SenhaHash),
            ExpiraEm = expira ?? DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeMilliseconds()
        });
        await db.SaveChangesAsync();
        return (token, aparelho);
    }

    private HttpRequestMessage Pedido(string caminho, (string Token, string Aparelho)? sessao, string? origem = null, string accept = "text/html")
    {
        var r = new HttpRequestMessage(HttpMethod.Get, caminho);
        r.Headers.Add("Accept", accept);
        if (sessao is { } s)
        {
            var disp = _protetor.Protect(CookiesDoPortal.EscreverDispositivo(s.Aparelho, DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeMilliseconds()));
            r.Headers.Add("Cookie", $"{CookiesDoPortal.Sessao}={s.Token}; {CookiesDoPortal.Dispositivo}={disp}");
        }
        if (origem is not null) r.Headers.Add("Origin", origem);
        return r;
    }

    private HttpClient Cliente() => _fabrica.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

    /// <summary>
    /// O defeito de nov/2026: o portal não carregava os catálogos em memória, e o Lançar/Marcar
    /// respondia "Nenhuma modalidade ativa que este profissional atenda" ao escolher quem atende.
    /// </summary>
    [Fact]
    public async Task O_portal_carrega_os_catalogos_que_as_telas_leem()
    {
        Assert.True(_catalogosRegistrados, "Program.cs deixou de registrar CatalogosDaGestao como serviço de fundo.");
        using (var escopo = _fabrica.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            db.Modalidades.Add(new ModalidadeCadastro { Codigo = "VarianteDoPortal", Nome = "Variante do portal", Base = ModalidadeAtendimento.BsvApenas, Ativo = true });
            await db.SaveChangesAsync();
        }
        Clinica.Domain.Regras.CatalogoModalidades.Atualizar([]);
        Clinica.Domain.Regras.CatalogoEspecialidades.Atualizar([]);

        var catalogos = new CatalogosDaGestao(_fabrica.Services, Microsoft.Extensions.Logging.Abstractions.NullLogger<CatalogosDaGestao>.Instance);
        Assert.True(await catalogos.RecarregarAsync());

        var profissional = new Profissional { Nome = "Quem atende" };
        var linhas = Clinica.Application.Modelos.AtendimentoDoBalcaoNaTela.Modalidades(
            Clinica.Domain.Regras.CatalogoModalidades.Ativas, Clinica.Domain.Regras.CatalogoEspecialidades.Ativas, profissional);
        Assert.Contains(linhas, m => m.Codigo == "VarianteDoPortal");
        foreach (var embutida in Enum.GetValues<ModalidadeAtendimento>())
            Assert.Contains(linhas, m => m.Codigo == embutida.ToString());
    }

    /// <summary>
    /// Toda ponte que as telas pedem ao hospedeiro tem resposta no portal: ponte nova que o app
    /// registra e o portal esquece volta ao "indisponível" da prévia — o defeito de nov/2026.
    /// </summary>
    [Fact]
    public void O_portal_responde_a_todas_as_pontes_das_telas()
    {
        using var escopo = _fabrica.Services.CreateScope();
        var sp = escopo.ServiceProvider;
        Type[] pontes =
        [
            typeof(Clinica.Ui.Blazor.Hospedagem.IHostDaTela), typeof(Clinica.Ui.Blazor.Hospedagem.IPostoDoConsultorio),
            typeof(Clinica.Ui.Blazor.Hospedagem.IJanelasDaAgenda), typeof(Clinica.Ui.Blazor.Hospedagem.IMarcacaoDeHorario),
            typeof(Clinica.Ui.Blazor.Hospedagem.IJanelasDoAtendimento), typeof(Clinica.Ui.Blazor.Hospedagem.IAgendaDaVisaoGeral),
            typeof(Clinica.Ui.Blazor.Hospedagem.IBalcaoDaRecepcao), typeof(Clinica.Ui.Blazor.Hospedagem.IJanelasDoAtendimentoClinico),
            typeof(Clinica.Ui.Blazor.Hospedagem.IJanelasDosExames), typeof(Clinica.Ui.Blazor.Hospedagem.IJanelasDosProntuarios),
            typeof(Clinica.Ui.Blazor.Hospedagem.IDocumentosDaRecepcao), typeof(Clinica.Ui.Blazor.Hospedagem.IAvisosDoBanco),
            typeof(Clinica.Ui.Blazor.Hospedagem.IAssinaturaNaTela),
        ];
        foreach (var ponte in pontes)
        {
            var servico = sp.GetService(ponte);
            Assert.True(servico is not null, $"O portal não registra {ponte.Name}.");
            Assert.True(servico!.GetType().Assembly == typeof(CatalogosDaGestao).Assembly,
                $"{ponte.Name} está respondendo com {servico.GetType().Name}, que não é do portal.");
        }
    }

    /// <summary>Banco fora do ar não derruba o portal: a carga responde falso e tenta de novo depois.</summary>
    [Fact]
    public async Task Catalogo_que_nao_pode_ser_lido_nao_derruba_o_portal()
    {
        var sc = new ServiceCollection();
        var catalogos = new CatalogosDaGestao(sc.BuildServiceProvider(), Microsoft.Extensions.Logging.Abstractions.NullLogger<CatalogosDaGestao>.Instance);
        Assert.False(await catalogos.RecarregarAsync());
    }

    [Fact]
    public async Task Sem_sessao_volta_ao_login_do_portal()
    {
        var r = await Cliente().SendAsync(Pedido("/gestao/", null));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/profissional/?gestao=entrar", r.Headers.Location?.OriginalString);
        // Arquivo e WebSocket sem sessão: 401, sem página.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Cliente().SendAsync(Pedido("/gestao/css/clinica.css", null, accept: "text/css"))).StatusCode);
    }

    [Theory]
    [InlineData(PerfilAcesso.Gerente)]
    [InlineData(PerfilAcesso.Recepcao)] // dez/2026: a recepção entra pela MESMA porta, com os mesmos cabeçalhos
    public async Task Gerente_e_recepcao_entram_e_a_pagina_sai_com_os_cabecalhos_de_seguranca(PerfilAcesso perfil)
    {
        var s = await Sessao(perfil);
        var r = await Cliente().SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var csp = r.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'none'", csp);
        Assert.Contains("script-src 'self'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
        Assert.StartsWith("max-age=", r.Headers.GetValues("Strict-Transport-Security").Single());
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin")); // nenhum CORS: só a própria origem
        var html = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain(s.Token, html); // o token nunca vai à página (só o resumo da sessão)
        // Homologação dez/2026: o aviso de reconexão é o nosso, em português (o do Blazor é em inglês),
        // e o arranque é do arquivo da gestão (sem navegação aprimorada, que relia a página no voltar).
        Assert.Contains("id=\"components-reconnect-modal\"", html);
        Assert.Contains("Tentando reconectar", html);
        // D110 e D144: o circuito que cai por ERRO avisa e oferece Recarregar (sem o elemento, a tela parava calada).
        Assert.Contains("id=\"blazor-error-ui\"", html);
        Assert.Contains("A tela parou por um erro", html);
        Assert.Contains("id=\"erro-da-tela-recarregar\"", html);
        Assert.Contains("autostart=\"false\"", html);
        Assert.Contains("src=\"inicio-da-gestao.js?v=", html);
        Assert.Equal(HttpStatusCode.OK, (await Cliente().SendAsync(Pedido("/gestao/inicio-da-gestao.js", s, accept: "*/*"))).StatusCode);
    }

    [Theory]
    [InlineData(PerfilAcesso.Enfermagem, "equipe", false, false)]  // a enfermagem vai ao posto, não à gestão
    [InlineData(PerfilAcesso.Profissional, "paciente", false, false)]   // médico, mas o tablet está com o paciente
    [InlineData(PerfilAcesso.Recepcao, "paciente", false, false)]   // recepção, mas o tablet está com o paciente
    [InlineData(PerfilAcesso.Gerente, "revogada", false, false)]  // saiu do portal
    [InlineData(PerfilAcesso.Gerente, "paciente", false, false)]  // tablet com o paciente
    [InlineData(PerfilAcesso.Gerente, "equipe", true, false)]     // sessão vencida
    [InlineData(PerfilAcesso.Gerente, "equipe", false, true)]     // senha trocada depois da entrada
    public async Task Sessao_que_nao_vale_para_a_gestao_volta_ao_login(PerfilAcesso perfil, string modo, bool vencida, bool senhaTrocada)
    {
        var s = await Sessao(perfil, modo, vencida ? DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds() : null, senhaTrocada);
        var r = await Cliente().SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
    }

    [Fact]
    public async Task A_recepcao_que_perde_o_perfil_cai_na_reconferencia_do_minuto()
    {
        var s = await Sessao(PerfilAcesso.Recepcao);
        using var escopo = _fabrica.Services.CreateScope();
        var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
        var id = ContratoTablet.Hash(s.Token);
        var sessao = new SessaoDoPortalNaGestao(db, TimeProvider.System);
        Assert.NotNull(await sessao.ReconferirAsync(id, default));
        var u = db.Usuarios.Single(x => x.Id == db.SessoesTablet.Single(t => t.Id == id).UsuarioId);
        u.Perfil = PerfilAcesso.Enfermagem;   // a direção trocou o perfil na tela de Acessos
        await db.SaveChangesAsync();
        Assert.Null(await sessao.ReconferirAsync(id, default));
    }

    /// <summary>
    /// Homologação 11/12/2026 (R1-B2, R5-B1, G2-A2, G2-A3, G4-A2, A19, D45): a aba aberta
    /// continuava gravando até um minuto depois do Sair, da desativação ou da troca de permissão.
    /// Agora a conferência é a CADA atividade, e a mudança de acesso também derruba a aba.
    /// </summary>
    [Theory]
    [InlineData("sair")]
    [InlineData("desativar")]
    [InlineData("permissao")]
    [InlineData("perfil")]
    public async Task A_aba_aberta_cai_na_atividade_seguinte(string oQueAconteceu)
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        using var escopo = _fabrica.Services.CreateScope();
        var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
        var portal = new SessaoDoPortalNaGestao(db, TimeProvider.System);
        var id = ContratoTablet.Hash(s.Token);
        var conexao = new SessaoDaConexao();
        conexao.Iniciar((await portal.ReconferirAsync(id, default))!, DateTimeOffset.UtcNow);
        var encerrou = 0;
        conexao.Encerrou += () => encerrou++;
        // Um segundo depois, sem mudança nenhuma: continua valendo (não há "minuto de graça" a esperar).
        Assert.Equal(TimeSpan.Zero, SessaoDaConexao.IntervaloDeConferencia);
        Assert.True(await conexao.ReconferirAsync(portal, DateTimeOffset.UtcNow));

        var sessao = db.SessoesTablet.Single(t => t.Id == id);
        var u = db.Usuarios.Single(x => x.Id == sessao.UsuarioId);
        switch (oQueAconteceu)
        {
            case "sair": sessao.Modo = "revogada"; break;
            case "desativar": u.Ativo = false; break;
            case "permissao": u.PermissoesNegadas |= Permissao.EditarPaciente; break;
            case "perfil": u.Perfil = PerfilAcesso.Recepcao; break;
        }
        await db.SaveChangesAsync();

        Assert.False(await conexao.ReconferirAsync(portal, DateTimeOffset.UtcNow));
        Assert.True(conexao.Encerrada);
        Assert.Equal(1, encerrou);
        Assert.False(conexao.Sessao.Pode(Permissao.VerAgenda));
        // Atividade seguinte da mesma aba: continua recusada, sem ir de novo ao banco.
        Assert.False(await conexao.ReconferirAsync(portal, DateTimeOffset.UtcNow));
    }

    /// <summary>
    /// D17 (homologação do PR 108, #223): o Sair da gestão ficava em "Tentando reconectar…" com a ficha à vista.
    /// No long polling (o túnel do D14), a sessão revogada dentro do circuito fazia a ida seguinte do Blazor voltar
    /// 401 nesta porta, e o aviso de saída não chegava. Agora o navegador encerra a sessão por um pedido próprio e
    /// vai ao login pela resposta; e a aba cuja conexão caiu pergunta se a sessão ainda vale.
    /// </summary>
    [Fact]
    public async Task Sair_encerra_a_sessao_pelo_proprio_pedido_e_a_aba_caida_sabe_que_ela_acabou()
    {
        var s = await Sessao(PerfilAcesso.Recepcao);
        var cliente = Cliente();
        HttpRequestMessage Sair(string? origem)
        {
            var r = Pedido("/gestao/sair", s, origem, accept: "*/*");
            r.Method = HttpMethod.Post;
            r.Content = new StringContent("");
            return r;
        }
        Task<HttpResponseMessage> Pergunta() => cliente.SendAsync(Pedido("/gestao/sessao", s, accept: "*/*"));

        Assert.Equal(HttpStatusCode.NoContent, (await Pergunta()).StatusCode);
        // Sem Origin, com "null" (o <form> sob o no-referrer) ou de outra origem: a porta recusa e a sessão continua.
        foreach (var origem in new[] { null, "null", "https://atacante.invalid" })
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.SendAsync(Sair(origem))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Pergunta()).StatusCode);

        // O Sair do navegador (fetch, Origin da gestão): 204, a sessão revogada e a saída na auditoria.
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.SendAsync(Sair(Origem))).StatusCode);
        using (var escopo = _fabrica.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            Assert.Equal("revogada", db.SessoesTablet.Single(t => t.Id == ContratoTablet.Hash(s.Token)).Modo);
            Assert.Single(db.Auditoria.Where(a => a.Acao == "GestaoWebSaiu"));
        }
        // A outra aba pergunta e ouve 401 (a sessão acabou); o segundo Sair também é 401, que o gestaoWeb.sair
        // trata como saída feita; e a página leva ao login.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pergunta()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.SendAsync(Sair(Origem))).StatusCode);
        var recarga = await cliente.SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.Redirect, recarga.StatusCode);
        // D188: quem recarrega a aba logo depois do Sair em outra aba lê que a sessão foi encerrada.
        Assert.Equal("/profissional/?gestao=encerrada", recarga.Headers.Location?.OriginalString);
    }

    /// <summary>
    /// D188: só a sessão deste aparelho revogada há pouco diz "encerrada". Vencida, com o paciente, com a senha trocada,
    /// revogada ontem, de outro aparelho ou de quem não tem a gestão: o convite para entrar, como antes (é ele que
    /// permite ao portal dizer "Seu acesso não inclui a gestão").
    /// </summary>
    [Theory]
    [InlineData("revogada agora", "encerrada")]
    [InlineData("revogada ontem", "entrar")]
    [InlineData("revogada, outro aparelho", "entrar")]
    [InlineData("vencida", "entrar")]
    [InlineData("paciente", "entrar")]
    [InlineData("senha trocada", "entrar")]
    [InlineData("sem a gestão", "entrar")]
    public async Task O_login_diz_que_a_sessao_foi_encerrada_so_quando_foi(string caso, string destino)
    {
        long Ha(double minutos) => DateTimeOffset.UtcNow.AddMinutes(-minutos).ToUnixTimeMilliseconds();
        var s = caso switch
        {
            "revogada ontem" => await Sessao(PerfilAcesso.Gerente, "revogada", Ha(24 * 60)),
            "revogada agora" or "revogada, outro aparelho" => await Sessao(PerfilAcesso.Gerente, "revogada", Ha(1)),
            "vencida" => await Sessao(PerfilAcesso.Gerente, expira: Ha(1)),
            "paciente" => await Sessao(PerfilAcesso.Gerente, "paciente"),
            "senha trocada" => await Sessao(PerfilAcesso.Gerente, senhaTrocada: true),
            _ => await Sessao(PerfilAcesso.Enfermagem)
        };
        if (caso == "revogada, outro aparelho") s = (s.Token, "aparelho-alheio");
        var r = await Cliente().SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/profissional/?gestao=" + destino, r.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Cookie_do_aparelho_de_outra_pessoa_nao_abre_a_sessao()
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        var r = await Cliente().SendAsync(Pedido("/gestao/", (s.Token, "aparelho-alheio")));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
    }

    [Fact]
    public async Task WebSocket_de_outra_origem_e_recusado()
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        var alheio = await Cliente().SendAsync(Pedido("/gestao/_blazor/negotiate?negotiateVersion=1", s, origem: "https://atacante.invalid", accept: "*/*"));
        Assert.Equal(HttpStatusCode.Forbidden, alheio.StatusCode);
        // O negotiate de verdade é POST: sem Origin, recusado.
        var post = Pedido("/gestao/_blazor/negotiate?negotiateVersion=1", s, origem: null, accept: "*/*");
        post.Method = HttpMethod.Post;
        post.Content = new StringContent("");
        Assert.Equal(HttpStatusCode.Forbidden, (await Cliente().SendAsync(post)).StatusCode);
    }

    [Fact]
    public async Task GET_da_mesma_origem_sem_Origin_passa_no_arranque()
    {
        // O navegador NÃO manda Origin num GET da mesma origem: o /_blazor/initializers do arranque vinha 403 e a
        // gestão ficava em tela branca em produção (nov/2026).
        var s = await Sessao(PerfilAcesso.Gerente);
        var r = await Cliente().SendAsync(Pedido("/gestao/_blazor/initializers", s, origem: null, accept: "*/*"));
        Assert.NotEqual(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    // ---------- D73 (#248): a folha única e o cache dos arquivos ----------

    [Fact]
    public async Task A_folha_de_estilo_chega_inteira_num_arquivo_so_e_na_mesma_ordem()
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        var r = await Cliente().SendAsync(Pedido("/gestao/css/clinica.css", s, accept: "text/css"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/css", r.Content.Headers.ContentType?.MediaType);
        var folha = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("@import url", folha);

        // Cada arquivo importado está lá, inteiro, na ordem do clinica.css (a ordem decide quem vence), e o corpo dele por último.
        var ativos = new Microsoft.Extensions.FileProviders.ManifestEmbeddedFileProvider(typeof(Clinica.Ui.Blazor.Hospedagem.IHostDaTela).Assembly, "Ativos");
        string Ler(string caminho) { using var l = new StreamReader(ativos.GetFileInfo(caminho).CreateReadStream()); return l.ReadToEnd(); }
        var importados = System.Text.RegularExpressions.Regex.Matches(Ler("css/clinica.css"), "@import url\\(\"([^\"]+)\"\\)")
            .Select(m => m.Groups[1].Value.StartsWith("../") ? m.Groups[1].Value[3..] : "css/" + m.Groups[1].Value).ToList();
        Assert.True(importados.Count > 90);
        var ate = 0;
        foreach (var caminho in importados)
        {
            var onde = folha.IndexOf(Ler(caminho), ate, StringComparison.Ordinal);
            Assert.True(onde >= 0, $"{caminho} não está na folha única, ou está fora da ordem");
            ate = onde;
        }
        Assert.True(folha.IndexOf("*,*::before,*::after{box-sizing:border-box}", ate, StringComparison.Ordinal) > ate);
    }

    [Fact]
    public async Task O_arquivo_versionado_fica_no_navegador_e_a_pagina_nunca()
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        var pagina = await Cliente().SendAsync(Pedido("/gestao/", s));
        Assert.Contains("no-store", pagina.Headers.CacheControl!.ToString());
        var html = await pagina.Content.ReadAsStringAsync();
        var enderecos = System.Text.RegularExpressions.Regex.Matches(html, "(?:src|href)=\"([^\"]+\\.(?:css|js)[^\"]*)\"").Select(m => m.Groups[1].Value).ToList();
        // Sem contar quantos são: script novo na página entra sozinho na conferência, e sem a versão ele para aqui.
        Assert.Contains(enderecos, e => e.StartsWith(ArquivosDaGestao.FolhaDeEstilo + "?v=", StringComparison.Ordinal));
        Assert.Contains(enderecos, e => e.StartsWith(ArquivosDaGestao.ScriptDoBlazor + "?v=", StringComparison.Ordinal));
        foreach (var e in enderecos)
        {
            Assert.Matches("\\?v=[0-9a-f]{16}$", e);
            var r = await Cliente().SendAsync(Pedido("/gestao/" + e, s, accept: "*/*"));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal(System.Net.Http.Headers.CacheControlHeaderValue.Parse(ArquivosDaGestao.CacheDoVersionado), r.Headers.CacheControl);
            // A porta continua na frente, e a recusa não fica guardada.
            var semSessao = await Cliente().SendAsync(Pedido("/gestao/" + e, null, accept: "*/*"));
            Assert.Equal(HttpStatusCode.Unauthorized, semSessao.StatusCode);
            Assert.Contains("no-store", semSessao.Headers.CacheControl!.ToString());
        }
    }

    [Theory]
    [InlineData("/gestao/css/clinica.css")]                      // sem versão
    [InlineData("/gestao/css/clinica.css?v=0000000000000000")]   // a versão de antes da publicação
    [InlineData("/gestao/nao-existe.js?v=0000000000000000")]
    [InlineData("/gestao/?v=0000000000000000")]
    [InlineData("/gestao/sessao?v=0000000000000000")]
    public async Task O_que_nao_e_o_arquivo_desta_versao_continua_sem_ficar_guardado(string endereco)
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        var r = await Cliente().SendAsync(Pedido(endereco, s, accept: "*/*"));
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
        Assert.DoesNotContain("immutable", r.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Tres_F5_no_minuto_nao_deixam_a_gestao_em_branco()
    {
        // Homologação (dez/2026): cada F5 pede ~100 arquivos; no balde de 300/min, o 3º F5 voltava 429
        // e a tela ficava em branco — e a clínica inteira sai pelo mesmo endereço do roteador.
        var s = await Sessao(PerfilAcesso.Gerente);
        var cliente = Cliente();
        for (var i = 0; i < LimiteDaGestao.PorMinuto + 30; i++)
        {
            var arquivo = await cliente.SendAsync(Pedido($"/gestao/clinica.css?v={i}", s, accept: "text/css"));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, arquivo.StatusCode);
        }
        var pagina = await cliente.SendAsync(Pedido("/gestao/", s));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, pagina.StatusCode);
    }

    [Fact]
    public async Task O_429_diz_quando_tentar_de_novo_e_mostra_a_pagina_em_portugues_que_volta_sozinha()
    {
        // D115 (homologação 19/12, F10.7): estourado o limite, o Chrome mostrava o "HTTP ERROR 429" cru, em inglês.
        var s = await Sessao(PerfilAcesso.Gerente);
        var cliente = Cliente();
        HttpResponseMessage r = null!;
        for (var i = 0; i <= LimiteDaGestao.PorMinuto; i++)
            r = await cliente.SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
        var espera = r.Headers.RetryAfter?.Delta;
        Assert.NotNull(espera);
        Assert.InRange(espera!.Value.TotalSeconds, 1, 60);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains(LimiteDaGestao.TituloDaEspera, html);
        Assert.Contains($"<meta http-equiv=\"refresh\" content=\"{(int)espera.Value.TotalSeconds}\" />", html);
        Assert.Contains("lang=\"pt-BR\"", html);

        // Quem não é página (o envio de um formulário, por exemplo) recebe o Retry-After e a frase curta.
        var post = new HttpRequestMessage(HttpMethod.Post, "/gestao/sair");
        post.Headers.Add("Accept", "*/*");
        post.Headers.Add("Origin", Origem);
        var recusa = await cliente.SendAsync(post);
        Assert.Equal(HttpStatusCode.TooManyRequests, recusa.StatusCode);
        Assert.NotNull(recusa.Headers.RetryAfter);
        Assert.Contains("Tente de novo", await recusa.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task O_vaivem_do_circuito_aberto_nao_gasta_o_limite_das_paginas()
    {
        // D115: no long polling (o túnel do D14), cada tecla vira duas ou três idas ao /_blazor?id=…; no balde
        // de 300 por minuto, uma pessoa digitando estourava o limite e o 429 derrubava o circuito.
        var s = await Sessao(PerfilAcesso.Gerente);
        var cliente = Cliente();
        for (var i = 0; i < LimiteDaGestao.PorMinuto + 30; i++)
        {
            var ida = await cliente.SendAsync(Pedido($"/gestao/_blazor?id=conexao-{i % 3}", s, origem: Origem, accept: "*/*"));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, ida.StatusCode);
        }
        var pagina = await cliente.SendAsync(Pedido("/gestao/", s));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, pagina.StatusCode);
    }

    [Theory]
    [InlineData("/_blazor", "?id=abc", true)]
    [InlineData("/_blazor", "", false)]
    [InlineData("/_blazor/negotiate", "?negotiateVersion=1", false)]
    [InlineData("/_blazor/initializers", "", false)]
    [InlineData("/", "?id=abc", false)]
    public void So_o_vaivem_do_circuito_aberto_vai_ao_balde_do_circuito(string caminho, string consulta, bool doCircuito)
    {
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        ctx.Request.Method = "POST";
        ctx.Request.Path = caminho;
        ctx.Request.QueryString = new Microsoft.AspNetCore.Http.QueryString(consulta);
        Assert.Equal(doCircuito, LimiteDaGestao.TransporteDoCircuito(ctx));
    }

    [Theory]
    [InlineData("GET", "/clinica.css", true)]
    [InlineData("HEAD", "/_framework/blazor.web.js", true)]
    [InlineData("GET", "/", false)]
    [InlineData("GET", "/financeiro/caixa", false)]
    [InlineData("GET", "/_blazor/initializers", false)]
    [InlineData("POST", "/clinica.css", false)]
    public void So_arquivo_estatico_fica_fora_do_limite(string metodo, string caminho, bool fora)
    {
        var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        ctx.Request.Method = metodo;
        ctx.Request.Path = caminho;
        Assert.Equal(fora, LimiteDaGestao.ArquivoEstatico(ctx));
    }

    /// <summary>
    /// Homologação dez/2026 (Recepção): /gestao/acessos e /gestao/qualquer-coisa davam página em
    /// branco. O endereço que nomeia uma tela abre a gestão nela (?tela=, e a moldura só a mostra a
    /// quem a alcança); o resto ganha uma página em português com o caminho de volta.
    /// </summary>
    [Fact]
    public async Task Endereco_desconhecido_nao_da_pagina_em_branco()
    {
        var s = await Sessao(PerfilAcesso.Recepcao);
        var tela = await Cliente().SendAsync(Pedido("/gestao/acessos", s));
        Assert.Equal(HttpStatusCode.Redirect, tela.StatusCode);
        Assert.Equal("/gestao/?tela=acessos", tela.Headers.Location!.OriginalString);

        var nada = await Cliente().SendAsync(Pedido("/gestao/qualquer-coisa", s));
        Assert.Equal(HttpStatusCode.NotFound, nada.StatusCode);
        var html = await nada.Content.ReadAsStringAsync();
        Assert.Contains("Endereço não encontrado", html);
        Assert.Contains("href=\"/gestao/\"", html);
        Assert.Equal("nosniff", nada.Headers.GetValues("X-Content-Type-Options").Single()); // a página nova passa pelos mesmos cabeçalhos

        // Arquivo e API continuam com o 404 seco — a página é só para quem navega.
        var arquivo = await Cliente().SendAsync(Pedido("/gestao/css/nao-existe.css", s, accept: "text/css"));
        Assert.Equal(HttpStatusCode.NotFound, arquivo.StatusCode);
        Assert.Equal(0, (await arquivo.Content.ReadAsByteArrayAsync()).Length);

        // E sem sessão o endereço desconhecido continua voltando ao login, antes de tudo.
        var semSessao = await Cliente().SendAsync(Pedido("/gestao/qualquer-coisa", null));
        Assert.Equal(HttpStatusCode.Redirect, semSessao.StatusCode);
        Assert.Equal("/profissional/?gestao=entrar", semSessao.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("acessos", "acessos")]
    [InlineData("auditoria-atendimento", "auditoria-atendimento")]
    [InlineData("", null)]
    [InlineData("Acessos", null)]
    [InlineData("../x", null)]
    [InlineData("a b", null)]
    [InlineData("<script>", null)]
    public void So_chave_com_forma_de_chave_vem_do_endereco(string texto, string? esperado)
        => Assert.Equal(esperado, NavegacaoDaGestao.ChaveValida(texto));

    [Fact]
    public async Task Caminho_fora_de_gestao_nao_e_deste_processo()
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        Assert.Equal(HttpStatusCode.NotFound, (await Cliente().SendAsync(Pedido("/profissional/", s))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Cliente().SendAsync(Pedido("/", s))).StatusCode);
    }

    [Fact]
    public async Task Com_a_chave_ligada_a_gestao_so_abre_para_quem_ativou_o_segundo_fator()
    {
        var s = await Sessao(PerfilAcesso.Gerente);
        using var escopo = _fabrica.Services.CreateScope();
        var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
        var id = ContratoTablet.Hash(s.Token);
        var exige = new SessaoDoPortalNaGestao(db, TimeProvider.System, new OpcoesDaGestaoWeb(ExigirSegundoFator: true));
        var padrao = new SessaoDoPortalNaGestao(db, TimeProvider.System, new OpcoesDaGestaoWeb(ExigirSegundoFator: false));

        Assert.NotNull(await padrao.ReconferirAsync(id, default));   // desligada: entra só com a senha
        Assert.Null(await exige.ReconferirAsync(id, default));       // ligada: sem autenticador, não entra
        var usuarioId = db.SessoesTablet.Single(x => x.Id == id).UsuarioId;
        db.SegundosFatoresPortal.Add(new SegundoFatorPortal { UsuarioId = usuarioId, SegredoProtegido = "x", AtivadoEm = 1 });
        await db.SaveChangesAsync();
        Assert.NotNull(await exige.ReconferirAsync(id, default));    // ativou: entra
    }

    // ── Quanto dura o login (dez/2026) — docs/gestao-web.md. ──────────────────────────────────────────────

    private static long EmHoras(double horas) => DateTimeOffset.UtcNow.AddHours(horas).ToUnixTimeMilliseconds();

    private async Task<SessaoTablet> NoBanco(string token)
    {
        using var escopo = _fabrica.Services.CreateScope();
        return await escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>().SessoesTablet.AsNoTracking()
            .SingleAsync(x => x.Id == ContratoTablet.Hash(token));
    }

    /// <summary>A mesma gestão, com o endereço (ou a configuração) trocado, sobre o mesmo banco de teste.</summary>
    private WebApplicationFactory<Program> Gestao(string origem, string? dias = null) => _fabrica.WithWebHostBuilder(b =>
    {
        b.UseSetting("Gestao:Origem", origem);
        if (dias is not null) b.UseSetting(DuracaoDaSessao.ChaveDias, dias);
    });

    private static HttpClient Cliente(WebApplicationFactory<Program> f)
        => f.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("https://localhost") });

    [Theory]
    [InlineData(null)]
    [InlineData("30")] // configurada por engano na produção: o endereço decide, e a chave é ignorada
    public async Task Na_producao_a_sessao_continua_de_2_horas_sem_renovar(string? dias)
    {
        var expira = EmHoras(0.5);
        var s = await Sessao(PerfilAcesso.Gerente, expira: expira);
        await using var f = Gestao(Origem, dias);
        var r = await Cliente(f).SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.DoesNotContain(r.Headers.TryGetValues("Set-Cookie", out var c) ? c : [], x => x.StartsWith(CookiesDoPortal.Sessao + "="));
        Assert.Equal(expira, (await NoBanco(s.Token)).ExpiraEm);
    }

    /// <summary>A sessão aberta na versão anterior (2 h fixas) e ainda viva também é prolongada ao abrir a página.</summary>
    [Fact]
    public async Task Na_homologacao_abrir_a_gestao_renova_o_banco_e_o_cookie()
    {
        var s = await Sessao(PerfilAcesso.Gerente, expira: EmHoras(0.5));
        await using var f = Gestao("https://homologacao.exemplo.invalid");

        // Arquivo não reenvia cookie; a página, sim: o MESMO token, com as opções do login.
        var arquivo = await Cliente(f).SendAsync(Pedido("/gestao/inicio-da-gestao.js", s, accept: "*/*"));
        Assert.False(arquivo.Headers.Contains("Set-Cookie"));
        var r = await Cliente(f).SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cookie = Assert.Single(r.Headers.GetValues("Set-Cookie"), x => x.StartsWith(CookiesDoPortal.Sessao + "="));
        Assert.StartsWith($"{CookiesDoPortal.Sessao}={s.Token};", cookie);
        foreach (var opcao in new[] { "path=/", "secure", "httponly", "samesite=strict" })
            Assert.Contains("; " + opcao, cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        var segundos = long.Parse(System.Text.RegularExpressions.Regex.Match(cookie, "max-age=([0-9]+)").Groups[1].Value);
        Assert.InRange(segundos, 30 * 86400 - 120, 30 * 86400);

        // O uso seguinte não grava de novo: menos de uma hora foi consumida.
        var renovada = (await NoBanco(s.Token)).ExpiraEm;
        Assert.InRange(renovada, EmHoras(30 * 24 - 1), EmHoras(30 * 24));
        await Cliente(f).SendAsync(Pedido("/gestao/", s));
        Assert.Equal(renovada, (await NoBanco(s.Token)).ExpiraEm);
    }

    [Theory]
    [InlineData("vencida")]
    [InlineData("revogada")]
    [InlineData("paciente")]
    [InlineData("desativado")]
    [InlineData("senha")]
    public async Task Na_homologacao_a_sessao_que_acabou_nao_ressuscita(string caso)
    {
        var expira = EmHoras(caso == "vencida" ? -0.1 : 0.5);
        var s = await Sessao(PerfilAcesso.Gerente, caso is "revogada" or "paciente" ? caso : "equipe", expira, senhaTrocada: caso == "senha");
        if (caso == "desativado")
        {
            using var escopo = _fabrica.Services.CreateScope();
            var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
            (await db.Usuarios.SingleAsync(u => "aparelho-" + u.Login == s.Aparelho)).Ativo = false;
            await db.SaveChangesAsync();
        }
        await using var f = Gestao("https://homologacao.exemplo.invalid");
        var r = await Cliente(f).SendAsync(Pedido("/gestao/", s));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.False(r.Headers.Contains("Set-Cookie"));
        Assert.Equal(expira, (await NoBanco(s.Token)).ExpiraEm);
    }

    /// <summary>A tela aberta o dia inteiro, sem recarregar: cada atividade da conexão Blazor também renova.</summary>
    [Fact]
    public async Task A_atividade_da_conexao_renova_e_o_Sair_continua_encerrando()
    {
        var s = await Sessao(PerfilAcesso.Gerente, expira: EmHoras(0.5));
        var id = ContratoTablet.Hash(s.Token);
        using var escopo = _fabrica.Services.CreateScope();
        var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
        var portal = new SessaoDoPortalNaGestao(db, TimeProvider.System, null, DuracaoDaSessao.Do(true, null));
        var conexao = new SessaoDaConexao();
        conexao.Iniciar(new(id, await db.Usuarios.SingleAsync(u => "aparelho-" + u.Login == s.Aparelho), EmHoras(0.5)), DateTimeOffset.UtcNow);
        Assert.True(await conexao.ReconferirAsync(portal, DateTimeOffset.UtcNow));
        Assert.True((await NoBanco(s.Token)).ExpiraEm > EmHoras(29 * 24));

        await portal.RevogarAsync(id, default);
        Assert.False(await conexao.ReconferirAsync(portal, DateTimeOffset.UtcNow));
        Assert.Equal("revogada", (await NoBanco(s.Token)).Modo);
        Assert.True((await NoBanco(s.Token)).ExpiraEm <= EmHoras(0));
    }
}
