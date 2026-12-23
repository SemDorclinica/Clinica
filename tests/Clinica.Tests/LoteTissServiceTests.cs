using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>Ciclo completo do lote TISS: criar → enviar (protocolo) → retorno com glosas.</summary>
public class LoteTissServiceTests : IDisposable
{
    // A6 (homologação 11/12/2026): o envio fica entre a geração do lote (hoje) e hoje.
    private static readonly DateOnly Hoje = DateOnly.FromDateTime(DateTime.Today);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;
    private readonly LoteTissService _lotes;

    public LoteTissServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _parametros = new ParametrosService(_repo);
        _lotes = new LoteTissService(_repo, _parametros);
    }

    private async Task<CodigoFaturamento> CriarCodigoBaixadoAsync(
        string guia, Convenio convenio = Convenio.UnimedIntercambio, string? convenioCodigo = null)
    {
        var p = new Paciente
        {
            Nome = "P " + guia, Convenio = convenio, ConvenioCodigo = convenioCodigo,
            Sexo = Sexo.Feminino
        };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, new DateOnly(2026, 7, 10), ModalidadeAtendimento.AcupunturaSimples);
        var codigo = r.Atendimento.Codigos.First();
        await new FaturamentoService(_repo).DarBaixaAsync(codigo.Id, new DateOnly(2026, 7, 11), guia, "sec", null);
        return codigo;
    }

    [Fact]
    public async Task CriarLote_ConsomeSequencial_ENaoRepeteGuias()
    {
        await CriarCodigoBaixadoAsync("9001");
        await CriarCodigoBaixadoAsync("9002");

        var lote = await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), "326305");

        lote.Should().NotBeNull();
        lote!.Numero.Should().Be(1);
        lote.Status.Should().Be(StatusLoteTiss.Gerado);
        lote.Codigos.Should().HaveCount(2);

        // As guias já exportadas não entram num segundo lote (era o risco de reenvio duplicado).
        var segundo = await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), "326305");
        segundo.Should().BeNull();

        // A sequência avançou para o próximo lote.
        (await _parametros.ObterProximoNumeroLoteTissAsync()).Should().Be(2);
    }

    [Fact]
    public async Task D56_lote_de_um_modelo_so_leva_so_as_guias_pedidas_e_as_outras_continuam_candidatas()
    {
        await CriarCodigoBaixadoAsync("9001", Convenio.UnimedIntercambio);
        await CriarCodigoBaixadoAsync("9002", Convenio.UnimedIntercambio);
        var inicio = new DateOnly(2026, 7, 1);
        var fim = new DateOnly(2026, 7, 31);
        var candidatas = await _lotes.CandidatasAsync(inicio, fim);
        var primeira = candidatas.OrderBy(c => c.Id).First().Id;

        var lote = await _lotes.CriarAsync(inicio, fim, "326305", convenioCodigo: "UnimedIntercambio", somenteCodigos: [primeira]);

        lote!.Codigos.Select(c => c.Id).Should().Equal(primeira);
        (await _lotes.CandidatasAsync(inicio, fim)).Should().ContainSingle();
    }

    /// <summary>
    /// D281: a guia ANS conferida na baixa tem de chegar ao lote de quem abre a tela depois (outro contexto). Sem ela, a
    /// Petrobras com consulta e SP/SADT saía num lote só, a tela dizia "sem a guia ANS conferida" e o XML ia sem os dados.
    /// </summary>
    [Fact]
    public async Task D281_a_guia_ANS_conferida_na_baixa_chega_ao_lote_de_quem_abre_a_tela_depois()
    {
        var consulta = GuiaConferida("9101", modelo: null);
        GuiaConferida("9102", GuiaAnsNaBaixa.ModeloGuiaSpSadt);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var inicio = new DateOnly(2026, 7, 1);
        var fim = new DateOnly(2026, 7, 31);

        var candidatas = await _lotes.CandidatasAsync(inicio, fim);

        ExportacaoLoteTiss.AvisoDeGuiasSemConferencia(candidatas).Should().BeNull("as duas foram conferidas na baixa");
        ExportacaoLoteTiss.Agrupar(candidatas).Select(g => g.Modelo)
            .Should().BeEquivalentTo(new ModeloDaGuiaTiss?[] { ModeloDaGuiaTiss.Consulta, ModeloDaGuiaTiss.SpSadt });

        _db.ChangeTracker.Clear();
        var lote = await _lotes.CriarAsync(inicio, fim, "422631", convenioCodigo: "Petrobras", somenteCodigos: [consulta.Id]);
        var xml = new TissExportService().GerarLoteXml(lote!.Codigos.ToList(), new DadosPrestador(), "1");
        xml.Should().Contain("guiaConsulta").And.Contain("Dra. Fictícia").And.Contain("139.00");
    }

    /// <summary>Uma guia da Petrobras baixada com a guia ANS conferida: "sp-sadt" ou nulo (guia de consulta).</summary>
    private CodigoFaturamento GuiaConferida(string numero, string? modelo)
    {
        var dia = new DateOnly(2026, 7, 10);
        var codigo = new CodigoFaturamento
        {
            Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, Status = StatusCodigo.Baixado, DataPrevistaFaturamento = dia,
            DataBaixa = dia.AddDays(1), NumeroGuiaReal = numero,
            GuiaAns = new GuiaTissConsulta
            {
                ModeloGuia = modelo, RegistroAns = "422631", NumeroCarteira = "000000000001", NomeBeneficiario = "Fictício",
                CodigoPrestadorNaOperadora = "12345678000190", Cnes = GuiaAnsNaBaixa.CnesDeQuemNaoTem, NomeProfissional = "Dra. Fictícia",
                ConselhoProfissional = "06", NumeroConselho = "521234", UfConselho = "33", Cbos = "225105",
                IndicacaoAcidente = GuiaAnsNaBaixa.AcidentePadrao, RegimeAtendimento = GuiaAnsNaBaixa.RegimePadrao, DataAtendimento = dia,
                CodigoTabela = GuiaAnsNaBaixa.TabelaPadrao, TipoConsulta = "1", CodigoProcedimento = "10101012", ValorProcedimento = 139m,
                DescricaoProcedimento = "Procedimento fictício", TipoAtendimento = "03", CaraterAtendimento = "1"
            }
        };
        _db.Add(new Atendimento
        {
            Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, Codigos = { codigo },
            Paciente = new Paciente { Nome = "P " + numero, Convenio = Convenio.Petrobras, ConvenioCodigo = "Petrobras", Carteirinha = "000000000001" }
        });
        return codigo;
    }

    [Fact]
    public async Task CriarLote_PorOperadora_SeparaAsGuias_ENaoPrendeAsDasOutras()
    {
        // O defeito que isto fixa: o "lote do período" engolia as guias de TODAS as
        // operadoras num XML endereçado a UMA — e as demais nunca mais entravam em lote,
        // porque a guarda de duplicidade as via como já exportadas.
        await CriarCodigoBaixadoAsync("9001", Convenio.UnimedIntercambio);
        await CriarCodigoBaixadoAsync("A123", Convenio.Amil);
        await CriarCodigoBaixadoAsync("S777", Convenio.Personalizado, convenioCodigo: "SulAmerica");

        var inicio = new DateOnly(2026, 7, 1);
        var fim = new DateOnly(2026, 7, 31);

        var unimed = await _lotes.CriarAsync(inicio, fim, "326305", convenioCodigo: "UnimedIntercambio");
        unimed!.Codigos.Should().HaveCount(1, "o lote da Unimed leva SÓ as guias da Unimed");
        unimed.ConvenioCodigo.Should().Be("UnimedIntercambio");

        // As das outras operadoras continuam CANDIDATAS — não foram presas no lote alheio.
        var candidatas = await _lotes.CandidatasAsync(inicio, fim);
        candidatas.Should().HaveCount(2);

        var amil = await _lotes.CriarAsync(inicio, fim, "326999", convenioCodigo: "Amil");
        amil!.Codigos.Should().HaveCount(1);

        // A personalizada resolve pelo CÓDIGO do catálogo, não pela família.
        var sulamerica = await _lotes.CriarAsync(inicio, fim, "421234", convenioCodigo: "SulAmerica");
        sulamerica!.Codigos.Should().HaveCount(1);

        (await _lotes.CandidatasAsync(inicio, fim)).Should().BeEmpty();

        // Os números seguem a sequência única — dois lotes nunca disputam o mesmo.
        new[] { unimed.Numero, amil.Numero, sulamerica.Numero }
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task FluxoCompleto_Enviar_ERegistrarRetornoComGlosa()
    {
        var c1 = await CriarCodigoBaixadoAsync("9001");
        var c2 = await CriarCodigoBaixadoAsync("9002");
        var lote = (await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null))!;

        // Retorno antes do envio é inválido.
        var cedo = () => _lotes.RegistrarRetornoAsync(lote.Id, new DateOnly(2026, 7, 20),
            Array.Empty<RetornoGuiaDecisao>(), null);
        await cedo.Should().ThrowAsync<InvalidOperationException>();

        await _lotes.MarcarEnviadoAsync(lote.Id, Hoje, "4242");

        var enviado = await _lotes.ObterAsync(lote.Id);
        enviado.Status.Should().Be(StatusLoteTiss.Enviado);
        enviado.ProtocoloOperadora.Should().Be("4242");

        // Demonstrativo: G-1 aceita, G-2 glosada com motivo ANS.
        await _lotes.RegistrarRetornoAsync(lote.Id, Hoje, new[]
        {
            new RetornoGuiaDecisao(c1.Id, Glosada: false, null, null),
            new RetornoGuiaDecisao(c2.Id, Glosada: true, "2006", "quantidade acima da autorizada")
        }, "demonstrativo 07/2026");

        var processado = await _lotes.ObterAsync(lote.Id);
        processado.Status.Should().Be(StatusLoteTiss.Processado);
        processado.DataRetorno.Should().Be(Hoje);

        var g2 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c2.Id);
        g2.Glosa.Should().Be(StatusGlosa.Glosada);
        g2.MotivoGlosaCodigo.Should().Be("2006");
        g2.DataLimiteRecurso.Should().Be(Hoje.AddDays(ParametrosService.PrazoRecursoGlosaPadrao));

        var g1 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c1.Id);
        g1.Glosa.Should().Be(StatusGlosa.SemGlosa);
    }

    // ---------- D210 (homologação do PR 112, 21/12/2026): o retorno registrado de novo ----------

    /// <summary>Um lote gerado há 20 dias, enviado há 15, com as guias pedidas.</summary>
    private async Task<LoteTiss> LoteEnviadoHa15DiasAsync()
    {
        var lote = (await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null))!;
        _db.ChangeTracker.Clear();
        var gravado = await _db.LotesTiss.FirstAsync(l => l.Id == lote.Id);
        gravado.DataGeracao = Hoje.AddDays(-20);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        await _lotes.MarcarEnviadoAsync(lote.Id, Hoje.AddDays(-15), "4242");
        return lote;
    }

    /// <summary>As decisões como o formulário as manda: a glosa em aberto pré-marcada, com o motivo dela.</summary>
    private async Task<List<RetornoGuiaDecisao>> DecisoesDoFormularioAsync(int loteId)
    {
        _db.ChangeTracker.Clear();
        var lote = await _lotes.ObterAsync(loteId);
        return lote.Codigos.Select(c => new RetornoGuiaDecisao(c.Id, c.GlosaEmAberto,
            c.GlosaEmAberto ? c.MotivoGlosaCodigo : null, c.GlosaEmAberto ? c.MotivoGlosa : null)).ToList();
    }

    [Fact]
    public async Task D210_o_retorno_registrado_duas_vezes_mantem_a_data_e_o_prazo_das_glosas_que_ja_estavam_abertas()
    {
        var c1 = await CriarCodigoBaixadoAsync("9501");
        var c2 = await CriarCodigoBaixadoAsync("9502");
        var c3 = await CriarCodigoBaixadoAsync("9503");
        var lote = await LoteEnviadoHa15DiasAsync();
        var prazo = ParametrosService.PrazoRecursoGlosaPadrao;
        var primeiro = Hoje.AddDays(-10);

        // 1º retorno: c2 e c3 glosadas; c3 é reapresentada depois.
        await _lotes.RegistrarRetornoAsync(lote.Id, primeiro, new[]
        {
            new RetornoGuiaDecisao(c1.Id, false, null, null),
            new RetornoGuiaDecisao(c2.Id, true, "2006", "quantidade acima da autorizada"),
            new RetornoGuiaDecisao(c3.Id, true, "1705", null)
        }, "demonstrativo 1");
        await new GlosaService(_repo, _parametros).ReapresentarAsync(c3.Id, Hoje.AddDays(-5), "faturamento");

        // 2º retorno, hoje, como o formulário manda: c2 e c3 pré-marcadas com o motivo delas; c1 glosada agora.
        var decisoes = await DecisoesDoFormularioAsync(lote.Id);
        decisoes[decisoes.FindIndex(d => d.CodigoId == c1.Id)] = new RetornoGuiaDecisao(c1.Id, true, "1801", null);
        await _lotes.RegistrarRetornoAsync(lote.Id, Hoje, decisoes, "demonstrativo 2", "faturamento");

        _db.ChangeTracker.Clear();
        var g2 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c2.Id);
        g2.Glosa.Should().Be(StatusGlosa.Glosada);
        g2.DataGlosa.Should().Be(primeiro, "a glosa que já estava aberta não recomeça");
        g2.DataLimiteRecurso.Should().Be(primeiro.AddDays(prazo), "o prazo de recurso continua o que a operadora deu");
        g2.MotivoGlosaCodigo.Should().Be("2006");
        g2.MotivoGlosa.Should().Be("quantidade acima da autorizada");

        var g3 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c3.Id);
        g3.Glosa.Should().Be(StatusGlosa.Reapresentada, "a reapresentação não se desfaz pelo retorno");
        g3.DataReapresentacao.Should().Be(Hoje.AddDays(-5));
        g3.DataGlosa.Should().Be(primeiro);
        g3.DataLimiteRecurso.Should().Be(primeiro.AddDays(prazo));

        var g1 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c1.Id);
        g1.Glosa.Should().Be(StatusGlosa.Glosada, "a glosa nova entra com a data do retorno");
        g1.DataGlosa.Should().Be(Hoje);
        g1.DataLimiteRecurso.Should().Be(Hoje.AddDays(prazo));

        var processado = await _lotes.ObterAsync(lote.Id);
        processado.DataRetorno.Should().Be(Hoje);
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "LoteRetorno").OrderBy(e => e.Id).ToListAsync())
            .Last().Detalhe.Should().Contain("3 glosadas de 3")
            .And.Contain("já estavam em aberto e mantiveram a data e o prazo")
            .And.Contain($"guia 9502 (glosa de {primeiro:dd/MM/yyyy})")
            .And.Contain($"guia 9503 (glosa de {primeiro:dd/MM/yyyy})");
    }

    [Fact]
    public async Task D210_o_motivo_trocado_no_segundo_retorno_e_corrigido_sem_recomecar_o_prazo()
    {
        var c1 = await CriarCodigoBaixadoAsync("9601");
        var lote = await LoteEnviadoHa15DiasAsync();
        var primeiro = Hoje.AddDays(-10);
        await _lotes.RegistrarRetornoAsync(lote.Id, primeiro,
            [new RetornoGuiaDecisao(c1.Id, true, "2006", null)], null);

        await _lotes.RegistrarRetornoAsync(lote.Id, Hoje,
            [new RetornoGuiaDecisao(c1.Id, true, "9999", "  carteirinha vencida no dia  ")], null, "faturamento");

        _db.ChangeTracker.Clear();
        var g1 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c1.Id);
        g1.MotivoGlosaCodigo.Should().Be("9999");
        g1.MotivoGlosa.Should().Be("carteirinha vencida no dia");
        g1.DataGlosa.Should().Be(primeiro);
        g1.DataLimiteRecurso.Should().Be(primeiro.AddDays(ParametrosService.PrazoRecursoGlosaPadrao));
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "LoteRetorno").OrderBy(e => e.Id).ToListAsync())
            .Last().Detalhe.Should().Contain("já estava em aberto e manteve a data e o prazo")
            .And.Contain("motivo corrigido para 9999");
    }

    [Fact]
    public async Task D210_o_retorno_refeito_com_a_data_mais_antiga_do_demonstrativo_antecipa_a_glosa_e_o_prazo()
    {
        var c1 = await CriarCodigoBaixadoAsync("9801");
        var lote = await LoteEnviadoHa15DiasAsync();
        // 1º registro com a data padrão do formulário (hoje), mas o demonstrativo é de 10 dias atrás.
        await _lotes.RegistrarRetornoAsync(lote.Id, Hoje, [new RetornoGuiaDecisao(c1.Id, true, "2006", null)], null);
        // A pessoa percebe e registra de novo com a data certa.
        await _lotes.RegistrarRetornoAsync(lote.Id, Hoje.AddDays(-10), await DecisoesDoFormularioAsync(lote.Id), null);
        _db.ChangeTracker.Clear();
        var g1 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c1.Id);
        var l = await _db.LotesTiss.AsNoTracking().FirstAsync(x => x.Id == lote.Id);
        l.DataRetorno.Should().Be(Hoje.AddDays(-10));
        g1.DataGlosa.Should().Be(Hoje.AddDays(-10), "o prazo da operadora corre do demonstrativo");
        g1.DataLimiteRecurso.Should().Be(Hoje.AddDays(-10 + ParametrosService.PrazoRecursoGlosaPadrao));
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "LoteRetorno").OrderBy(e => e.Id).ToListAsync())
            .Last().Detalhe.Should().Contain($"guia 9801 (glosa de {Hoje:dd/MM/yyyy} antecipada para {Hoje.AddDays(-10):dd/MM/yyyy})");
    }

    [Fact]
    public async Task D210_a_glosa_com_data_invalida_ainda_e_registrada_de_novo_pelo_retorno()
    {
        var c1 = await CriarCodigoBaixadoAsync("9701");
        var lote = await LoteEnviadoHa15DiasAsync();
        // A glosa gravada com a data vazia antes da trava do B10 (01/01/0001).
        _db.ChangeTracker.Clear();
        var antiga = await _db.Codigos.FirstAsync(c => c.Id == c1.Id);
        antiga.Glosa = StatusGlosa.Glosada;
        antiga.DataGlosa = DateOnly.MinValue;
        antiga.DataLimiteRecurso = DateOnly.MinValue.AddDays(30);
        antiga.MotivoGlosaCodigo = "2006";
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await _lotes.RegistrarRetornoAsync(lote.Id, Hoje, await DecisoesDoFormularioAsync(lote.Id), null);

        _db.ChangeTracker.Clear();
        var g1 = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == c1.Id);
        g1.DataGlosaInvalida.Should().BeFalse();
        g1.DataGlosa.Should().Be(Hoje);
        g1.DataLimiteRecurso.Should().Be(Hoje.AddDays(ParametrosService.PrazoRecursoGlosaPadrao));
        g1.MotivoGlosaCodigo.Should().Be("2006");
    }

    [Fact]
    public async Task D74_o_envio_recusa_o_protocolo_que_o_recurso_recusaria_e_o_lote_processado_pode_corrigir_o_protocolo()
    {
        var c1 = await CriarCodigoBaixadoAsync("9401");
        var lote = (await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null))!;

        // F1.5: o protocolo no formato do exemplo antigo do campo ("Ex.: 2026-0042").
        var fraseDoRecurso = TissExportService.RecusaDoProtocolo(lote.Numero, "2026-1080");
        fraseDoRecurso.Should().Contain("não é só número");
        await FluentActions.Awaiting(() => _lotes.MarcarEnviadoAsync(lote.Id, Hoje, "2026-1080")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage(fraseDoRecurso);
        _db.ChangeTracker.Clear();
        (await _lotes.ObterAsync(lote.Id)).Status.Should().Be(StatusLoteTiss.Gerado, "o envio recusado não grava nada");

        // Um lote antigo, que entrou com o protocolo errado antes da regra, e já tem o retorno.
        _db.ChangeTracker.Clear();
        var antigo = await _db.LotesTiss.FirstAsync(l => l.Id == lote.Id);
        antigo.Status = StatusLoteTiss.Processado;
        antigo.DataEnvio = Hoje;
        antigo.ProtocoloOperadora = "2026-1080";
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await FluentActions.Awaiting(() => _lotes.CorrigirProtocoloAsync(lote.Id, "2026-1080", "gerente")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage(fraseDoRecurso);
        await _lotes.CorrigirProtocoloAsync(lote.Id, " 20261080 ", "gerente");

        _db.ChangeTracker.Clear();
        var corrigido = await _lotes.ObterAsync(lote.Id);
        corrigido.ProtocoloOperadora.Should().Be("20261080");
        corrigido.Status.Should().Be(StatusLoteTiss.Processado);
        corrigido.DataEnvio.Should().Be(Hoje);
        TissExportService.RecusaDoProtocolo(lote.Numero, corrigido.ProtocoloOperadora).Should().BeNull("o recurso desse lote agora sai");
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "LoteProtocoloCorrigido").ToListAsync())
            .Should().ContainSingle().Which.Detalhe.Should().Contain("\"2026-1080\"").And.Contain("\"20261080\"");
    }

    // ---------- Homologação 11/12/2026: A1, A5, A6 ----------

    [Fact]
    public async Task A6_envio_e_retorno_com_data_vazia_futura_ou_fora_de_ordem_sao_recusados()
    {
        var c1 = await CriarCodigoBaixadoAsync("9101");
        var lote = (await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null))!;

        await FluentActions.Awaiting(() => _lotes.MarcarEnviadoAsync(lote.Id, default, "P")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*data do envio*");
        await FluentActions.Awaiting(() => _lotes.MarcarEnviadoAsync(lote.Id, new DateOnly(2099, 1, 1), "P")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*data do envio*");
        await FluentActions.Awaiting(() => _lotes.MarcarEnviadoAsync(lote.Id, Hoje.AddDays(-1), "P")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*geração do lote*");

        await _lotes.MarcarEnviadoAsync(lote.Id, Hoje, "1");
        await FluentActions.Awaiting(() => _lotes.RegistrarRetornoAsync(lote.Id, default, [], null)).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*data do retorno*");
        await FluentActions.Awaiting(() => _lotes.RegistrarRetornoAsync(lote.Id, Hoje.AddDays(1), [], null)).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*data do retorno*");

        // A5: glosada sem motivo, ou 9999 sem complemento.
        await FluentActions.Awaiting(() => _lotes.RegistrarRetornoAsync(lote.Id, Hoje,
                [new RetornoGuiaDecisao(c1.Id, true, null, null)], null)).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*motivo da glosa*");
        await FluentActions.Awaiting(() => _lotes.RegistrarRetornoAsync(lote.Id, Hoje,
                [new RetornoGuiaDecisao(c1.Id, true, "9999", " ")], null)).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*9999*complemento*");
        (await _lotes.ObterAsync(lote.Id)).Status.Should().Be(StatusLoteTiss.Enviado);
    }

    [Fact]
    public async Task A1_estorno_avisa_o_lote_e_lote_vazio_nao_pode_ser_enviado()
    {
        var c1 = await CriarCodigoBaixadoAsync("9201");
        var lote = (await _lotes.CriarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null))!;
        var faturamento = new FaturamentoService(_repo);

        var avisos = await faturamento.ConsequenciasDoEstornoAsync(c1.Id);
        avisos.Should().ContainSingle(a => a.Contains($"lote nº {lote.Numero}") && a.Contains("fica vazio"));

        await faturamento.EstornarBaixaAsync(c1.Id, "teste", "sec");
        _db.ChangeTracker.Clear();
        await FluentActions.Awaiting(() => _lotes.MarcarEnviadoAsync(lote.Id, Hoje, "P")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*está vazio*");
    }

    [Fact]
    public async Task Estorno_com_glosa_aberta_avisa_antes_e_a_glosa_nao_passa_para_o_numero_novo()
    {
        // Retestes de 11/12/2026: a glosa ficava numa "guia sem número" e voltava presa à baixa seguinte.
        var c1 = await CriarCodigoBaixadoAsync("9301");
        var faturamento = new FaturamentoService(_repo);
        await new GlosaService(_repo).RegistrarAsync(c1.Id, new DateOnly(2026, 7, 20), "quantidade acima da autorizada", "2006");
        _db.ChangeTracker.Clear();

        var avisos = await faturamento.ConsequenciasDoEstornoAsync(c1.Id);
        avisos.Should().ContainSingle(a => a.Contains("glosa em aberto") && a.Contains("20/07/2026") && a.Contains("2006"));

        await faturamento.EstornarBaixaAsync(c1.Id, "número errado", "sec");
        await faturamento.DarBaixaAsync(c1.Id, new DateOnly(2026, 7, 21), "9302", "sec", null);
        _db.ChangeTracker.Clear();

        var depois = (await _repo.ObterCodigoAsync(c1.Id))!;
        depois.NumeroGuiaReal.Should().Be("9302");
        depois.Glosa.Should().Be(StatusGlosa.SemGlosa);
        depois.GlosaEmAberto.Should().BeFalse();
        depois.MotivoGlosaCodigo.Should().BeNull();
        depois.DataLimiteRecurso.Should().BeNull();
        (await new GlosaService(_repo).ListarAsync(somenteEmAberto: true)).Should().NotContain(c => c.Id == c1.Id);
    }

    [Fact]
    public void Estorno_guarda_a_glosa_anterior_na_observacao()
    {
        var c = new CodigoFaturamento { DataBaixa = new DateOnly(2026, 7, 11), NumeroGuiaReal = "9401", Status = StatusCodigo.Baixado };
        c.RegistrarGlosa(new DateOnly(2026, 7, 20), "quantidade acima da autorizada", "2006");
        c.Reapresentar(new DateOnly(2026, 7, 25));

        c.EstornarBaixa("teste", "sec");

        c.Glosa.Should().Be(StatusGlosa.SemGlosa);
        c.DataReapresentacao.Should().BeNull();
        c.ObservacaoBaixa.Should().Contain("guia anterior: 9401").And.Contain("glosa anterior: reapresentada em 20/07/2026")
            .And.Contain("código 2006").And.Contain("quantidade acima da autorizada");
    }

    [Fact]
    public void Glosa_que_sobrou_de_estorno_antigo_nao_passa_para_o_numero_da_nova_baixa()
    {
        // Como o estorno deixava a guia antes de 11/12/2026: sem baixa e com a glosa da guia antiga.
        var c = new CodigoFaturamento
        {
            Status = StatusCodigo.Aberto, Glosa = StatusGlosa.Glosada, DataGlosa = new DateOnly(2026, 7, 20),
            MotivoGlosa = "glosa da guia antiga (ficticia)", MotivoGlosaCodigo = "1801", DataLimiteRecurso = new DateOnly(2026, 8, 19),
        };

        c.DarBaixa(new DateOnly(2026, 8, 1), "9402", "sec", null);

        c.NumeroGuiaReal.Should().Be("9402");
        c.Glosa.Should().Be(StatusGlosa.SemGlosa);
        c.GlosaEmAberto.Should().BeFalse();
        c.DataGlosa.Should().BeNull();
        c.MotivoGlosa.Should().BeNull();
        c.MotivoGlosaCodigo.Should().BeNull();
        c.DataLimiteRecurso.Should().BeNull();
    }

    [Fact]
    public void Corrigir_o_numero_de_guia_ja_baixada_mantem_a_glosa_dela()
    {
        var c = new CodigoFaturamento { DataBaixa = new DateOnly(2026, 7, 11), NumeroGuiaReal = "9401", Status = StatusCodigo.Baixado };
        c.RegistrarGlosa(new DateOnly(2026, 7, 20), "quantidade acima da autorizada", "2006");

        c.DarBaixa(new DateOnly(2026, 7, 11), "9403", "sec", null);

        c.Glosa.Should().Be(StatusGlosa.Glosada);
        c.MotivoGlosaCodigo.Should().Be("2006");
    }

    [Fact]
    public void Lote_vazio_nunca_vira_enviado_nem_na_entidade()
    {
        var lote = new LoteTiss { Numero = 7, DataGeracao = Hoje };
        var erro = Assert.Throws<InvalidOperationException>(() => lote.MarcarEnviado(Hoje, "123"));
        erro.Message.Should().Contain("vazio");
        lote.Status.Should().Be(StatusLoteTiss.Gerado);
        lote.DataEnvio.Should().BeNull();
    }

    [Fact]
    public void Data_ausente_ou_zero_aparece_como_traco_e_nao_como_01_01_0001()
    {
        Clinica.Ui.Blazor.Hospedagem.Formato.DataOuTraco(null).Should().Be("—");
        Clinica.Ui.Blazor.Hospedagem.Formato.DataOuTraco(default(DateOnly)).Should().Be("—");
        Clinica.Ui.Blazor.Hospedagem.Formato.DataOuTraco(new DateOnly(2026, 12, 17)).Should().Be("17/12/2026");
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
