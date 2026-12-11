using System.Text.RegularExpressions;
using Bunit;
using Clinica.Application.Formatacao;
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
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A 2ª rodada da homologação da Recepção de 11/12/2026: o que a reteste da rodada única
/// (<c>correcoes-20261211/recepcao.md</c>) achou ainda aberto. Um teste por item, contra a
/// regra que a tela usa. Só dados fictícios.
/// </summary>
public sealed class HomologacaoRecepcaoSobrasTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly AgendaService _agenda;
    private readonly int _prof;

    private static DateTime Hoje(int hora, int minuto = 0) => HoraDaClinica.Agora().Date.AddHours(hora).AddMinutes(minuto);

    public HomologacaoRecepcaoSobrasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var prof = new Profissional { Nome = "Dra. Teste" };
        _db.Profissionais.Add(prof);
        _db.SaveChanges();
        _prof = prof.Id;
        _repo = new ClinicaRepositorio(_db);
        _agenda = new AgendaService(_repo, new AtendimentoService(_repo));
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<int> PacienteAsync(string nome = "Fictício Sobra")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p.Id;
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }

    // ───────────── 1. R18-A2: o texto não presume o paciente na frente ─────────────

    /// <summary>
    /// O balcão marca também por TELEFONE: "enquanto o paciente está aqui" não vale para quem está
    /// do outro lado da linha. Nenhum texto de tela (string, não comentário) da Recepção pode presumir.
    /// </summary>
    [Fact]
    public void R18_A2_nenhum_texto_de_tela_presume_o_paciente_no_balcao()
    {
        var proibido = new Regex("\"[^\"]*(paciente está aqui|com o paciente aqui|enquanto ele está aqui|e o paciente está aqui|cobre a guia agora)[^\"]*\"",
            RegexOptions.IgnoreCase);
        var raiz = Raiz();
        var achados = new[] { "src/Clinica.Application", "src/Clinica.Ui.Blazor" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(raiz, p), "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".razor"))
            .SelectMany(f => File.ReadLines(f).Select((linha, i) => (f, i, linha)))
            .Where(x => !x.linha.TrimStart().StartsWith("//") && !x.linha.TrimStart().StartsWith("*")
                        && proibido.IsMatch(x.linha)
                        // "por que este paciente está aqui hoje" é a pergunta clínica do prontuário, não o balcão.
                        && !x.linha.Contains("por que este paciente está aqui hoje"))
            .Select(x => $"{Path.GetRelativePath(raiz, x.f)}:{x.i + 1}")
            .ToList();

        achados.Should().BeEmpty();
    }

    [Fact]
    public void R18_A2_o_selo_do_pacote_no_fim_e_da_guia_pendente_falam_em_proximo_contato()
    {
        var selos = SelosDaFila.Montar(EtapaFila.Aguardando, termoPendente: false, termoAConferir: false,
            guiaPendente: true, sessoesUsadas: 9, sessoesContratadas: 10, atrasoMinutos: null, encerradoEm: null);

        selos.Select(s => s.Dica).Should().Contain(d => d.Contains("peça o documento ao paciente no próximo contato"))
            .And.Contain(d => d.Contains("combine a próxima compra com o paciente no próximo contato"))
            .And.NotContain(d => d.Contains("aqui"));
    }

    [Fact]
    public void R18_A2_o_aviso_de_guias_pendentes_do_marcar_fala_em_proximo_contato()
    {
        var pendente = new PendenciaCodigo(1, 1, "Paciente fictício", default, default, OrdemCodigo.Segundo,
            new DateOnly(2026, 12, 1), default, 10, default, null);

        var aviso = AtendimentoDoBalcaoNaTela.AvisoPendencias([pendente], naoConformidades: 0);

        aviso.Should().Contain("peça o documento ao paciente no próximo contato")
            .And.Contain("2ª guia de").And.NotContain("agora");
    }

    // ───────────── 2. Pacote: o mesmo teto de valor do catálogo ─────────────

    [Fact]
    public async Task Venda_de_pacote_acima_de_50_mil_e_recusada_no_servico_e_avisada_na_tela()
    {
        var paciente = await PacienteAsync();
        var pacotes = new PacoteService(_repo);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        PacotePaciente Venda(decimal valor) => new()
        {
            PacienteId = paciente, Nome = "Pacote fictício", Tipo = TipoPacote.Sessoes, SessoesContratadas = 2,
            Valor = valor, DataCompra = hoje
        };

        (await FluentActions.Awaiting(() => pacotes.RegistrarVendaAsync(Venda(99_999_999m)))
            .Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(TetosDoParticular.RecusaValor);
        _db.ChangeTracker.Clear();
        (await _db.PacotesPaciente.CountAsync()).Should().Be(0, "nada foi gravado");

        (await pacotes.RegistrarVendaAsync(Venda(TetosDoParticular.ValorMaximo))).Id.Should().BeGreaterThan(0, "o teto em si vale");

        var opcao = new OpcaoDePacote(1, "Pacote fictício", 1000m);
        var aVista = new PacotesNaTela.EscolhaDePagamento(true, FormaPagamento.Pix, null, null, "1", null, null, hoje.AddDays(30));
        PacotesNaTela.ConferirVenda(3, opcao, false, "99.999.999,00", hoje, aVista, out _, out _, out var erro).Should().BeFalse();
        erro.Should().Be(TetosDoParticular.RecusaValor);
        PacotesNaTela.ConferirVenda(3, opcao, false, "1.500,00", hoje, aVista, out var valor, out _, out erro).Should().BeTrue();
        valor.Should().Be(1500m);
        erro.Should().BeNull();
    }

    // ───────────── 3. Cancelar quem está EM ATENDIMENTO: recusa já na 1ª etapa ─────────────

    [Fact]
    public async Task Cancelar_em_atendimento_e_recusado_antes_da_pergunta_e_a_frase_nao_diz_no_local()
    {
        var paciente = await PacienteAsync();
        var ag = await _agenda.AgendarAsync(paciente, Hoje(8), ModalidadeAtendimento.AcupunturaSimples, null,
            profissionalId: _prof, duracaoMinutos: 30, particular: true);
        (await _agenda.RecusaAntesDeCancelarAsync(ag.Id)).Should().BeNull("marcado pode ser cancelado");

        await _agenda.RegistrarChegadaAsync(ag.Id, "recepcao", Hoje(7, 44));
        (await _agenda.RecusaAntesDeCancelarAsync(ag.Id)).Should().BeNull("no local ainda pode, com o aviso na pergunta");

        await _agenda.IniciarAtendimentoAsync(ag.Id, "medica", Hoje(8, 2));
        (await _agenda.RecusaAntesDeCancelarAsync(ag.Id)).Should().Contain("em atendimento").And.Contain("08:02");

        RegraDaFalta.AvisoNoLocal("Fictício Sobra", emAtendimento: true).Should().Contain("em atendimento").And.NotContain("no local");
        RegraDaFalta.AvisoNoLocal("Fictício Sobra").Should().Contain("no local");
    }

    // ───────────── 4. Fechamento do PARTICULAR não fala em guia ─────────────

    [Fact]
    public void Fechamento_de_particular_nao_diz_que_a_guia_existe()
    {
        var r = new ResultadoFechamento(new Atendimento(), null, null, [], ["O pagamento NÃO foi registrado"]);

        FechamentoSessaoNaTela.TituloDosAvisosDe(ehParticular: true).Should().NotContainEquivalentOf("guia");
        FechamentoSessaoNaTela.MensagemDosAvisos(r, ehParticular: true).Should()
            .StartWith("O atendimento particular foi concluído, MAS:").And.NotContainEquivalentOf("guia existe");
        FechamentoSessaoNaTela.MensagemDosAvisos(r).Should().StartWith("O atendimento foi concluído e a guia existe, MAS:");
    }

    // ───────────── 5. O botão do Marcar diz o ano ─────────────

    [Fact]
    public void R2_A1_o_botao_e_o_resumo_do_Marcar_mostram_o_ano()
    {
        var quando = AtendimentoDoBalcaoNaTela.QuandoPorExtenso(new DateOnly(2020, 1, 1), "14:30");
        quando.Should().Be("qua, 01/01/2020 às 14:30");
        AtendimentoDoBalcaoNaTela.QuandoPorExtenso(new DateOnly(2026, 12, 29), null).Should().Be("ter, 29/12/2026");
        AtendimentoDoBalcaoNaTela.RotuloDoBotao(true, false, 0, quando, null).Should().Be("Marcar qua, 01/01/2020 às 14:30");
    }

    // ───────────── 7. A recusa aparece onde a pessoa está olhando ─────────────

    [Fact]
    public void Aviso_de_erro_novo_rola_ate_ele_uma_vez_e_o_de_informacao_nao()
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var erro = ctx.RenderComponent<Aviso>(p => p.Add(a => a.Tom, "erro").Add(a => a.Texto, "Valor acima do teto (fictício)"));
        ctx.JSInterop.Invocations.Count(i => i.Identifier == "clinicaJanela.mostrarAviso").Should().Be(1);

        erro.SetParametersAndRender(p => p.Add(a => a.Texto, "Valor acima do teto (fictício)"));
        ctx.JSInterop.Invocations.Count(i => i.Identifier == "clinicaJanela.mostrarAviso").Should().Be(1, "o mesmo texto não rola de novo");

        erro.SetParametersAndRender(p => p.Add(a => a.Texto, "Outra recusa (fictícia)"));
        ctx.JSInterop.Invocations.Count(i => i.Identifier == "clinicaJanela.mostrarAviso").Should().Be(2, "recusa nova rola");

        ctx.RenderComponent<Aviso>(p => p.Add(a => a.Tom, "info").Add(a => a.Texto, "Só informação"));
        ctx.JSInterop.Invocations.Count(i => i.Identifier == "clinicaJanela.mostrarAviso").Should().Be(2, "informação não puxa a tela");
    }

    [Fact]
    public void O_script_rola_so_dentro_de_uma_janela_e_so_o_necessario()
    {
        var ativos = new ManifestEmbeddedFileProvider(typeof(IHostDaTela).Assembly, "Ativos");
        using var leitor = new StreamReader(ativos.GetFileInfo("js/janela.js").CreateReadStream());
        var js = leitor.ReadToEnd();

        js.Should().Contain("mostrarAviso: function (el)")
            .And.Contain("el.closest('[role=dialog]')")
            .And.Contain("block: 'nearest'");
    }
}
