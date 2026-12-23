using System.IO.Compression;
using Bunit;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Telas;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests.Homologacao20261223;

/// <summary>
/// D278 (homologação de 23/12/2026): na web, exportar o prontuário e escolher a pasta da cópia só respondiam "isto só
/// existe no aplicativo" DEPOIS do clique (a clínica inteira, depois até da confirmação de perigo). Agora o prontuário
/// de uma pessoa baixa num .zip, e o que precisa de pasta nasce desligado, com a frase ao lado.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ExportarNoNavegadorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private const string DaPessoa = "Exportar o prontuário desta pessoa", DaClinica = "Exportar a clínica inteira";
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public ExportarNoNavegadorTests(BancoDasTelas banco)
    {
        _banco = banco;
        System.Globalization.CultureInfo.CurrentCulture = new("pt-BR");
        System.Globalization.CultureInfo.CurrentUICulture = new("pt-BR");
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public void Na_web_o_prontuario_de_uma_pessoa_baixa_num_zip_que_abre_e_fica_na_trilha()
    {
        var (id, nome) = NovoPaciente("Fictício Zípora Exportada");
        var soltar = new TaskCompletionSource();
        var host = new HostDoNavegador { Segurar = soltar.Task };
        using var ctx = HostDoNavegador.Contexto(_banco, host);
        var tela = Escolher(ctx, nome);

        // Clique duplo: enquanto o primeiro baixa, o segundo não pode baixar de novo, e a trilha espera o arquivo sair.
        Clicar(tela, DaPessoa);
        Esperar(() => host.Baixados.Count == 1);
        Botao(tela, DaPessoa).HasAttribute("disabled").Should().BeTrue();
        Botao(tela, DaPessoa).Click();
        Acessos(id).Should().Be(0, "o arquivo ainda não saiu");
        soltar.SetResult();
        Esperar(() => tela.Markup.Contains("Exportação baixada em") && tela.Markup.Contains("1 acesso registrado"));

        host.PastasPedidas.Should().Be(0, "o navegador não tem pasta para escolher");
        var arquivo = host.Baixados.Should().ContainSingle().Subject;
        arquivo.Caminho.Should().MatchRegex(@"^download:prontuario-\d{4}-\d\d-\d\d-\d{4}\.zip$", "o nome do paciente não vai no nome do arquivo");
        using var zip = new ZipArchive(new MemoryStream(arquivo.Conteudo));
        zip.Entries.Select(e => e.Name).Should().Equal(Exportacao(id).Select(a => a.Nome)).And.Contain("LEIA-ME.txt");
        foreach (var (entrada, esperado) in zip.Entries.Zip(Exportacao(id)).Where(p => p.First.Name.EndsWith(".csv")))
        {
            using var lido = new MemoryStream();
            using (var fluxo = entrada.Open()) fluxo.CopyTo(lido);
            lido.ToArray().Should().Equal(GuardaDoProntuarioNaTela.Bytes(esperado.Conteudo), $"{entrada.Name} é o mesmo CSV da pasta");
        }
        Acessos(id).Should().Be(1);
        tela.Markup.Should().NotContain("download:");
    }

    [Fact]
    public void Download_que_falhou_nao_entra_na_trilha_e_a_tela_diz_por_que()
    {
        var (id, nome) = NovoPaciente("Fictício Yara Semarquivo");
        var host = new HostDoNavegador { FalhaAoGravar = "O navegador não aceitou o download. Tente de novo." };
        using var ctx = HostDoNavegador.Contexto(_banco, host);
        var tela = Escolher(ctx, nome);

        Clicar(tela, DaPessoa);
        Esperar(() => tela.Markup.Contains("Não foi possível exportar: O navegador não aceitou o download."));

        Acessos(id).Should().Be(0, "nada saiu");
        Botao(tela, DaPessoa).HasAttribute("disabled").Should().BeFalse("dá para tentar de novo");
    }

    [Fact]
    public void Na_web_a_clinica_inteira_nasce_desligada_e_diz_onde_se_faz()
    {
        using var ctx = HostDoNavegador.Contexto(_banco, new HostDoNavegador());
        var tela = Abrir(ctx, typeof(GuardaDoProntuario));

        Botao(tela, DaClinica).HasAttribute("disabled").Should().BeTrue();
        tela.Find(".gua-so-no-app").TextContent.Should().Be(GuardaDoProntuarioNaTela.ClinicaInteiraSoNoAplicativo);
    }

    [Fact]
    public void No_aplicativo_a_pasta_continua_sendo_pedida_e_desistir_dela_nao_exporta()
    {
        var (id, nome) = NovoPaciente("Fictício Xênia Napasta");
        var desiste = new HostDoNavegador { NoNavegador = false };
        using (var ctx = HostDoNavegador.Contexto(_banco, desiste))
        {
            var tela = Escolher(ctx, nome);
            Botao(tela, DaClinica).HasAttribute("disabled").Should().BeFalse();
            tela.FindAll(".gua-so-no-app").Should().BeEmpty();
            Clicar(tela, DaPessoa);
            Esperar(() => desiste.PastasPedidas > 0);
            desiste.Baixados.Should().BeEmpty();
            Acessos(id).Should().Be(0);
        }

        var escolhe = new HostDoNavegador { NoNavegador = false, Pasta = "/teste" };
        using (var ctx = HostDoNavegador.Contexto(_banco, escolhe))
        {
            var tela = Escolher(ctx, nome);
            Clicar(tela, DaPessoa);
            Esperar(() => tela.Markup.Contains("Exportação gravada em /teste"));
            escolhe.Baixados.Select(b => Path.GetFileName(b.Caminho)).Should().Equal(Exportacao(id).Select(a => a.Nome));
            Acessos(id).Should().Be(1);
        }
    }

    [Fact]
    public void Na_web_a_pasta_da_copia_nasce_desligada_e_a_copia_baixada_diz_so_o_nome_do_arquivo()
    {
        var host = new HostDoNavegador();
        using var ctx = HostDoNavegador.Contexto(_banco, host);
        var tela = Abrir(ctx, typeof(ConfiguracoesDaClinica));

        Botao(tela, "Escolher pasta…").HasAttribute("disabled").Should().BeTrue();
        Botao(tela, "Copiar agora").HasAttribute("disabled").Should().BeTrue("a pasta é do computador da clínica, não do servidor");
        tela.FindAll(".campo-dica").Select(d => d.TextContent).Should().Contain(ConfiguracoesDaClinicaNaTela.PastaSoNoAplicativo);

        Clicar(tela, "Salvar cópia em…");
        Esperar(() => tela.Markup.Contains("gravados em backup-clinica-"));
        host.Baixados.Should().ContainSingle().Which.Caminho.Should().StartWith("download:backup-clinica-");
        tela.Markup.Should().NotContain("download:");
    }

    [Fact]
    public void No_aplicativo_a_pasta_da_copia_continua_ligada()
    {
        var host = new HostDoNavegador { NoNavegador = false };
        using var ctx = HostDoNavegador.Contexto(_banco, host);
        var tela = Abrir(ctx, typeof(ConfiguracoesDaClinica));

        Botao(tela, "Copiar agora").HasAttribute("disabled").Should().BeFalse();
        Clicar(tela, "Escolher pasta…");
        Esperar(() => host.PastasPedidas == 1);
    }

    [Theory]
    [InlineData(true, "Salvar cópia em…")]
    [InlineData(false, "Copiar agora")]
    public void A_faixa_da_copia_desligada_manda_clicar_no_que_funciona_ali(bool noNavegador, string botao)
        => ConfiguracoesDaClinicaNaTela.CopiaAutomaticaDesligada(noNavegador).Should().Contain("DESLIGADA").And.EndWith($"clicar em {botao}.");

    // ==================== apoio ====================

    private (int Id, string Nome) NovoPaciente(string nome)
    {
        using var db = Db();
        var p = new Paciente { Nome = nome, Convenio = Convenio.Personalizado, ConvenioCodigo = "Particular" };
        db.Add(p);
        db.SaveChanges();
        return (p.Id, nome);
    }

    private IReadOnlyList<ArquivoExportado> Exportacao(int pacienteId)
    {
        using var db = Db();
        return new ExportacaoProntuarioService(new ClinicaRepositorio(db)).ExportarAsync(pacienteId).GetAwaiter().GetResult();
    }

    private int Acessos(int pacienteId)
    {
        using var db = Db();
        var acao = $"{AcessoProntuarioService.PrefixoAcao}:{OrigemAcessoProntuario.ExportacaoTitular}";
        return db.Set<EventoAuditoria>().Count(e => e.PacienteId == pacienteId && e.Acao == acao);
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private static IRenderedComponent<Raiz> Abrir(TestContext ctx, Type qual)
    {
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, qual));
        Esperar(() => tela.FindAll("button").Count > 0 && !tela.Markup.Contains("class=\"esqueleto\""));
        return tela;
    }

    /// <summary>Abre a guarda e escolhe o paciente pela busca, como a pessoa faz.</summary>
    private static IRenderedComponent<Raiz> Escolher(TestContext ctx, string nome)
    {
        var tela = Abrir(ctx, typeof(GuardaDoProntuario));
        tela.Find(".gua-seletor input").Input(nome);
        Esperar(() => tela.FindAll("[role=option]").Any(o => o.TextContent.Contains(nome)));
        tela.FindAll("[role=option]").First(o => o.TextContent.Contains(nome)).Click();
        Esperar(() => tela.FindAll("button").Any(b => b.TextContent.Trim() == DaPessoa));
        return tela;
    }

    private static AngleSharp.Dom.IElement Botao(IRenderedComponent<Raiz> tela, string rotulo)
        => tela.FindAll("button").Single(b => b.TextContent.Trim() == rotulo);

    private static void Clicar(IRenderedComponent<Raiz> tela, string rotulo)
    {
        var botao = Botao(tela, rotulo);
        botao.HasAttribute("disabled").Should().BeFalse($"\"{rotulo}\" está ligado");
        botao.Click();
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo) { if (condicao()) return; Thread.Sleep(50); }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }
}
