using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Application.Tablet;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Rodada 2 da homologação (dez/2026) — trilha de auditoria, importação de pacientes e
/// conferência de documentos. Dados fictícios. Cada teste nomeia o item da planilha.
/// </summary>
public class Rodada2AuditoriaImportarDocsTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public Rodada2AuditoriaImportarDocsTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private static string RaizDoRepositorio()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Clinica.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }

    private static string Ler(params string[] partes) => File.ReadAllText(Path.Combine([RaizDoRepositorio(), .. partes]));

    // ============================================================ trilha: paciente e período

    [Fact]
    public void G1_A5_nome_digitado_sem_escolher_paciente_nao_consulta_e_explica()
    {
        var aviso = TrilhaDeAuditoriaNaTela.AvisoPacienteNaoEscolhido(null, "  Paciente Ficticio ");
        aviso.Should().Contain("\"Paciente Ficticio\"").And.Contain("Escolha o paciente na lista");

        TrilhaDeAuditoriaNaTela.AvisoPacienteNaoEscolhido(7, "Paciente Ficticio").Should().BeNull();
        TrilhaDeAuditoriaNaTela.AvisoPacienteNaoEscolhido(null, "   ").Should().BeNull();
    }

    [Fact]
    public void G1_D12_periodo_que_comeca_depois_de_hoje_avisa_o_ano()
    {
        var hoje = new DateOnly(2026, 12, 11);
        TrilhaDeAuditoriaNaTela.AvisoDePeriodoFuturo(new DateOnly(2027, 12, 1), hoje)
            .Should().Contain("01/12/2027").And.Contain("Confira o ano");
        TrilhaDeAuditoriaNaTela.AvisoDePeriodoFuturo(hoje, hoje).Should().BeNull();
        TrilhaDeAuditoriaNaTela.AvisoDePeriodoFuturo(null, hoje).Should().BeNull();
    }

    [Fact]
    public void A_tela_da_trilha_pede_a_escolha_e_o_limpar_apaga_o_nome()
    {
        var razor = Ler("src", "Clinica.Ui.Blazor", "Telas", "Gestao", "TrilhaDeAuditoria.razor");
        razor.Should().Contain("AvisoPacienteNaoEscolhido").And.Contain("_seletor?.Limpar()")
            .And.Contain("AvisoDePeriodoFuturo").And.Contain("AcaoDoFiltro");
        Ler("src", "Clinica.Ui.Blazor", "Componentes", "SeletorDePaciente.razor")
            .Should().Contain("TermoChanged").And.Contain("public void Limpar()");
    }

    // ============================================================ trilha: ação em português

    [Theory]
    [InlineData("ProntuarioAcessado:Atendimento", "Prontuário acessado — Atendimento")]
    [InlineData("GestaoWebEntrou", "Entrou na gestão web")]
    [InlineData("TabletEntrada", "Entrou no portal do tablet")]
    [InlineData("UsuarioAlterado", "Usuário alterado")]
    public void G5_D2_a_acao_se_le_em_portugues(string codigo, string rotulo)
        => TrilhaDeAuditoriaNaTela.RotuloDaAcao(codigo).Should().Be(rotulo);

    /// <summary>
    /// D50 (homologação do PR 108): TODO código de ação gravado no código (<c>Acao = "…"</c>) sai
    /// com acento. A conferência pega as terminações que, em português, sempre levam acento
    /// (-ção, -ções, -são, -ência, -ário, -ório) e as palavras que a homologação viu sem acento.
    /// </summary>
    [Fact]
    public void D50_toda_acao_gravada_no_codigo_sai_com_acento()
    {
        var raiz = Path.Combine(RaizDoRepositorio(), "src");
        var codigos = Directory.EnumerateFiles(raiz, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "Acao = \"([A-Z][A-Za-z0-9]+)\"")
                .Select(m => m.Groups[1].Value))
            .Distinct().ToList();
        codigos.Should().HaveCountGreaterThan(100, "a varredura precisa achar os códigos de ação");

        var semAcento = new System.Text.RegularExpressions.Regex(
            "\\b\\w*(cao|coes|sao|encia|ario|arios|orio)\\b|\\b(presenca|endereco|orcamento|politica|serie|convenio|convenios|"
            + "excluido|excluida|substituido|automatica|horarios|clinico|historico)\\b");
        var achados = codigos.Select(c => (c, r: TrilhaDeAuditoriaNaTela.RotuloDaAcao(c)))
            .Where(x => semAcento.IsMatch(x.r.ToLowerInvariant()))
            .Select(x => $"{x.c} → {x.r}").ToList();
        achados.Should().BeEmpty();
        TrilhaDeAuditoriaNaTela.RotuloDaAcao("PresencaConfirmada").Should().Be("Presença confirmada");
    }

    /// <summary>
    /// D257 (reteste do PR 112): a varredura do D50 só lia <c>Acao = "…"</c>, e o código que nasce num
    /// "cond ? A : B", passa por um método ou leva o nome do tipo ficava de fora dela. Aqui entram TODOS
    /// os nomes compostos dos arquivos que gravam auditoria, e nenhuma palavra que pede acento sai sem ele.
    /// </summary>
    [Theory]
    [InlineData("EstoqueSaida", "Estoque saída")]
    [InlineData("MesFechado", "Mês fechado")]
    [InlineData("MesReaberto", "Mês reaberto")]
    [InlineData("PrecoConvenioCriado", "Preço convênio criado")]
    [InlineData("TabletVersoesAnamnese", "Tablet versões anamnese")]
    public void D257_as_cinco_acoes_da_homologacao_saem_com_acento(string codigo, string rotulo)
        => TrilhaDeAuditoriaNaTela.RotuloDaAcao(codigo).Should().Be(rotulo);

    [Fact]
    public void D257_nome_composto_de_quem_grava_auditoria_nao_sai_sem_acento()
    {
        var raiz = Path.Combine(RaizDoRepositorio(), "src");
        var codigos = new[] { "Clinica.Application", "Clinica.Infrastructure" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(raiz, p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText)
            .Where(t => t.Contains("EventoAuditoria") || t.Contains("Auditar("))
            .SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t, "\"([A-Z][a-z]+(?:[A-Z][a-z]+)+)\"")
                .Select(m => m.Groups[1].Value))
            .Concat(Enum.GetNames<Clinica.Domain.Entities.TipoMovimentoEstoque>().Select(t => "Estoque" + t))
            .Distinct().ToList();
        codigos.Should().Contain(["MesFechado", "PrecoConvenioCriado", "TabletVersoesAnamnese", "EstoqueSaida"]);

        var semAcento = new System.Text.RegularExpressions.Regex(
            "\\b(\\w*(cao|coes|sao|soes|encia|encias|ario|arios|orio|orios)|saida|saidas|mes|preco|precos|aliquota|catalogo|"
            + "conteudo|copia|diaria|inicio|padrao|proximo|regiao|responsavel|ultimo|ultima|minimo|maximo|periodo|midia|"
            + "cabecalho|cartao|botao|razao|servico|tecnico|codigo|codigos|numero|rotulo)\\b");
        codigos.Select(c => (c, r: TrilhaDeAuditoriaNaTela.RotuloDaAcao(c)))
            .Where(x => semAcento.IsMatch(x.r.ToLowerInvariant()))
            .Select(x => $"{x.c} → {x.r}").Should().BeEmpty();
    }

    private static readonly string[] Conhecidas =
        ["UsuarioAlterado", "UsuarioCriado", "ProntuarioAcessado:Atendimento", "ProntuarioAcessado:Ficha", "BaixaGuia"];

    [Theory]
    [InlineData("usuário alterado", "UsuarioAlterado")]
    [InlineData("USUARIO ALTERADO", "UsuarioAlterado")]
    [InlineData("Usuário", "Usuario")]
    [InlineData("Prontuário acessado", "ProntuarioAcessado:")]
    [InlineData("Baixa da guia", "BaixaGuia")]
    [InlineData("  Glosa ", "Glosa")]
    public void G9_D2_a_frase_digitada_no_filtro_acha_o_codigo(string digitado, string esperado)
        => TrilhaDeAuditoriaNaTela.AcaoDoFiltro(digitado, Conhecidas).Should().Be(esperado);

    [Fact]
    public void G9_D2_a_lista_do_filtro_mostra_frases_sem_repetir()
    {
        var rotulos = TrilhaDeAuditoriaNaTela.RotulosDoFiltro(["UsuarioAlterado", "UsuarioAlterado", "BaixaGuia"]);
        rotulos.Should().Equal("Baixa da guia", "Usuário alterado");
        TrilhaDeAuditoriaNaTela.AcaoDoFiltro("  ", Conhecidas).Should().BeNull();
    }

    [Fact]
    public void G5_D2_a_linha_guarda_o_codigo_para_o_csv_e_a_dica()
    {
        var linha = TrilhaDeAuditoriaNaTela.Linha(new EventoAuditoria
        {
            Acao = "GestaoWebEntrou", Operador = "hml.gerente", DataHora = new DateTime(2026, 12, 11, 9, 0, 0)
        });
        linha.Acao.Should().Be("Entrou na gestão web");
        linha.CodigoDaAcao.Should().Be("GestaoWebEntrou");
    }

    // ============================================================ trilha: operador pelo nome

    [Fact]
    public void G9_D1_logins_pelo_nome_sem_acento_nem_maiuscula()
    {
        UsuarioSistema U(string nome, string login) => new() { Nome = nome, Login = login, SenhaHash = "h", SenhaSalt = "s" };
        var usuarios = new[] { U("Gerente Teste", "hml.gerente"), U("José Fictício", "hml.jose"), U("Outra Pessoa", "hml.outra") };

        AuditoriaService.LoginsPeloNome(usuarios, "gerente teste").Should().Equal("hml.gerente");
        AuditoriaService.LoginsPeloNome(usuarios, "JOSE FICTICIO").Should().Equal("hml.jose");
        AuditoriaService.LoginsPeloNome(usuarios, "  ").Should().BeEmpty();
    }

    [Fact]
    public async Task G9_D1_o_nome_do_usuario_acha_os_eventos_gravados_pelo_login()
    {
        await _repo.AdicionarUsuarioAsync(new UsuarioSistema
        {
            Nome = "Gerente Teste", Login = "hml.gerente", SenhaHash = "h", SenhaSalt = "s"
        });
        await _repo.SalvarAsync();
        foreach (var (acao, operador) in new[] { ("UsuarioAlterado", "hml.gerente"), ("BaixaGuia", "Gerente Teste"), ("BaixaGuia", "hml.outra") })
            await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
            {
                Acao = acao, Operador = operador, DataHora = new DateTime(2026, 12, 10, 9, 0, 0)
            });
        await _repo.SalvarAsync();

        var auditoria = new AuditoriaService(_repo);
        var eventos = await auditoria.ConsultarAsync(new FiltroAuditoria { Operador = "Gerente Teste" });
        eventos.Select(e => e.Operador).Should().BeEquivalentTo(["hml.gerente", "Gerente Teste"]);

        var resumo = await auditoria.ResumoAsync(new FiltroAuditoria { Operador = "gerente teste" });
        resumo.Should().NotBeNull();
    }

    // ============================================================ G5-D1: entrada na gestão web

    [Fact]
    public void G5_D1_entrada_pela_gestao_web_nao_se_chama_portal_de_coleta()
    {
        AcessoAoPortal.EventoDeEntrada([AcessoAoPortal.Gestao]).Acao.Should().Be("GestaoWebEntrou");
        AcessoAoPortal.EventoDeEntrada(["coleta"]).Should().Be(("TabletEntrada", "Acesso ao portal de coleta"));
        AcessoAoPortal.EventoDeEntrada([]).Acao.Should().Be("TabletEntrada");
    }

    // ============================================================ G10: conferência de documentos

    [Theory]
    [InlineData("2026/000123", true)]
    [InlineData("REC 2026/12", true)]
    [InlineData("ABCDE-12345", false)]
    [InlineData("", false)]
    public void G10_D1_numero_do_documento_e_reconhecido(string texto, bool parece)
        => ConferenciaPeloCodigo.PareceNumero(texto).Should().Be(parece);

    [Fact]
    public void G10_D1_numero_no_lugar_do_codigo_explica_onde_esta_o_codigo()
    {
        ConferenciaPeloCodigo.NaoEncontrado("2026/000123").Should().Contain("NÚMERO do documento").And.Contain("rodapé");
        ConferenciaPeloCodigo.NaoEncontrado("ABCDE-12345").Should().NotContain("NÚMERO do documento");
    }

    [Fact]
    public void G10_D2_conferir_so_com_codigo_e_sem_conferencia_em_curso()
    {
        ConferenciaPeloCodigo.PodeConferir("ABCDE-12345", false).Should().BeTrue();
        ConferenciaPeloCodigo.PodeConferir("  ", false).Should().BeFalse();
        ConferenciaPeloCodigo.PodeConferir("ABCDE-12345", true).Should().BeFalse();
        Ler("src", "Clinica.Ui.Blazor", "Telas", "Gestao", "DocumentosEmitidos.razor").Should().Contain("PodeConferir");
    }

    // ============================================================ G6: importação

    [Fact]
    public void G6_D1_arquivo_vazio_e_recusado_com_o_nome()
    {
        ImportacaoDePacientesNaTela.RecusaDoArquivoVazio("pacientes.csv", []).Should().Contain("\"pacientes.csv\"").And.Contain("0 bytes");
        ImportacaoDePacientesNaTela.RecusaDoArquivoVazio("pacientes.csv", [1]).Should().BeNull();
        Ler("src", "Clinica.Gestao.Web", "wwwroot", "gestao-web.js").Should().Contain("arquivo.size === 0");
    }

    private static readonly Dictionary<string, ConvenioCadastro> Convenios = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Unimed"] = new ConvenioCadastro { Codigo = "UnimedPadrao", Nome = "Unimed Costa do Sol", Familia = Convenio.UnimedPadrao },
        [ImportacaoPacientesService.ConvenioEmBranco] = new ConvenioCadastro
        {
            Codigo = "PARTICULAR", Nome = "Particular", Familia = Convenio.Personalizado, GeraGuia = false
        }
    };

    private static MapeamentoImportacao Mapa()
    {
        var m = new MapeamentoImportacao();
        m.Definir(CampoImportacao.IdOrigem, 0);
        m.Definir(CampoImportacao.Nome, 1);
        m.Definir(CampoImportacao.Cpf, 2);
        m.Definir(CampoImportacao.Telefone, 3);
        m.Definir(CampoImportacao.DataNascimento, 4);
        m.Definir(CampoImportacao.Sexo, 5);
        m.Definir(CampoImportacao.Convenio, 6);
        return m;
    }

    [Fact]
    public async Task G6_D3_a_previa_avisa_telefone_sem_numero_nascimento_antigo_e_nome_longo()
    {
        var servico = new ImportacaoPacientesService(_repo, new PacienteService(_repo), new ConvenioCatalogoService(_repo));
        var nomeLongo = new string('A', 600);
        var csv = "Id;Nome;CPF;Telefone;Nascimento;Sexo;Convenio\n"
                  + "1;Paciente Ficticio;52998224725;abc;01/01/1990;F;Unimed\n"
                  + "2;Outro Ficticio;11144477735;;01/01/1900;M;Unimed\n"
                  + $"3;{nomeLongo};12345678909;;01/01/1990;F;Unimed\n";

        var previa = await servico.PreverAsync(LeitorCsv.Ler(csv), Mapa(), Convenios);

        previa.Linhas[0].Avisos.Should().Contain(a => a.Contains("\"abc\"") && a.Contains("não tem número"));
        previa.Linhas[1].Avisos.Should().Contain(a => a.Contains("mais de 120 anos"));
        previa.Linhas[2].Avisos.Should().Contain(a => a.Contains("600 letras") && a.Contains("200"));
    }
}
