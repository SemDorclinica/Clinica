using System.Text.RegularExpressions;
using Bunit;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Formularios;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// Segunda rodada dos achados do Financeiro na homologação de 11/12/2026 (D12–D53 e a limpeza
/// do recebimento gravado em 01/01/0001). SQLite em memória e dados fictícios.
/// </summary>
public class FinanceiroRodada2Tests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly FinanceiroService _financeiro;
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);

    public FinanceiroRodada2Tests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _financeiro = new FinanceiroService(_repo);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<Paciente> PacienteAsync(string nome = "Paciente Ficticio 5")
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.Personalizado, ConvenioCodigo = "particular" };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p;
    }

    // ---------- Item extra: o recebimento gravado em 01/01/0001 se cancela pela tela ----------

    [Fact]
    public async Task Extra_recebimento_com_data_0001_aparece_na_faixa_e_sai_dela_ao_ser_cancelado()
    {
        var p = await PacienteAsync();
        var antigo = new LancamentoFinanceiro
        {
            Data = DateOnly.MinValue, DataPagamento = DateOnly.MinValue, Tipo = TipoLancamento.Entrada, Descricao = "Recebimento ficticio",
            Valor = 1m, Status = StatusLancamento.Realizado, FormaPagamento = FormaPagamento.Pix, PacienteId = p.Id
        };
        _db.Lancamentos.Add(antigo);
        await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Sessão de hoje", 100m, StatusLancamento.Realizado);
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Data = new DateOnly(2026, 12, 11), DataVencimento = new DateOnly(1999, 1, 1), Tipo = TipoLancamento.Saida,
            Descricao = "Conta de 1999", Valor = 50m, Status = StatusLancamento.Previsto
        });
        await _db.SaveChangesAsync();

        var invalidos = await _financeiro.ComDataInvalidaAsync();
        invalidos.Select(l => l.Descricao).Should().BeEquivalentTo("Recebimento ficticio", "Conta de 1999");
        invalidos.Single(l => l.Id == antigo.Id).Paciente!.Nome.Should().Be("Paciente Ficticio 5");
        CaixaNaTela.DatasDoLancamento(invalidos.Single(l => l.Id == antigo.Id))
            .Should().Be("competência 01/01/0001 · pagamento 01/01/0001");

        await _financeiro.CancelarAsync(antigo.Id, "Gravado com data vazia antes da trava", "hml.gerente");

        (await _financeiro.ComDataInvalidaAsync()).Select(l => l.Descricao).Should().Equal("Conta de 1999");
        (await _repo.ObterLancamentoAsync(antigo.Id))!.Status.Should().Be(StatusLancamento.Cancelado);
    }

    // ---------- D13 e D24: a data da linha do Caixa e o CSV ----------

    [Fact]
    public void D13_D24_a_linha_do_caixa_mostra_a_data_que_a_poe_no_mes()
    {
        var pago = new LancamentoFinanceiro { Data = new DateOnly(2026, 12, 31), DataPagamento = new DateOnly(2026, 12, 11), Status = StatusLancamento.Realizado };
        var previsto = new LancamentoFinanceiro { Data = new DateOnly(2026, 12, 11), DataVencimento = new DateOnly(1999, 1, 1), Status = StatusLancamento.Previsto };
        var cancelado = new LancamentoFinanceiro { Data = new DateOnly(2026, 12, 5), DataVencimento = new DateOnly(2026, 12, 20), Status = StatusLancamento.Cancelado };

        CaixaNaTela.DataDoCaixa(pago).Should().Be(new DateOnly(2026, 12, 11));
        CaixaNaTela.DataDoCaixa(previsto).Should().Be(new DateOnly(1999, 1, 1));
        CaixaNaTela.DataDoCaixa(cancelado).Should().Be(new DateOnly(2026, 12, 5));
        CaixaNaTela.Subtitulo.Should().Contain("o previsto pelo vencimento");
    }

    [Fact]
    public void D24_csv_do_caixa_tem_ano_valor_numerico_com_sinal_e_origem()
    {
        var repasse = new LancamentoFinanceiro
        {
            Data = new DateOnly(2026, 12, 31), DataPagamento = new DateOnly(2026, 12, 11), Status = StatusLancamento.Realizado,
            Tipo = TipoLancamento.Saida, Descricao = "Repasse Dra. Ficticia", Valor = 160m
        };

        CaixaNaTela.CabecalhoCsv.Should().Equal("Data", "Descrição", "Categoria", "Tipo", "Valor", "Situação", "Origem");
        CaixaNaTela.LinhaCsv(repasse, ehRepasse: true).Should()
            .Equal("11/12/2026", "Repasse Dra. Ficticia", "—", "Saída", "-160,00", "Realizado", "repasse");
        CaixaNaTela.Origem(new LancamentoFinanceiro { CodigoFaturamentoId = 3 }, false).Should().Be("guia do faturamento");
        CaixaNaTela.Origem(new LancamentoFinanceiro(), false).Should().Be("lançamento manual");
    }

    [Fact]
    public async Task D24_lancamentos_de_repasse_sao_achados_pelo_fechamento()
    {
        var prof = new Profissional { Nome = "Dra. Ficticia" };
        _db.Profissionais.Add(prof);
        var saida = await _financeiro.LancarAsync(Hoje, TipoLancamento.Saida, "Repasse", 160m, StatusLancamento.Previsto, dataVencimento: Hoje);
        var outra = await _financeiro.LancarAsync(Hoje, TipoLancamento.Saida, "Aluguel", 900m, StatusLancamento.Previsto, dataVencimento: Hoje);
        _db.RepassesFechamentos.Add(new RepasseFechamento
        {
            ProfissionalId = prof.Id, Competencia = new DateOnly(2026, 12, 1), RecebidosAte = new DateOnly(2026, 12, 31),
            ProfissionalNome = "Dra. Ficticia", ConferidoPor = "financeiro", Valor = 160m, LancamentoFinanceiroId = saida.Id
        });
        await _db.SaveChangesAsync();

        (await _financeiro.LancamentosDeRepasseAsync([saida.Id, outra.Id])).Should().BeEquivalentTo([saida.Id]);
        (await _financeiro.LancamentosDeRepasseAsync([])).Should().BeEmpty();
    }

    // ---------- D46: "Apurações antigas" só quando há apuração antiga ----------

    [Fact]
    public async Task D46_existe_apuracao_antiga_so_com_repasse_apurado_gravado()
    {
        var repasses = new RepasseService(_repo);
        (await repasses.ExisteApuracaoAntigaAsync()).Should().BeFalse();

        var prof = new Profissional { Nome = "Dra. Ficticia" };
        _db.Profissionais.Add(prof);
        await _db.SaveChangesAsync();
        _db.RepassesApurados.Add(new RepasseApurado
        {
            ProfissionalId = prof.Id, Inicio = new DateOnly(2026, 8, 1), Fim = new DateOnly(2026, 8, 31), Valor = 100m
        });
        await _db.SaveChangesAsync();

        (await repasses.ExisteApuracaoAntigaAsync()).Should().BeTrue();
    }

    // ---------- D50: o recibo que já existe é dito antes de perguntar o nome ----------

    [Fact]
    public async Task D50_recibo_vigente_do_lancamento_e_achado_antes_de_emitir_de_novo()
    {
        var p = await PacienteAsync();
        var entrada = await _financeiro.LancarAsync(Hoje, TipoLancamento.Entrada, "Sessão", 200m, StatusLancamento.Realizado, pacienteId: p.Id);
        var documentos = new DocumentoFinanceiroService(_repo);

        (await documentos.ReciboVigenteDoLancamentoAsync(entrada.Id)).Should().BeNull();
        var emitido = await documentos.EmitirReciboDoLancamentoAsync(entrada.Id, "Responsavel Ficticio");

        var vigente = await documentos.ReciboVigenteDoLancamentoAsync(entrada.Id);
        vigente!.Id.Should().Be(emitido.Id);
        vigente.Destinatario.Should().Be("Responsavel Ficticio");
        vigente.Corpo.Should().Be(DocumentosFinanceirosPdfService.CorpoDoRecibo);
    }

    // ---------- D17: o recibo em PDF ----------

    [Fact]
    public void D17_recibo_formata_cnpj_cpf_e_local_e_data()
    {
        DocumentosFinanceirosPdfService.FormatarCnpj("11222333000181").Should().Be("11.222.333/0001-81");
        DocumentosFinanceirosPdfService.FormatarCnpj(" ").Should().BeNull();
        DocumentosFinanceirosPdfService.FormatarCpfOuCnpj("11222333000181").Should().Be("11.222.333/0001-81");
        DocumentosFinanceirosPdfService.FormatarCpfOuCnpj("52998224725").Should().Be("529.982.247-25");

        var dia = new DateOnly(2026, 12, 11);
        DocumentosFinanceirosPdfService.LocalEData(new DadosPrestador { Cidade = "Macaé", Uf = "RJ" }, dia)
            .Should().Be("Macaé-RJ, 11 de dezembro de 2026");
        DocumentosFinanceirosPdfService.LocalEData(null, dia).Should().Be("11 de dezembro de 2026");
        DocumentosFinanceirosPdfService.CorpoDoRecibo.Should().StartWith("Recebemos");
        DocumentosFinanceirosPdfService.RotuloDoPagador.Should().Be("RECEBIDO DE");
    }

    // ---------- D51: o OFX não pula linha em silêncio ----------

    private static string Ofx(string transacoes, string moeda = "BRL") => $"""
        OFXHEADER:100
        <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><CURDEF>{moeda}
        <BANKACCTFROM><BANKID>001<BRANCHID>0001<ACCTID>99999</BANKACCTFROM>
        <BANKTRANLIST><DTSTART>20261201<DTEND>20261231
        {transacoes}
        </BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
        """;

    private static string Trn(string fitid, string? data, string valor)
        => $"<STMTTRN><TRNTYPE>CREDIT{(data is null ? "" : $"<DTPOSTED>{data}")}<TRNAMT>{valor}<FITID>{fitid}<MEMO>PIX FICTICIO</STMTTRN>";

    [Fact]
    public void D51_linha_sem_data_valida_vira_aviso()
    {
        var extrato = LeitorOfx.Ler(Ofx(
            Trn("A", "20261210", "10.00") + Trn("B", null, "20.00") + Trn("C", "00010101", "30.00") + Trn("D", "20261340", "40.00")));

        extrato.Linhas.Select(l => l.Id).Should().Equal("A");
        extrato.Avisos.Should().ContainSingle(a => a.StartsWith("3 linhas foram ignoradas por não terem data válida"));
    }

    [Fact]
    public void D51_valor_absurdo_moeda_estrangeira_e_data_fora_do_periodo_viram_aviso()
    {
        var extrato = LeitorOfx.Ler(Ofx(
            Trn("A", "20261210", "10.00") + Trn("B", "20261211", "99999999999.00") + Trn("C", "20261105", "5.00"), moeda: "USD"));

        extrato.Linhas.Select(l => l.Id).Should().Equal("A", "C");
        extrato.Avisos.Should().Contain("1 linha foi ignorada por ter valor fora do normal (99.999.999.999,00): confira o arquivo no banco.");
        extrato.Avisos.Should().Contain("1 linha tem data fora do período que o próprio arquivo declara (05/11/2026).");
        extrato.Avisos.Should().Contain("O arquivo declara a moeda 'USD', não real (BRL): confira se é o extrato da conta certa.");
    }

    [Fact]
    public void D51_extrato_em_real_e_dentro_do_periodo_nao_tem_aviso()
        => LeitorOfx.Ler(Ofx(Trn("A", "20261210", "10.00"))).Avisos.Should().BeEmpty();

    // ---------- D52: quem mudou o vencimento aparece no histórico ----------

    [Fact]
    public async Task D52_reagendar_fica_no_historico_do_lancamento_certo()
    {
        var contas = new ContasService(_repo);
        var conta = await contas.LancarContaAsync(TipoLancamento.Saida, "Aluguel ficticio", 900m, new DateOnly(2026, 12, 10));
        var outra = await contas.LancarContaAsync(TipoLancamento.Saida, "Luz ficticia", 100m, new DateOnly(2026, 12, 15));

        await contas.ReagendarAsync(conta.Id, new DateOnly(2026, 12, 20), "hml.gerente");
        await contas.ReagendarAsync(outra.Id, new DateOnly(2026, 12, 25), "hml.financeiro");

        var mudancas = await contas.AlteracoesDeVencimentoAsync([conta.Id]);
        var m = mudancas.Should().ContainSingle().Subject;
        m.LancamentoId.Should().Be(conta.Id);
        m.Operador.Should().Be("hml.gerente");
        m.Mudanca.Should().Be("10/12/2026 → 20/12/2026");
    }

    // ---------- D53: saída do repasse cancelada no Caixa ----------

    [Fact]
    public void D53_fechamento_com_saida_cancelada_no_caixa_nao_conta_e_avisa()
    {
        var vivo = new RepasseFechamento { Valor = 100m, Lancamento = new LancamentoFinanceiro { Status = StatusLancamento.Previsto } };
        var semSaida = new RepasseFechamento { Valor = 160m, Lancamento = new LancamentoFinanceiro { Status = StatusLancamento.Cancelado } };

        var totais = RepasseNaTela.Totais([], [vivo, semSaida]);
        totais.Fechamentos.Should().Be(1);

        RepasseNaTela.SaidaCanceladaNoCaixa(semSaida).Should().BeTrue();
        RepasseNaTela.SituacaoDoFechamento(semSaida).Should().Be("Saída cancelada no Caixa — cancele o fechamento");
        RepasseNaTela.TomDoFechamento(semSaida).Should().Be("aviso");
        RepasseNaTela.PodeRegistrarPagamento(semSaida).Should().BeFalse();
        RepasseNaTela.PodeCancelar(semSaida).Should().BeTrue();
        RepasseNaTela.SituacaoDoFechamento(vivo).Should().Be("Conferido");
    }

    // ---------- D14b: a lista de compras na embalagem de compra ----------

    [Fact]
    public void D14b_sugestao_de_compra_tambem_em_caixas()
    {
        var agulha = new SaldoItemEstoque(1, "Agulha ficticia", "un", 1, 450, true, null) { UnidadeCompra = "cx", FatorCompra = 100m };
        var semEmbalagem = new SaldoItemEstoque(2, "Algodao", "pct", 1, 5, true, null);

        TelaDoEstoque.SugestaoDeCompra(agulha).Should().Be(899m);
        TelaDoEstoque.SugestaoEmEmbalagens(agulha).Should().Be("9 cx (100 un cada)");
        TelaDoEstoque.SugestaoEmEmbalagens(semEmbalagem).Should().BeNull();
        PrevisaoDoEstoque.LinhasCsv([new PrevisaoDeConsumo(agulha, 0m, null)]).Single()[7].Should().Be("9 cx (100 un cada)");
    }

    // ---------- D34: a referência do Pix como vai no código ----------

    [Fact]
    public void D34_referencia_do_pix_mostra_como_vai_no_codigo()
    {
        const string Digitada = "HML R9 ficticio referencia com mais de vinte e cinco letras *** <>";

        PixService.ReferenciaNoCodigo(Digitada).Should().Be("HMLR9ficticioreferenciaco");
        PixService.DicaDaReferencia(Digitada).Should()
            .Be("Vai no código como HMLR9ficticioreferenciaco (até 25 letras/números, sem espaços).");
        PixService.DicaDaReferencia("Sessao12").Should().Be("Aparece no extrato do paciente.");
        PixService.DicaDaReferencia("***").Should().Be("Sem letras nem números: o código vai sem referência.");

        var codigo = new PixService().Gerar("11222333000181", "Clinica Ficticia", "Macae", 10m, Digitada).CopiaECola;
        codigo.Should().Contain("0525HMLR9ficticioreferenciaco");
    }

    // ---------- D12: valor do cartão nunca com reticências ----------

    [Fact]
    public void D12_valor_comprido_do_cartao_desce_de_fonte()
    {
        Kpi.ClasseDoTamanho("R$ 9.999,99").Should().BeNull();
        Kpi.ClasseDoTamanho("R$ 125.000,00").Should().Be("kpi-valor-longo");
        Kpi.ClasseDoTamanho("-R$ 1.250.000,00").Should().Be("kpi-valor-muito-longo");

        var css = File.ReadAllText(Path.Combine(Raiz(), "src/Clinica.Ui.Blazor/Ativos/css/clinica.css"));
        Regex.Match(css, @"\.kpi-valor\{[^}]*\}").Value.Should().NotContain("ellipsis");
    }

    // ---------- D32: campo de valor não perde tecla ----------

    /// <summary>
    /// <c>value="@x" @oninput</c> faz o renderizador reescrever o campo com o valor que ele
    /// conhecia — numa digitação rápida, um valor velho, e a tecla some. <c>@bind</c> com
    /// <c>@bind:event="oninput"</c> não reescreve o que a pessoa acabou de digitar.
    /// </summary>
    [Fact]
    public void D32_campo_de_valor_e_busca_de_paciente_usam_bind()
    {
        var pasta = Path.Combine(Raiz(), "src/Clinica.Ui.Blazor");
        var tagInput = new Regex("<input\\b(?:[^>\"]|\"[^\"]*\")*>");
        var achados = Directory.EnumerateFiles(pasta, "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => tagInput.Matches(File.ReadAllText(f)).Select(m => (Arquivo: Path.GetFileName(f), Tag: m.Value)))
            .Where(x => (x.Tag.Contains("inputmode=\"decimal\"") || x.Tag.Contains("class=\"campo valor"))
                        && x.Tag.Contains("value=\"@") && x.Tag.Contains("@oninput"))
            .Select(x => x.Arquivo)
            .ToList();
        achados.Should().BeEmpty("campo de valor com value + @oninput perde tecla digitada depressa (D32)");

        foreach (var componente in new[] { "Componentes/BuscaDePacienteNaTela.razor", "Componentes/SeletorDePaciente.razor" })
            File.ReadAllText(Path.Combine(pasta, componente)).Should().Contain("@bind=\"_termo\" @bind:event=\"oninput\"");
    }

    // ---------- D28: a descrição longa quebra na coluna Conta ----------

    [Fact]
    public void D28_coluna_conta_quebra_descricao_sem_espaco()
    {
        var pasta = Path.Combine(Raiz(), "src/Clinica.Ui.Blazor");
        File.ReadAllText(Path.Combine(pasta, "Telas/Contas.razor")).Should().Contain("<td class=\"contas-conta\">");
        File.ReadAllText(Path.Combine(pasta, "Ativos/css/telas/contas.css"))
            .Should().Contain("table.lista td.contas-conta{overflow-wrap:anywhere");
    }

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}

/// <summary>As telas da rodada 2 do Financeiro clicadas com bUnit (dados fictícios).</summary>
public sealed class FinanceiroRodada2BlazorTests : IDisposable
{
    private readonly TestContext _ctx = new();

    public FinanceiroRodada2BlazorTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
        _ctx.Services.AddSingleton<Notificacoes>();
    }

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public void D12_cartao_com_valor_comprido_nao_corta_o_numero()
    {
        var kpi = _ctx.RenderComponent<Kpi>(p => p.Add(k => k.Rotulo, "A pagar vencido").Add(k => k.Valor, "R$ 125.000,00"));

        var valor = kpi.Find(".kpi-valor");
        valor.TextContent.Should().Be("R$ 125.000,00");
        valor.ClassList.Should().Contain("kpi-valor-longo");
    }

    [Fact]
    public void D34_referencia_digitada_mostra_como_vai_no_codigo_do_pix()
    {
        var form = _ctx.RenderComponent<CobrancaPixForm>();

        form.FindAll("input.campo")[1].Input("HML R9 ficticio");

        form.Markup.Should().Contain("Vai no código como HMLR9ficticio (até 25 letras/números, sem espaços).");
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
