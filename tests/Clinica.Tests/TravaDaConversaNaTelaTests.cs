using AngleSharp.Dom;
using Bunit;
using Clinica.Application.Abstracoes;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PreviaBlazor;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A TRAVA DA CONVERSA NA TELA (dez/2026, decisão do dono: "duas pessoas diferentes não podem responder a mesma conversa"),
/// na MESMA <see cref="Raiz"/> e com o MESMO CRM de mentira da prévia: com a trava de outra pessoa o campo vira a faixa
/// (só a nota interna), a linha ganha o selo, a corrida (o 409 no meio do envio) devolve o texto ao rascunho, e a faixa
/// some sozinha na batida de 7 s quando a trava solta.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class TravaDaConversaNaTelaTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly TestContext _ctx = new();

    public TravaDaConversaNaTelaTests(BancoDasTelas banco)
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(banco.Conexao));
        CrmDeMentira.Registrar(_ctx.Services);
        _ctx.Services.AddTelasBlazor();
        _ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _ctx.Dispose();
    }

    private CrmDeMentira Crm => (CrmDeMentira)_ctx.Services.GetRequiredService<IClienteDoCrm>();

    private IRenderedComponent<Raiz> Abrir()
    {
        var tipo = typeof(IHostDaTela).Assembly.GetType("Clinica.Ui.Blazor.Telas.ConversasDoWhatsApp")!;
        var tela = _ctx.RenderComponent<Raiz>(p => p.Add(r => r.Tela, tipo));
        tela.WaitForAssertion(() => tela.FindAll(".wa-linha").Should().NotBeEmpty(), Prazo);
        return tela;
    }

    private static void AbrirConversa(IRenderedComponent<Raiz> tela, string nome)
    {
        ListaDoWhatsAppNaTela.Abrir(tela, nome);
        tela.WaitForAssertion(() => tela.Find(".wa-cab-quem h2").TextContent.Should().Contain(nome), Prazo);
    }

    private static void Tecla(IRenderedComponent<Raiz> tela, Func<IElement> achar, string tecla)
        => tela.InvokeAsync(() => achar().KeyDown(new KeyboardEventArgs { Key = tecla })).GetAwaiter().GetResult();

    [Fact]
    public async Task Com_a_trava_de_outra_pessoa_o_campo_vira_a_faixa_e_so_a_nota_passa()
    {
        // Na semente, a Bruna está respondendo a Alzira.
        var tela = Abrir();
        tela.WaitForAssertion(() => ListaDoWhatsAppNaTela.Linha(tela, "Alzira").QuerySelector(".wa-respondendo")!.TextContent.Should().Be("Bruna respondendo"), Prazo);
        // No lugar do "Aguardando": a Alzira espera desde ontem, mas a Bruna já está nela (e os dois juntos espremiam a opção).
        ListaDoWhatsAppNaTela.Linha(tela, "Alzira").QuerySelector(".wa-aguardando").Should().BeNull();
        ListaDoWhatsAppNaTela.Linha(tela, "Alzira").QuerySelector(".wa-linha-opcao")!.TextContent.Should().Be("Outras especialidades");
        AbrirConversa(tela, "Alzira");

        tela.WaitForAssertion(() => tela.Find(".wa-travada strong").TextContent.Should().Be("Bruna está respondendo esta conversa"), Prazo);
        tela.Find(".wa-travada .wa-janela-texto").TextContent.Should().MatchRegex("Libera às \\d\\d:\\d\\d se parar de responder");
        tela.FindAll(".wa-escrever").Should().BeEmpty("o campo, o clipe, o microfone e o Enviar saem: nada vai ao paciente");
        tela.FindAll(".wa-travada button").Select(b => b.TextContent.Trim()).Should().Equal("Nota interna");
        // O Resolver de quem não tem a trava não é o primário e diz que a trava continua (QA da Design, rodada 3).
        var resolver = tela.Find(".wa-botao-resolver");
        resolver.ClassList.Should().NotContain("primario");
        resolver.GetAttribute("title").Should().Be("Tira a conversa da lista, mas não solta a trava: Bruna continua respondendo");

        // O menu do balão não leva nada ao paciente: Responder e Reagir dizem por quê.
        tela.Clicar(() => tela.FindAll(".wa-m.recebida .wa-balao-menu").Last());
        tela.WaitForAssertion(() => tela.Find(".menu-contexto"), Prazo);
        foreach (var rotulo in new[] { "Responder", "Reagir…" })
        {
            var item = tela.FindAll(".menu-contexto [role=menuitem]").Single(b => b.TextContent.Contains(rotulo));
            item.GetAttribute("aria-disabled").Should().Be("true", rotulo);
            item.GetAttribute("title").Should().Be("Bruna está respondendo esta conversa", rotulo);
        }
        tela.Clicar(() => tela.Find(".menu-contexto-fundo"));

        // A nota interna passa.
        tela.Clicar(() => tela.Find(".wa-travada button"));
        tela.WaitForAssertion(() => tela.Find(".wa-escrever.nota textarea"), Prazo);
        // Na nota, a volta não promete "responder": com a trava de outra pessoa ela volta à faixa (QA da Design, rodada 3).
        tela.FindAll(".wa-escrever-abas button").Select(b => b.TextContent.Trim()).Should().Contain("Voltar à conversa").And.NotContain("Voltar a responder");
        tela.Digitar(() => tela.Find(".wa-escrever.nota textarea"), "Bruna, ela quer voltar depois da viagem.");
        tela.Clicar(() => tela.Find(".wa-enviar"));
        tela.WaitForAssertion(() => tela.Find(".wa-travada"), Prazo); // guardada, a faixa volta
        var alzira = await Crm.AbrirConversaAsync(0, CrmDeMentira.Ids.Alzira);
        alzira.Notes.Should().Contain(n => n.Text == "Bruna, ela quer voltar depois da viagem.");
        alzira.Messages.Should().NotContain(m => m.Direction == "out" && m.AgentId == CrmDeMentira.Eu);
    }

    [Fact]
    public async Task Na_corrida_o_409_mostra_a_frase_e_o_texto_volta_ao_rascunho_e_a_batida_solta()
    {
        var tela = Abrir();
        AbrirConversa(tela, "Maria");
        tela.Digitar(() => tela.Find(".wa-escrever textarea"), "Maria, temos terça às 9h.");
        // A Bruna enviou primeiro (o CRM decide na escrita): a tela ainda não sabe.
        Crm.Travar(CrmDeMentira.Ids.Maria, "bruna");
        Tecla(tela, () => tela.Find(".wa-escrever textarea"), "Enter");

        tela.WaitForAssertion(() => tela.Find(".wa-travada strong").TextContent.Should().Be("Bruna está respondendo esta conversa"), Prazo);
        tela.Find(".wa-recado").TextContent.Trim().Should().StartWith("Bruna está respondendo esta conversa. Libera às ");
        tela.Find(".wa-travada").TextContent.Should().Contain("Seu rascunho está guardado.");
        tela.FindAll(".wa-falhou").Should().BeEmpty("não fica balão \"Não enviada · Reenviar\": reenviar daria no mesmo 409");
        (await Crm.AbrirConversaAsync(0, CrmDeMentira.Ids.Maria)).Messages.Should().NotContain(m => m.Text == "Maria, temos terça às 9h.");

        // 15 minutos depois (no relógio da prévia), a batida de 7 s traz a linha sem a trava: o campo volta com o texto.
        Crm.PassarTempo(TimeSpan.FromMinutes(15));
        tela.WaitForAssertion(() => tela.Find(".wa-escrever textarea").GetAttribute("value").Should().Be("Maria, temos terça às 9h."), Prazo);
        tela.FindAll(".wa-travada").Should().BeEmpty();
        ListaDoWhatsAppNaTela.Linha(tela, "Maria").QuerySelector(".wa-respondendo").Should().BeNull();
    }

    [Fact]
    public async Task O_409_de_outra_escrita_tambem_preserva_o_rascunho_e_a_trava_chega_pela_batida()
    {
        var tela = Abrir();
        AbrirConversa(tela, "João");
        tela.Digitar(() => tela.Find(".wa-escrever textarea"), "Seu João, mando amanhã cedo.");
        Crm.Travar(CrmDeMentira.Ids.Joao, "bruna");
        // "Enviar mais tarde": a escrita comum (GravarNoCrmAsync) também conhece o 409 da trava.
        tela.Clicar(() => tela.Find(".wa-mais-tarde"));
        tela.WaitForAssertion(() => tela.Find(".wa-agendar .wa-opcao"), Prazo);
        tela.Clicar(() => tela.FindAll(".wa-agendar .wa-opcao").First());

        tela.WaitForAssertion(() => tela.Find(".wa-travada"), Prazo);
        tela.Find(".wa-recado").TextContent.Trim().Should().StartWith("Bruna está respondendo esta conversa.");
        (await Crm.AbrirConversaAsync(0, CrmDeMentira.Ids.Joao)).Scheduled.Should().BeNullOrEmpty();

        // Sem ninguém clicar: a trava solta e a faixa some na batida; a trava nova de outra conversa chega por ela.
        Crm.PassarTempo(TimeSpan.FromMinutes(15));
        tela.WaitForAssertion(() => tela.Find(".wa-escrever textarea").GetAttribute("value").Should().Be("Seu João, mando amanhã cedo."), Prazo);
        Crm.Travar(CrmDeMentira.Ids.Joao, "bruna");
        tela.WaitForAssertion(() => tela.Find(".wa-travada"), Prazo);
    }

    /// <summary>
    /// D15 (#219): o navegador manda o "Dia e hora" com segundos ("…T14:35:00"). Um formato sem eles recusava a data, o campo
    /// voltava a vazio e o Agendar nunca ligava. D259: o campo avisa a data pronta, não cada tecla, e o Agendar sem data responde.
    /// </summary>
    [Fact]
    public async Task O_dia_e_hora_escolhidos_ficam_no_campo_e_agendam_para_aquela_hora()
    {
        var tela = Abrir();
        AbrirConversa(tela, "João");
        tela.Digitar(() => tela.Find(".wa-escrever textarea"), "Seu João, até já.");
        tela.Clicar(() => tela.Find(".wa-mais-tarde"));
        tela.WaitForAssertion(() => tela.Find(".wa-agendar-campo input"), Prazo);
        tela.Clicar(() => tela.Find(".wa-agendar-campo button"));
        tela.WaitForAssertion(() => tela.Find(".wa-recado").TextContent.Should().Contain("Informe o dia e a hora do envio."), Prazo);
        (await Crm.AbrirConversaAsync(0, CrmDeMentira.Ids.Joao)).Scheduled.Should().BeNullOrEmpty("sem dia e hora não há o que agendar");

        var quando = DateTime.Now.AddMinutes(30);
        var digitado = quando.ToString("yyyy-MM-dd'T'HH:mm':00'", System.Globalization.CultureInfo.InvariantCulture);
        tela.InvokeAsync(() => tela.Find(".wa-agendar-campo input").Change(digitado)).GetAwaiter().GetResult();
        tela.WaitForAssertion(() => tela.Find(".wa-agendar-campo input").GetAttribute("value").Should().Be(digitado), Prazo);

        tela.Clicar(() => tela.Find(".wa-agendar-campo button"));
        tela.WaitForAssertion(() => tela.FindAll(".wa-agendar-campo").Should().BeEmpty(), Prazo);
        var agendada = (await Crm.AbrirConversaAsync(0, CrmDeMentira.Ids.Joao)).Scheduled.Should().ContainSingle(a => a.Text == "Seu João, até já.").Subject;
        agendada.At.LocalDateTime.Should().Be(new DateTime(quando.Year, quando.Month, quando.Day, quando.Hour, quando.Minute, 0));
    }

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
