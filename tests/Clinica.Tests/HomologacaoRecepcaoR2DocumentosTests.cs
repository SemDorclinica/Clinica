using Bunit;
using Clinica.Application.Abstracoes;
using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Formularios.Termo;
using Clinica.Ui.Blazor.Hospedagem;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação da Recepção, rodada 2 (dez/2026) — o lote de DOCUMENTOS. Cada teste começa pelo
/// identificador do achado (R1-D19 → <c>R1_D19_…</c>) e prende a REGRA que a tela passou a seguir;
/// a afirmação é sobre o que a pessoa lê ou sobre o banco, nunca sobre o detalhe de leiaute.
///
/// O R1-A8 (termo sem assinatura ficava "Válida") é provado duas vezes: no serviço da coleta,
/// sobre serviços REAIS e SQLite, e no formulário renderizado (bUnit), clicando "Cancelar". Nada
/// aqui fala com SafeID, certificado ou WhatsApp de verdade — o "envio pelo celular" é o balde
/// falso dos testes e um <c>abrirWhatsapp</c> que só responde "abriu".
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class HomologacaoRecepcaoR2DocumentosTests : IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);

    private readonly SqliteConnection _conn;
    private readonly DbContextOptions<ClinicaDbContext> _opcoes;
    private readonly ServiceProvider _provedor;
    private readonly ArmazenamentoFake _balde = new();

    public HomologacaoRecepcaoR2DocumentosTests()
    {
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;

        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _opcoes = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        using (var db = new ClinicaDbContext(_opcoes)) db.Database.EnsureCreated();

        _provedor = Provedor(_opcoes);
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _provedor.Dispose();
        _conn.Dispose();
    }

    /// <summary>Os serviços da coleta sobre o banco da classe (com as opções dadas: a lenta simula a rede da clínica).</summary>
    private ServiceProvider Provedor(DbContextOptions<ClinicaDbContext> opcoes)
    {
        var s = new ServiceCollection();
        s.AddScoped(_ => new ClinicaDbContext(opcoes));
        s.AddScoped<IClinicaRepositorio>(sp => new ClinicaRepositorio(sp.GetRequiredService<ClinicaDbContext>()));
        s.AddScoped(sp => new DocumentoClinicoService(
            sp.GetRequiredService<IClinicaRepositorio>(),
            new ProntuarioService(sp.GetRequiredService<IClinicaRepositorio>()),
            new ConsentimentoService(sp.GetRequiredService<IClinicaRepositorio>())));
        s.AddScoped(sp => new AssinaturaDoPacienteService(sp.GetRequiredService<IClinicaRepositorio>()));
        s.AddScoped(sp => new AcessoProntuarioService(sp.GetRequiredService<IClinicaRepositorio>()));
        s.AddScoped(sp => new ParametrosService(sp.GetRequiredService<IClinicaRepositorio>()));
        s.AddScoped(sp => new ProblemaPacienteService(sp.GetRequiredService<IClinicaRepositorio>()));
        s.AddScoped(sp => new ColetaRemotaTermoService(
            sp.GetRequiredService<IClinicaRepositorio>(), _balde, sp.GetRequiredService<ParametrosService>()));
        return s.BuildServiceProvider();
    }

    private ClinicaDbContext Db() => new(_opcoes);

    private static Permissao Recepcao => PerfisAcesso.Padrao(PerfilAcesso.Recepcao);
    private static Permissao Gerente => PerfisAcesso.Padrao(PerfilAcesso.Gerente);

    private static IDisposable ComoRecepcao()
        => SessaoUsuario.UsarNesteFluxo(SessaoUsuario.Fotografar(new UsuarioSistema
        {
            Id = 41, Login = "hml.recepcao", Nome = "Recepção Fictícia", Perfil = PerfilAcesso.Recepcao, Ativo = true
        }));

    private (int PacienteId, int ModeloId) SemearTermo(string telefone = "(22) 99999-0000")
    {
        using var db = Db();
        var paciente = new Paciente { Nome = "Joana Teste da Silva", Convenio = Convenio.UnimedPadrao, Telefone = telefone };
        var modelo = new ModeloDocumento
        {
            Tipo = TipoDocumentoClinico.TermoProcedimento,
            Nome = "TCLE BSV",
            Titulo = "Consentimento para Bloqueio Simpático Venoso",
            Corpo = "Fui informado(a) dos riscos e concordo com o procedimento.",
            Itens = [new ItemModelo { Ordem = 1, Descricao = "Estou em jejum de 8 horas" }]
        };
        db.AddRange(paciente, modelo);
        db.SaveChanges();
        return (paciente.Id, modelo.Id);
    }

    private DocumentoClinico Termo(int pacienteId)
    {
        using var db = Db();
        return db.DocumentosClinicos.AsNoTracking().Single(d => d.PacienteId == pacienteId);
    }

    // ==================== R1-A8 — coleta cancelada não deixa termo "Válida" ====================

    [Fact]
    public async Task R1_A8_fechar_a_coleta_sem_assinar_cancela_o_termo_que_ela_emitiu_com_o_motivo()
    {
        var (pacienteId, modeloId) = SemearTermo();
        using var _ = ComoRecepcao();
        using var coleta = new ColetaDoTermoEmAndamento(
            _provedor.GetRequiredService<IServiceScopeFactory>(), pacienteId, modeloId, "Joana Teste da Silva");

        await coleta.CarregarAsync();
        Termo(pacienteId).AguardaAssinaturaDoPaciente.Should().BeTrue("aberta a coleta, o termo existe e espera a assinatura");
        CentralDocumentosService.ComoFolha(Termo(pacienteId)).AguardaAssinaturaDoPaciente.Should().BeTrue(
            "em \"O que já saiu\" ele aparece como \"Aguardando assinatura\", nunca \"Válida\"");

        (await coleta.DescartarSemAssinaturaAsync()).Should().BeTrue();

        var termo = Termo(pacienteId);
        termo.Cancelado.Should().BeTrue();
        termo.MotivoCancelamento.Should().Be(ColetaDoTermoEmAndamento.MotivoColetaSemAssinatura);
        termo.PacienteAssinou.Should().BeFalse();
        termo.AguardaAssinaturaDoPaciente.Should().BeFalse();
        FichaDoBalcao.DocumentoNaLinha(termo).Titulo.Should().EndWith(FichaDoBalcao.DocumentoCanceladoNaLinha);
    }

    [Fact]
    public async Task R1_A8_reabrir_a_coleta_de_um_termo_existente_e_desistir_nao_o_cancela()
    {
        var (pacienteId, modeloId) = SemearTermo();
        using var _ = ComoRecepcao();
        int documentoId;
        using (var escopo = _provedor.CreateScope())
            documentoId = (await escopo.ServiceProvider.GetRequiredService<DocumentoClinicoService>()
                .EmitirTermoProcedimentoAsync(pacienteId, modeloId)).Id;

        using var coleta = new ColetaDoTermoEmAndamento(
            _provedor.GetRequiredService<IServiceScopeFactory>(), pacienteId, modeloId, "Joana Teste da Silva",
            documentoExistenteId: documentoId);
        await coleta.CarregarAsync();

        (await coleta.DescartarSemAssinaturaAsync()).Should().BeFalse();
        Termo(pacienteId).AguardaAssinaturaDoPaciente.Should().BeTrue("quem reabre e desiste não perde o termo por assinar");
    }

    [Fact]
    public async Task R1_A8_termo_com_link_no_celular_continua_aguardando_ao_fechar_a_janela()
    {
        var (pacienteId, modeloId) = SemearTermo();
        using (var escopo = _provedor.CreateScope())
            await escopo.ServiceProvider.GetRequiredService<ParametrosService>()
                .SalvarUrlPublicacaoAsync("https://docs.clinica.exemplo");
        using var _ = ComoRecepcao();
        using var coleta = new ColetaDoTermoEmAndamento(
            _provedor.GetRequiredService<IServiceScopeFactory>(), pacienteId, modeloId, "Joana Teste da Silva");
        await coleta.CarregarAsync();

        // O balde é o falso dos testes e o "WhatsApp" só responde que abriu: nada sai daqui.
        await coleta.EnviarPeloCelularAsync((_, _, _) => Task.FromResult<string?>(null));
        coleta.AguardandoCelular.Should().BeTrue(coleta.Mensagem);

        (await coleta.DescartarSemAssinaturaAsync()).Should().BeFalse();
        Termo(pacienteId).AguardaAssinaturaDoPaciente.Should().BeTrue("o paciente assina pelo link com a janela fechada");
    }

    [Fact]
    public async Task R1_A8_recusa_registrada_nao_e_desfeita_ao_fechar()
    {
        var (pacienteId, modeloId) = SemearTermo();
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Login = "hml.recepcao", Nome = "Recepção Fictícia", Perfil = PerfilAcesso.Recepcao, Ativo = true
        });
        using var coleta = new ColetaDoTermoEmAndamento(
            _provedor.GetRequiredService<IServiceScopeFactory>(), pacienteId, modeloId, "Joana Teste da Silva");
        await coleta.CarregarAsync();

        (await coleta.RecusarAsync("Paciente preferiu ler em casa.")).Should().BeTrue(coleta.Mensagem);
        (await coleta.DescartarSemAssinaturaAsync()).Should().BeFalse();

        var termo = Termo(pacienteId);
        termo.Cancelado.Should().BeFalse();
        termo.PacienteRecusou.Should().BeTrue();
    }

    [Fact]
    public async Task Clique_duplo_na_coleta_grava_uma_vez_e_o_segundo_sai_calado()
    {
        // Homologação 12/12/2026: o 2º clique chega enquanto o 1º ainda grava (e depois que ele gravou).
        var (pacienteId, modeloId) = SemearTermo();
        new SessaoUsuario().Entrar(new UsuarioSistema
        {
            Login = "hml.recepcao", Nome = "Recepção Fictícia", Perfil = PerfilAcesso.Recepcao, Ativo = true
        });
        using var coleta = new ColetaDoTermoEmAndamento(
            _provedor.GetRequiredService<IServiceScopeFactory>(), pacienteId, modeloId, "Joana Teste da Silva");
        await coleta.CarregarAsync();

        var primeiro = coleta.RecusarAsync("Paciente preferiu ler em casa.");
        var segundo = coleta.RecusarAsync("Paciente preferiu ler em casa.");
        (await segundo).Should().BeFalse();
        (await primeiro).Should().BeTrue(coleta.Mensagem);
        coleta.Mensagem.Should().BeNullOrEmpty("o clique de sobra não fala nada");

        // Já concluída: nem recusar de novo nem confirmar por cima gravam alguma coisa.
        (await coleta.RecusarAsync("outro motivo")).Should().BeFalse();
        (await coleta.ConfirmarAsync([1, 2, 3], 10, 10, (_, _) => Task.CompletedTask)).Should().BeFalse();
        coleta.MensagemEhErro.Should().BeFalse();
        Termo(pacienteId).PacienteRecusou.Should().BeTrue();
        using var db = Db();
        db.DocumentosClinicos.Count(d => d.PacienteId == pacienteId).Should().Be(1);
    }

    [Fact]
    public async Task R1_A8_Cancelar_durante_a_emissao_espera_o_termo_e_o_cancela()
    {
        // O CI pegou isto como teste instável (#89): no bUnit, o Cancelar às vezes chegava
        // enquanto o CarregarAsync ainda emitia — o termo já estava no banco, mas `_documento`
        // ainda nulo, e o fechamento saía sem cancelar. Aqui o banco é LENTO de propósito (como
        // a rede da clínica), então o clique cai SEMPRE no meio da emissão.
        var (pacienteId, modeloId) = SemearTermo();
        using var sessao = ComoRecepcao();
        var lento = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).AddInterceptors(new LentidaoDeRede()).Options;
        using var provedor = Provedor(lento);
        using var coleta = new ColetaDoTermoEmAndamento(
            provedor.GetRequiredService<IServiceScopeFactory>(), pacienteId, modeloId, "Joana Teste da Silva");

        var carga = coleta.CarregarAsync();
        carga.IsCompleted.Should().BeFalse("o banco lento deixa a emissão em andamento na hora do clique");
        var cancelou = await coleta.DescartarSemAssinaturaAsync();
        await carga;

        cancelou.Should().BeTrue(coleta.Mensagem);
        var termo = Termo(pacienteId);
        termo.Cancelado.Should().BeTrue("o termo que a coleta emitiu não pode ficar \"Válida\" sem assinatura");
        termo.MotivoCancelamento.Should().Be(ColetaDoTermoEmAndamento.MotivoColetaSemAssinatura);
    }

    /// <summary>Cada consulta espera 25 ms: as leituras de verdade cedem a vez, como na rede da clínica.</summary>
    private sealed class LentidaoDeRede : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>>
            ReaderExecutingAsync(System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await Task.Delay(25, cancellationToken);
            return result;
        }
    }

    [Fact]
    public void R1_A8_bUnit_Cancelar_no_formulario_da_coleta_cancela_o_termo_emitido()
    {
        var (pacienteId, modeloId) = SemearTermo();
        // `Atual` é a sessão do fluxo: uma `new SessaoUsuario().Entrar(...)` solta não responde por ela.
        using var sessao = ComoRecepcao();
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conn));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());

        var fechou = false;
        var form = ctx.RenderComponent<AssinaturaDoPacienteForm>(p => p
            .Add(x => x.PacienteId, pacienteId).Add(x => x.PacienteNome, "Joana Teste da Silva")
            .Add(x => x.ModeloId, modeloId)
            .Add(x => x.AoFechar, () => { fechou = true; }));

        Esperar(() => form.FindAll("button").Any(b => b.TextContent.Trim() == "Cancelar" && !b.HasAttribute("disabled")));
        Esperar(() => { using var db = Db(); return db.DocumentosClinicos.Any(d => d.PacienteId == pacienteId); });
        form.Markup.Should().NotContain("Marcar todas como Sim", "R16-D6: a recepção marca uma a uma, lendo com o paciente");

        form.FindAll("button").First(b => b.TextContent.Trim() == "Cancelar").Click();
        Esperar(() => fechou);

        var termo = Termo(pacienteId);
        termo.Cancelado.Should().BeTrue();
        termo.MotivoCancelamento.Should().Be(ColetaDoTermoEmAndamento.MotivoColetaSemAssinatura);
    }

    // ==================== R16-D6 — "Marcar todas" só para quem atende ====================

    [Fact]
    public void R16_D6_marcar_todas_e_de_quem_ve_o_prontuario()
    {
        using (ComoRecepcao()) ColetaDoTermoEmAndamento.PodeMarcarTodas.Should().BeFalse();
        using (SessaoUsuario.UsarNesteFluxo(SessaoUsuario.Fotografar(new UsuarioSistema
               { Id = 7, Login = "hml.gerente", Nome = "Gerente Fictícia", Perfil = PerfilAcesso.Gerente, Ativo = true })))
            ColetaDoTermoEmAndamento.PodeMarcarTodas.Should().BeTrue();
    }

    // ==================== Documentos da Recepção ====================

    [Fact]
    public void R1_D19_a_folha_diz_que_carrega_quem_emite()
        => EmissaoDeDocumentoNaTela.CarregandoEmitentes.Should().Be("Carregando quem pode emitir…");

    [Fact]
    public void R1_D20_pergunta_do_cancelamento_concorda_com_qualquer_tipo()
    {
        var frase = EmissaoDeDocumentoNaTela.PerguntaDoCancelamento("Declaração de comparecimento", "DEC-2026-000012");
        frase.Should().StartWith("Por que o documento DEC-2026-000012 (Declaração de comparecimento) está sendo cancelado?");
        frase.Should().NotContain("o(a)");
    }

    [Fact]
    public void R1_D23_orcamento_emitido_deixa_frase_na_tela()
        => CentralDeDocumentosNaTela.OrcamentoEmitido("ORC-2026-000003").Should()
            .Be("Orçamento ORC-2026-000003 emitido. Ele já está em \"O que já saiu\", de onde sai a 2ª via se o papel não imprimiu.");

    [Fact]
    public void R25_D1_ato_recusado_pede_reler_a_lista()
    {
        new ResultadoDoAto(Frase: "Este documento já foi cancelado.", EhErro: true).PedeReler.Should().BeTrue();
        new ResultadoDoAto(Mudou: true).PedeReler.Should().BeTrue();
        new ResultadoDoAto().PedeReler.Should().BeFalse();
    }

    [Fact]
    public void R16_D1_R29_D3_recepcao_ve_so_o_que_alcanca_e_onde_estao_recibo_e_orcamento()
    {
        var cartoes = CentralDeDocumentosNaTela.Cartoes(Recepcao, temPaciente: false, caixaNesteAplicativo: false);
        var subtitulo = CentralDeDocumentosNaTela.Subtitulo(cartoes);
        subtitulo.Should().NotContain("receita").And.NotContain("recibo").And.NotContain("orçamento");
        subtitulo.Should().Contain("declaração").And.Contain("termo");
        CentralDeDocumentosNaTela.OfereceSeguirSemPaciente(cartoes).Should().BeFalse();

        var portas = CentralDeDocumentosNaTela.OutrasPortas(Recepcao, cartoes);
        portas.Select(p => p.Chave).Should().BeEquivalentTo(["pagamentos-recepcao", "pacotes"]);

        var daDirecao = CentralDeDocumentosNaTela.Cartoes(Gerente, temPaciente: false, caixaNesteAplicativo: true);
        CentralDeDocumentosNaTela.OutrasPortas(Gerente, daDirecao).Should().BeEmpty();
        CentralDeDocumentosNaTela.OfereceSeguirSemPaciente(daDirecao).Should().BeTrue();
    }

    [Fact]
    public void R16_D2_fechamento_do_periodo_nao_promete_guarda_nem_segunda_via()
    {
        var fechamento = CentralDocumentosService.Folha(CentralDocumentosService.ChaveFechamentoPeriodo)!;
        var previa = PreviaDaFolha.Montar(fechamento, "Gerar PDF", true, string.Empty, null, null, "01/12/2026 a 11/12/2026");
        previa.SemNumero.Should().BeTrue();
        previa.Garantias.Should().BeEmpty();

        var declaracao = CentralDocumentosService.Folha("comparecimento")!;
        PreviaDaFolha.Montar(declaracao, "Emitir", true, string.Empty, "Joana", null, string.Empty)
            .Garantias.Should().NotBeEmpty();
    }

    [Fact]
    public async Task R16_D3_termo_amarrado_ao_BSV_so_oferece_sessoes_de_BSV()
    {
        var (pacienteId, modeloId) = SemearTermo();
        int bsv, acupuntura;
        using (var db = Db())
        {
            db.ExigenciasTermo.Add(new ExigenciaTermoProcedimento
                { Modalidade = ModalidadeAtendimento.BsvApenas, ModeloDocumentoId = modeloId, Ativa = true });
            var a1 = new Agendamento { PacienteId = pacienteId, DataHora = DateTime.Today.AddDays(1).AddHours(9),
                DuracaoMinutos = 30, ModalidadePrevista = ModalidadeAtendimento.BsvApenas, Status = StatusAgendamento.Agendado };
            var a2 = new Agendamento { PacienteId = pacienteId, DataHora = DateTime.Today.AddDays(1).AddHours(10),
                DuracaoMinutos = 30, ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = StatusAgendamento.Agendado };
            db.AddRange(a1, a2);
            db.SaveChanges();
            (bsv, acupuntura) = (a1.Id, a2.Id);
        }

        using var escopo = _provedor.CreateScope();
        var termos = new TermoProcedimentoService(escopo.ServiceProvider.GetRequiredService<IClinicaRepositorio>());
        var hoje = DateOnly.FromDateTime(DateTime.Today);

        (await termos.SessoesParaTermoAsync(pacienteId, hoje, modeloId: modeloId))
            .Select(s => s.AgendamentoId).Should().Equal(bsv);
        (await termos.SessoesParaTermoAsync(pacienteId, hoje))
            .Select(s => s.AgendamentoId).Should().BeEquivalentTo([bsv, acupuntura], "sem modelo, nada muda");
    }

    [Fact]
    public void R16_D4_CNPJ_sai_com_mascara()
    {
        Cpf.FormatarCnpj("00000000000000").Should().Be("00.000.000/0000-00");
        Cpf.FormatarCnpj("12345678000199").Should().Be("12.345.678/0001-99");
        Cpf.FormatarCnpj(" 1234 ").Should().Be("1234");
        Cpf.FormatarCpfOuCnpj("12345678000199").Should().Be("12.345.678/0001-99");
        new DadosPrestador { Cnpj = "12345678000199" }.CnpjImpresso.Should().Be("12.345.678/0001-99");
        new DadosPrestador().CnpjImpresso.Should().BeNull();
        // E os papéis clínicos (declaração, atestado, termo) usam a mesma máscara no cabeçalho.
        DocumentosClinicosPdfService.LinhaDoRegistro(new DadosPrestador { Cnpj = "12345678000199", Cnes = "9999999" })
            .Should().Be("CNPJ 12.345.678/0001-99  ·  CNES 9999999");
        DocumentosClinicosPdfService.LinhaDoRegistro(null).Should().BeNull();
    }

    [Fact]
    public void R16_D5_o_que_vence_hoje_nao_e_vencido()
    {
        var hoje = new DateOnly(2026, 12, 11);
        var ontem = new CodigoFaturamento { DataPrevistaFaturamento = hoje.AddDays(-1) };
        var deHoje = new CodigoFaturamento { DataPrevistaFaturamento = hoje };
        var amanha = new CodigoFaturamento { DataPrevistaFaturamento = hoje.AddDays(1) };

        var (vencidas, vencemHoje) = FechamentoPdfService.SepararPendencias([deHoje, ontem, amanha], hoje);
        vencidas.Should().Equal(ontem);
        vencemHoje.Should().Equal(deHoje);
    }

    [Fact]
    public void R33_D1_recibo_fala_na_pessoa_da_clinica_e_diz_quando_foi_pago()
    {
        var antigo = new DocumentoFinanceiro
        {
            Tipo = TipoDocumentoFinanceiro.Recibo,
            Corpo = DocumentosFinanceirosPdfService.CorpoAntigoDoRecibo,
            Data = new DateOnly(2026, 12, 11),
            Lancamento = new LancamentoFinanceiro { Data = new DateOnly(2026, 12, 5), DataPagamento = new DateOnly(2026, 12, 9) }
        };
        DocumentosFinanceirosPdfService.TextoDoCorpo(antigo).Should().Be(DocumentosFinanceirosPdfService.CorpoDoRecibo);
        DocumentosFinanceirosPdfService.DataDoPagamento(antigo).Should().Be(new DateOnly(2026, 12, 9));

        var semData = new DocumentoFinanceiro { Tipo = TipoDocumentoFinanceiro.Recibo, Lancamento = new LancamentoFinanceiro() };
        DocumentosFinanceirosPdfService.DataDoPagamento(semData).Should().BeNull("\"Pago em 01/01/0001\" não se imprime");

        var orcamento = new DocumentoFinanceiro { Tipo = TipoDocumentoFinanceiro.Orcamento, Corpo = "Livre", Data = new DateOnly(2026, 12, 11) };
        DocumentosFinanceirosPdfService.TextoDoCorpo(orcamento).Should().Be("Livre");
        DocumentosFinanceirosPdfService.DataDoPagamento(orcamento).Should().BeNull();
    }

    [Fact]
    public void R2_D4_recepcao_confere_atestado_mas_nao_recebe_botao_de_segunda_via()
    {
        CentralDeDocumentosNaTela.PodeTirarSegundaVia(TipoDocumentoClinico.Atestado, Recepcao).Should().BeFalse();
        CentralDeDocumentosNaTela.PodeTirarSegundaVia(TipoDocumentoClinico.Atestado, Gerente).Should().BeTrue();
        CentralDeDocumentosNaTela.PodeTirarSegundaVia(TipoDocumentoClinico.Comparecimento, Recepcao).Should().BeTrue();
        CentralDeDocumentosNaTela.SemSegundaViaParaEsteAcesso("Atestado").Should().Contain("peça a quem atendeu");
    }

    [Fact]
    public void R6_D9_via_cancelada_avisa_e_linha_do_tempo_diz_cancelada()
    {
        CentralDeDocumentosNaTela.RotuloDaViaCancelada.Should().Be("Via cancelada");
        CentralDeDocumentosNaTela.FraseDaViaCancelada("DEC-2026-000012").Should()
            .Be("DEC-2026-000012 está CANCELADO — a via abriu marcada \"DOCUMENTO CANCELADO\" e não vale como documento.");

        var doc = new DocumentoClinico
        {
            Tipo = TipoDocumentoClinico.Comparecimento, Numero = "DEC-2026-000012",
            Data = new DateOnly(2026, 12, 11), CanceladoEm = new DateTime(2026, 12, 11, 10, 0, 0), MotivoCancelamento = "Emitida por engano."
        };
        FichaDoBalcao.DocumentoNaLinha(doc).Titulo.Should().EndWith("(documento cancelado)");
        doc.CanceladoEm = null;
        FichaDoBalcao.DocumentoNaLinha(doc).Titulo.Should().NotContain("cancelado");
    }

    // ==================== Pacotes ====================

    private static LinhaDePacoteVendido Vendido(bool ativo, string situacao)
        => new(1, 1, "Joana", "10 sessões", "3 de 10", situacao, "R$ 900,00", "01/12/2026", ativo,
            "pago", false, 3, Cancelavel: situacao != "Cancelado");

    [Fact]
    public void R8_D8_usar_sessao_so_no_pacote_ativo()
    {
        PacotesNaTela.OfereceUsarSessao(Vendido(true, "Ativo")).Should().BeTrue();
        foreach (var situacao in new[] { "Cancelado", "Esgotado", "Expirado" })
            PacotesNaTela.OfereceUsarSessao(Vendido(false, situacao)).Should().BeFalse(situacao);
    }

    [Fact]
    public void R17_D2_orcamento_diz_o_que_falta()
    {
        PacotesNaTela.FaltaNoOrcamento(null, " ").Should().Be(("Escolha o pacote a orçar.",
            "Diga para quem é o orçamento.", "Falta escolher o pacote e dizer para quem é o orçamento."));
        PacotesNaTela.FaltaNoOrcamento(3, null).Resumo.Should().Be("Falta dizer para quem é o orçamento.");
        PacotesNaTela.FaltaNoOrcamento(null, "Joana").Resumo.Should().Be("Falta escolher o pacote.");
        PacotesNaTela.FaltaNoOrcamento(3, "Joana").Should().Be(((string?)null, (string?)null, (string?)null));
    }

    [Fact]
    public void R1_D21_pacote_a_zero_pergunta_antes_de_gravar()
    {
        PacotesNaTela.PerguntaDeValorZero(new PacoteCatalogo { Nome = "Cortesia", Valor = 0m }).Should()
            .StartWith("\"Cortesia\" vai para o catálogo por R$ 0,00");
        PacotesNaTela.PerguntaDeValorZero(new PacoteCatalogo { Nome = "10 sessões", Valor = 900m }).Should().BeNull();
    }

    // ==================== Lançamentos e relatório ====================

    [Fact]
    public void R1_D18_relatorio_tem_um_so_Particular()
    {
        var catalogo = new[]
        {
            new ConvenioCadastro { Codigo = "Particular", Nome = "Particular", GeraGuia = true },
            new ConvenioCadastro { Codigo = "Unimed", Nome = "Unimed", GeraGuia = true },
            new ConvenioCadastro { Codigo = "Antigo", Nome = "Antigo", GeraGuia = true, Ativo = false }
        };
        var opcoes = RelatorioDeAtendimentosRegras.OpcoesDeConvenio(catalogo);
        opcoes.Count(o => o.Rotulo == "Particular").Should().Be(1);
        opcoes.Select(o => o.Rotulo).Should().Equal("Particular", "Antigo (inativo)", "Unimed");
    }

    [Fact]
    public void R8_D1_de_depois_de_ate_troca_e_avisa()
    {
        LancamentosNaTela.FraseDaTroca(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 1)).Should()
            .Be("Troquei De e Até: a data inicial era depois da final. Mostrando de 01/12/2026 a 11/12/2026.");
        LancamentosNaTela.FraseDaTroca(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 11)).Should().BeNull();
    }

    [Fact]
    public void R8_D2_data_vazia_ou_absurda_nao_e_lida()
    {
        LancamentosNaTela.LerData("", out _).Should().BeFalse();
        LancamentosNaTela.LerData(null, out _).Should().BeFalse();
        LancamentosNaTela.LerData("0002-12-11", out _).Should().BeFalse();
        LancamentosNaTela.LerData("2026-12-11", out var d).Should().BeTrue();
        d.Should().Be(new DateOnly(2026, 12, 11));
        LancamentosNaTela.DeVazio.Should().Be("Escolha a data inicial.");
        LancamentosNaTela.AteVazio.Should().Be("Escolha a data final.");
    }

    // ==================== Gerente (Clínico R8) ====================

    [Fact]
    public void R8_A4_capa_explica_categoria_valor_e_executante()
    {
        CapaFaturamentoService.ExplicarCategoria(Categoria.Amarela).Should().Be("Amarela — só acupuntura: não haverá 2º código");
        CapaFaturamentoService.ExplicarCategoria(Categoria.Verde).Should().Contain("haverá 2º código");

        var comGuia = new CodigoFaturamento { GuiaAns = new GuiaTissConsulta { ValorProcedimento = 120m, NomeProfissional = "Dra. Ficticia" } };
        var semGuia = new CodigoFaturamento();
        CapaFaturamentoService.ValorDaGuia(comGuia).Should().Be("R$ 120,00");
        CapaFaturamentoService.ValorDaGuia(semGuia).Should().Be("—");

        CapaFaturamentoService.Executante([semGuia, comGuia], "Dr. Agenda").Should().Be("Dra. Ficticia");
        CapaFaturamentoService.Executante([semGuia], "Dr. Agenda").Should().Be("Dr. Agenda");
        CapaFaturamentoService.Executante([semGuia], null).Should().BeNull();
    }

    [Fact]
    public void R8_A12_tempo_medio_ignora_baixa_antes_do_atendimento()
    {
        var atendimento = new Atendimento { Data = new DateOnly(2026, 12, 1) };
        var codigos = new[]
        {
            new CodigoFaturamento { Atendimento = atendimento, DataBaixa = new DateOnly(2026, 12, 3) },
            new CodigoFaturamento { Atendimento = atendimento, DataBaixa = new DateOnly(2026, 12, 5) },
            new CodigoFaturamento { Atendimento = atendimento, DataBaixa = new DateOnly(2026, 11, 1) }
        };
        RelatorioService.TempoMedioAteBaixa(codigos).Should().Be(3.0);
        RelatorioService.TempoMedioAteBaixa([codigos[2]]).Should().BeNull();
    }

    // ==================== apoio ====================

    private static void Esperar(Func<bool> condicao,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condicao))] string? qual = null)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            try { if (condicao()) return; }
            catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
            catch (ElementNotFoundException) { }
            Thread.Sleep(25);
        }
        throw new TimeoutException($"A condição não aconteceu a tempo: {qual}");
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
