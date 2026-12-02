using System.Text.RegularExpressions;
using Clinica.Atualizacao;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A atualização só em segundo plano, a instalação só ao fechar e a trava contra o laço de
/// atualização (dez/2026). O laço de out/2026: a instalação falhava, o Velopack reabria a versão
/// antiga, ela achava a mesma novidade e reiniciava de novo — sem memória entre aberturas.
/// </summary>
public sealed class TravaDeAtualizacaoTests : IDisposable
{
    private readonly string pasta = Path.Combine(Path.GetTempPath(), "trava-atualizacao-" + Guid.NewGuid().ToString("N"));
    private string Arquivo => Path.Combine(pasta, "app.json");
    private static readonly DateTime Agora = new(2026, 12, 2, 13, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true);
    }

    private sealed class AppDeMentira(string? instalada, string? noFeed) : IAtualizadorDoApp
    {
        public string? VersaoInstalada { get; set; } = instalada;
        public string? NoFeed { get; set; } = noFeed;
        public int Procuras, Downloads, Agendamentos;
        public Exception? FalhaNaProcura;

        public Task<string?> ProcurarAsync()
        {
            Procuras++;
            return FalhaNaProcura is { } ex ? Task.FromException<string?>(ex) : Task.FromResult(NoFeed);
        }

        public Task BaixarAsync() { Downloads++; return Task.CompletedTask; }
        public void InstalarAoFechar() => Agendamentos++;
    }

    private (AtualizacaoAoFechar Fluxo, List<string> Log) Fluxo(DateTime agora)
    {
        var log = new List<string>();
        return (new AtualizacaoAoFechar(new TravaDeAtualizacao(Arquivo), (c, e) => log.Add(c + ": " + e.Message), () => agora), log);
    }

    [Fact]
    public async Task Versao_nova_baixa_e_agenda_para_o_fechamento_e_grava_a_tentativa()
    {
        var app = new AppDeMentira("1.2.64", "1.2.65");
        var (fluxo, log) = Fluxo(Agora);

        Assert.Equal("1.2.65", await fluxo.VerificarAsync(app));

        Assert.Equal((1, 1), (app.Downloads, app.Agendamentos));
        Assert.Equal("1.2.65", fluxo.Agendada);
        var r = new TravaDeAtualizacao(Arquivo).Ler()!;
        Assert.Equal(("1.2.65", "1.2.64", Agora), (r.Agendada, r.De, r.AgendadaEmUtc));
        Assert.Empty(log);

        // O ciclo de 30 min não agenda de novo na mesma sessão (nem procura).
        Assert.Null(await fluxo.VerificarAsync(app));
        Assert.Equal((1, 1), (app.Procuras, app.Agendamentos));
    }

    [Theory]
    [InlineData("1.2.65", "1.2.65")] // a mesma: não reaplica
    [InlineData("1.2.65", "1.2.64")] // menor: sem downgrade
    [InlineData("1.2.65", "1.2.65-beta.1")] // pré-lançamento da mesma é menor
    public async Task Nunca_agenda_versao_que_nao_e_maior_que_a_instalada(string instalada, string noFeed)
    {
        var app = new AppDeMentira(instalada, noFeed);
        var (fluxo, log) = Fluxo(Agora);

        Assert.Null(await fluxo.VerificarAsync(app));

        Assert.Equal((0, 0), (app.Downloads, app.Agendamentos));
        Assert.Contains("não é maior", Assert.Single(log));
    }

    [Fact]
    public async Task Instalacao_que_falhou_suspende_a_mesma_versao_por_24h_e_vai_ao_log()
    {
        // Sessão 1: agenda a 1.2.65 para o fechamento.
        await Fluxo(Agora).Fluxo.VerificarAsync(new AppDeMentira("1.2.64", "1.2.65"));

        // Sessão 2, uma hora depois: o app abriu AINDA na 1.2.64 — a instalação falhou.
        var app = new AppDeMentira("1.2.64", "1.2.65");
        var (fluxo, log) = Fluxo(Agora.AddHours(1));
        Assert.Null(await fluxo.VerificarAsync(app));
        Assert.Equal((0, 0), (app.Downloads, app.Agendamentos));
        Assert.Equal(2, log.Count);
        Assert.Contains("não foi instalada", log[0]);
        Assert.Contains("suspensa", log[1]);
        var r = new TravaDeAtualizacao(Arquivo).Ler()!;
        Assert.Equal(("1.2.65", Agora.AddHours(24)), (r.Suspensa, r.SuspensaAteUtc));
        Assert.Null(r.Agendada);

        // O ciclo de 30 min não repete a mesma frase no log.
        Assert.Null(await fluxo.VerificarAsync(app));
        Assert.Equal(2, log.Count);

        // Sessão 3, 23 h depois da tentativa: ainda suspensa.
        var (fluxo3, _) = Fluxo(Agora.AddHours(23));
        Assert.Null(await fluxo3.VerificarAsync(app));
        Assert.Equal(0, app.Agendamentos);

        // Sessão 4, 24 h depois: uma nova tentativa (e só uma).
        var (fluxo4, _) = Fluxo(Agora.AddHours(24));
        Assert.Equal("1.2.65", await fluxo4.VerificarAsync(app));
        Assert.Equal(1, app.Agendamentos);
    }

    [Fact]
    public async Task Versao_mais_nova_que_a_suspensa_pode_ser_agendada_no_mesmo_dia()
    {
        await Fluxo(Agora).Fluxo.VerificarAsync(new AppDeMentira("1.2.64", "1.2.65"));
        var app = new AppDeMentira("1.2.64", "1.2.66");
        var (fluxo, _) = Fluxo(Agora.AddHours(1));

        Assert.Equal("1.2.66", await fluxo.VerificarAsync(app));
        Assert.Equal(1, app.Agendamentos);
    }

    [Fact]
    public async Task Instalacao_que_deu_certo_apaga_a_memoria()
    {
        await Fluxo(Agora).Fluxo.VerificarAsync(new AppDeMentira("1.2.64", "1.2.65"));
        var app = new AppDeMentira("1.2.65", null);
        var (fluxo, log) = Fluxo(Agora.AddHours(1));

        Assert.Null(await fluxo.VerificarAsync(app));

        Assert.Empty(log);
        Assert.Equal(new TravaDeAtualizacao.Registro(), new TravaDeAtualizacao(Arquivo).Ler());
    }

    [Fact]
    public void No_maximo_uma_tentativa_por_versao_por_dia_mesmo_sem_abertura_entre_elas()
    {
        // Outra instância do app (ou memória que a abertura não resolveu): a mesma versão agendada
        // há menos de 24 h não é agendada de novo.
        var trava = new TravaDeAtualizacao(Arquivo);
        trava.Registrar("1.2.64", "1.2.65", Agora);

        Assert.Contains("uma tentativa por dia", trava.MotivoParaNaoAgendar("1.2.64", "1.2.65", Agora.AddHours(5)));
        Assert.Null(trava.MotivoParaNaoAgendar("1.2.64", "1.2.65", Agora.AddHours(24)));
    }

    [Fact]
    public async Task Exe_portatil_nao_procura_nem_agenda()
    {
        var app = new AppDeMentira(null, "9.9.9");
        Assert.Null(await Fluxo(Agora).Fluxo.VerificarAsync(app));
        Assert.Equal((0, 0), (app.Procuras, app.Agendamentos));
    }

    [Fact]
    public async Task Falha_de_rede_vai_ao_log_e_nao_lanca()
    {
        var app = new AppDeMentira("1.2.64", null) { FalhaNaProcura = new HttpRequestException("sem rede") };
        var (fluxo, log) = Fluxo(Agora);

        Assert.Null(await fluxo.VerificarAsync(app));
        Assert.Contains("sem rede", Assert.Single(log));
        Assert.Null(fluxo.Agendada);
    }

    [Fact]
    public void Arquivo_ilegivel_vale_como_sem_registro()
    {
        Directory.CreateDirectory(pasta);
        File.WriteAllText(Arquivo, "{não é json");
        var trava = new TravaDeAtualizacao(Arquivo);

        Assert.Null(trava.ConferirAbertura("1.2.64", Agora));
        Assert.Null(trava.MotivoParaNaoAgendar("1.2.64", "1.2.65", Agora));
    }

    [Theory]
    [InlineData("1.2.10", "1.2.9", 1)]
    [InlineData("1.2.65", "1.2.65", 0)]
    [InlineData("1.3.0", "1.2.99", 1)]
    [InlineData("1.2.65", "1.2.65-rc.1", 1)]
    [InlineData("1.2.65-rc.2", "1.2.65-rc.10", -1)]
    [InlineData("1.2.65+abc", "1.2.65", 0)]
    [InlineData("2.0", "1.9.9", 1)]
    public void Compara_versoes_como_o_velopack(string a, string b, int sinal)
        => Assert.Equal(sinal, Math.Sign(VersaoDoApp.Comparar(a, b)));

    // ── "Não reinicia na abertura": o que a abertura dos cinco apps FAZ, lido do código. ──

    [Fact]
    public void A_abertura_dos_cinco_apps_nao_reinicia_nem_espera_a_atualizacao()
    {
        var raiz = Raiz();
        var suite = File.ReadAllText(Path.Combine(raiz, "src/Clinica.Desktop.Shell/Shell/AtualizadorSuite.cs"));
        var suiteApp = File.ReadAllText(Path.Combine(raiz, "src/Clinica.Desktop.Shell/Shell/SuiteApp.cs"));
        var faturamento = File.ReadAllText(Path.Combine(raiz, "src/Clinica.Desktop/App.xaml.cs"));
        var updateService = File.ReadAllText(Path.Combine(raiz, "src/Clinica.Desktop/UpdateService.cs"));
        var velopack = File.ReadAllText(Path.Combine(raiz, "src/Clinica.Desktop.Shell/Atualizacao/AtualizadorVelopack.cs"));

        // A suíte não tem nenhum caminho que reinicie: nem na abertura, nem no ciclo.
        Assert.DoesNotContain("ApplyUpdatesAndRestart", suite);
        Assert.DoesNotContain("ApplyUpdatesAndRestart", velopack);
        // A abertura dispara e segue: sem await, sem "return" condicionado à atualização.
        Assert.Matches(@"_ = AtualizadorSuite\.AtualizarEmSegundoPlano\(\);", suiteApp);
        Assert.DoesNotContain("AtualizarNaAberturaAsync", suiteApp + faturamento + suite + updateService);
        // O faturamento só reinicia pelo botão "Atualizar" (AplicarEReiniciar), escolha de quem usa.
        Assert.Single(Regex.Matches(updateService, @"\.ApplyUpdatesAndRestart\("));
        Assert.Contains("public static void AplicarEReiniciar()", updateService);
        // A instalação ao fechar não reabre o app (uma instalação que falha relançava a versão antiga).
        Assert.Contains("restart: false", velopack);
        Assert.Contains("WaitExitThenApplyUpdates", velopack);
    }

    [Theory]
    [InlineData("Clinica.Recepcao")]
    [InlineData("Clinica.Financeiro")]
    [InlineData("Clinica.Gerente")]
    [InlineData("Clinica.Clinico")]
    [InlineData("Clinica.Desktop")]
    public void O_velopack_nao_instala_sozinho_na_partida(string app)
    {
        // Ligada (o padrão), a partida aplica o pacote já baixado e reinicia — a cada abertura,
        // inclusive um que já falhou. Quem instala é o nosso fluxo, ao fechar e com a trava.
        var programa = File.ReadAllText(Path.Combine(Raiz(), "src", app, "Program.cs"));
        Assert.Contains("VelopackApp.Build().SetAutoApplyOnStartup(false).Run();", programa);
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
