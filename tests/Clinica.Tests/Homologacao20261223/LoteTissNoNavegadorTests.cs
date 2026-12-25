using Bunit;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D269 (homologação de 23/12/2026): com mais de um lote no período, a tela pedia uma PASTA, que o navegador não tem, e
/// respondia "nenhum lote foi criado" para sempre. Na web cada lote baixa o seu XML; no aplicativo a pasta continua.
/// Cada caso usa um período antigo só seu, para a semente da prévia não entrar na conta.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class LoteTissNoNavegadorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public LoteTissNoNavegadorTests(BancoDasTelas banco)
    {
        _banco = banco;
        System.Globalization.CultureInfo.CurrentCulture = new("pt-BR");
        System.Globalization.CultureInfo.CurrentUICulture = new("pt-BR");
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Duas_operadoras_baixam_um_XML_cada_uma_sem_pedir_pasta()
    {
        var dia = new DateOnly(2019, 3, 12);
        var amil = Guia(dia, Convenio.Amil, "Amil", TipoCodigo.Acupuntura);
        var petrobras = Guia(dia, Convenio.Petrobras, "Petrobras", TipoCodigo.Acupuntura);
        var host = new HostDoNavegador();
        using var ctx = Contexto(host);
        var (lotes, sequencia) = Estado();

        var tela = Gerar(ctx, dia);
        Concluir(tela);

        host.PastasPedidas.Should().Be(0, "o navegador não tem pasta para escolher");
        Estado().Should().Be((lotes + 2, sequencia + 2));
        host.Baixados.Select(b => b.Caminho).Should().Equal(
            $"download:TISS-Lote-{sequencia:000000}-Amil.xml",
            $"download:TISS-Lote-{sequencia + 1:000000}-{ExportacaoLoteTiss.NomeSeguroDeArquivo(CatalogoConvenios.Nome("Petrobras"))}.xml");
        host.Baixados.Should().OnlyContain(b => b.Texto.Contains("mensagemTISS"));
        LoteDe(amil).Should().Be(sequencia);
        LoteDe(petrobras).Should().Be(sequencia + 1);
        tela.Markup.Should().Contain("2 lotes gerados").And.Contain("Se algum arquivo não baixar").And.NotContain("download:");
    }

    [Fact]
    public void Petrobras_com_consulta_e_SP_SADT_no_periodo_baixa_um_XML_de_cada_modelo()
    {
        var dia = new DateOnly(2019, 5, 14);
        var consulta = Guia(dia, Convenio.Petrobras, "Petrobras", TipoCodigo.Acupuntura, conferida: null);
        var bsv = Guia(dia, Convenio.Petrobras, "Petrobras", TipoCodigo.Bsv, conferida: GuiaAnsNaBaixa.ModeloGuiaSpSadt);
        var host = new HostDoNavegador();
        using var ctx = Contexto(host);
        var (lotes, sequencia) = Estado();

        var tela = Gerar(ctx, dia);
        Concluir(tela);

        host.PastasPedidas.Should().Be(0);
        Estado().Should().Be((lotes + 2, sequencia + 2), $"a tela disse: {string.Join(" | ", tela.FindAll(".pagina .aviso").Select(a => a.TextContent.Trim()))}");
        host.Baixados.Should().HaveCount(2);
        host.Baixados.Select(b => b.Caminho).Should().OnlyHaveUniqueItems().And.OnlyContain(c => c.StartsWith("download:TISS-Lote-"));
        LoteDe(consulta).Should().NotBe(LoteDe(bsv));
        // Um modelo por arquivo: o guiasTISS do padrão leva um tipo só (D56).
        host.Baixados.Single(b => b.Caminho.EndsWith("consultas.xml")).Texto.Should().Contain("guiaConsulta").And.NotContain("guiaSP-SADT");
        host.Baixados.Single(b => b.Caminho.EndsWith("SP-SADT.xml")).Texto.Should().Contain("guiaSP-SADT").And.NotContain("guiaConsulta");
    }

    /// <summary>Sem a janela da pasta, desistir é cancelar uma das perguntas: em nenhuma delas nasce lote nem se gasta número.</summary>
    [Fact]
    public void Cancelar_em_qualquer_pergunta_nao_cria_lote_nem_gasta_numero()
    {
        var dia = new DateOnly(2019, 7, 9);
        Guia(dia, Convenio.Amil, "Amil", TipoCodigo.Acupuntura);
        Guia(dia, Convenio.Petrobras, "Petrobras", TipoCodigo.Acupuntura);
        var antes = Estado();

        var canceladas = new List<string>();
        for (var pular = 0; pular < 8; pular++)
        {
            var host = new HostDoNavegador();
            using var ctx = Contexto(host);
            var tela = Gerar(ctx, dia);
            for (var i = 0; i < pular; i++) Responder(tela, sim: true);
            if (Pergunta(tela) is not { } titulo || Estado() != antes) break; // acabaram as perguntas antes de gerar

            Responder(tela, sim: false);
            Esperar(() => Terminou(tela));
            canceladas.Add(titulo);
            Estado().Should().Be(antes, $"cancelar em \"{titulo}\" não cria lote");
            host.Baixados.Should().BeEmpty();
            tela.Markup.Should().Contain("cancelada");
        }

        canceladas.Should().StartWith("Um lote por operadora").And.Contain("Este XML não passa no padrão TISS");
    }

    [Fact]
    public void No_aplicativo_continua_pedindo_a_pasta_e_desistir_dela_nao_cria_lote()
    {
        var dia = new DateOnly(2019, 9, 10);
        Guia(dia, Convenio.Amil, "Amil", TipoCodigo.Acupuntura);
        Guia(dia, Convenio.Petrobras, "Petrobras", TipoCodigo.Acupuntura);
        var antes = Estado();

        var desiste = new HostDoNavegador { NoNavegador = false, Pasta = null };
        using (var ctx = Contexto(desiste))
        {
            var tela = Gerar(ctx, dia);
            Concluir(tela);
            desiste.PastasPedidas.Should().Be(1);
            tela.Markup.Should().Contain("nenhum lote foi criado");
            Estado().Should().Be(antes);
        }

        var escolhe = new HostDoNavegador { NoNavegador = false, Pasta = "/teste" };
        using (var ctx = Contexto(escolhe))
        {
            var tela = Gerar(ctx, dia);
            Concluir(tela);
            escolhe.PastasPedidas.Should().Be(1);
            escolhe.Baixados.Should().HaveCount(2).And.OnlyContain(b => b.Caminho.StartsWith("/teste"));
            tela.Markup.Should().Contain("2 lotes gerados em /teste");
        }
    }

    // ==================== apoio ====================

    private int Guia(DateOnly dia, Convenio familia, string codigo, TipoCodigo tipo, string? conferida = "sem")
    {
        using var db = Db();
        var nova = new CodigoFaturamento
        {
            Tipo = tipo, Ordem = OrdemCodigo.Primeiro, Status = StatusCodigo.Baixado, DataPrevistaFaturamento = dia,
            DataBaixa = dia.AddDays(1), NumeroGuiaReal = Guid.NewGuid().ToString("N")[..8],
            // "sem" = baixada só com o número; null = conferida como guia de consulta; "sp-sadt" = conferida como SP/SADT.
            GuiaAns = conferida == "sem" ? null : new GuiaTissConsulta
            {
                ModeloGuia = conferida, RegistroAns = "422631", NumeroCarteira = "000000000001", NomeBeneficiario = "Fictício",
                CodigoPrestadorNaOperadora = "12345678000190", Cnes = GuiaAnsNaBaixa.CnesDeQuemNaoTem, NomeProfissional = "Dra. Fictícia",
                ConselhoProfissional = "06", NumeroConselho = "521234", UfConselho = "33", Cbos = "225105",
                IndicacaoAcidente = GuiaAnsNaBaixa.AcidentePadrao, RegimeAtendimento = GuiaAnsNaBaixa.RegimePadrao, DataAtendimento = dia,
                CodigoTabela = GuiaAnsNaBaixa.TabelaPadrao, TipoConsulta = "1", CodigoProcedimento = "10101012", ValorProcedimento = 139m,
                DescricaoProcedimento = "Procedimento fictício", TipoAtendimento = "03", CaraterAtendimento = "1"
            }
        };
        db.Add(new Atendimento
        {
            Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, Codigos = { nova },
            Paciente = new Paciente { Nome = $"Fictício {codigo} {dia:ddMMyyyy}", Convenio = familia, ConvenioCodigo = codigo, Carteirinha = "000000000001" }
        });
        db.SaveChanges();
        return nova.Id;
    }

    private int? LoteDe(int codigoId)
    {
        using var db = Db();
        return db.Set<CodigoFaturamento>().Where(c => c.Id == codigoId).Select(c => (int?)c.Lote!.Numero).Single();
    }

    private (int Lotes, int Sequencia) Estado()
    {
        using var db = Db();
        return (db.Set<LoteTiss>().Count(),
            new ParametrosService(new ClinicaRepositorio(db)).ObterProximoNumeroLoteTissAsync().GetAwaiter().GetResult());
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext Contexto(IHostDaTela host) => HostDoNavegador.Contexto(_banco, host);

    /// <summary>Abre a tela, põe o período do dia e clica duas vezes em gerar: o segundo clique não vale outro lote.</summary>
    private static IRenderedComponent<Raiz> Gerar(TestContext ctx, DateOnly dia)
    {
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(LotesTiss)));
        Esperar(() => tela.FindAll("button").Any(EhGerar) && !tela.Markup.Contains("class=\"esqueleto\""));
        tela.FindAll("input[type=date]")[0].Change($"{dia:yyyy-MM-dd}");
        tela.FindAll("input[type=date]")[1].Change($"{dia:yyyy-MM-dd}");
        var gerar = tela.FindAll("button").First(EhGerar);
        gerar.Click();
        try { gerar.Click(); } catch (Bunit.ElementNotFoundException) { } catch (Bunit.Rendering.UnknownEventHandlerIdException) { }
        Esperar(() => Pergunta(tela) is not null);
        return tela;
    }

    /// <summary>O botão com o nome de sempre e clicável: enquanto gera, ele diz "Gerando…" e fica desligado.</summary>
    private static bool EhGerar(AngleSharp.Dom.IElement b) => b.TextContent.Trim() == "Gerar lote TISS (.xml)" && !b.HasAttribute("disabled");

    private static bool Terminou(IRenderedComponent<Raiz> tela) => Pergunta(tela) is null && tela.FindAll("button").Any(EhGerar);

    private static string? Pergunta(IRenderedComponent<Raiz> tela)
        => tela.FindAll("[role=alertdialog]").LastOrDefault()?.QuerySelector("h2")?.TextContent.Trim();

    /// <summary>Responde a pergunta que está no ar e espera a seguinte, ou o fim da exportação.</summary>
    private static void Responder(IRenderedComponent<Raiz> tela, bool sim)
    {
        var antes = Pergunta(tela);
        var botoes = tela.FindAll("[role=alertdialog] .modal-rodape button");
        (sim ? botoes[^1] : botoes[0]).Click();
        Esperar(() => (Pergunta(tela) is { } p && p != antes) || Terminou(tela));
    }

    private static void Concluir(IRenderedComponent<Raiz> tela)
    {
        for (var i = 0; i < 10 && Pergunta(tela) is not null; i++) Responder(tela, sim: true);
        Esperar(() => Terminou(tela) && !tela.Markup.Contains("class=\"esqueleto\""));
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo) { if (condicao()) return; Thread.Sleep(50); }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }
}
