using Bunit;
using Clinica.Application;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Clinica.Ui.Blazor.Telas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O FINALIZAR DO MÉDICO QUE TAMBÉM É GERENTE (dez/2026, caso real na clínica): ele escrevia a evolução, finalizava e
/// o "Concluir sessão" do perfil Gerente encerrava SEM gravar a folha — a evolução só entrava horas depois, pela
/// conclusão automática por prazo, em nome do sistema. A regra (<see cref="FinalizacaoDaSessao.Modo"/>) e a TELA do
/// paciente de verdade, clicada: o mesmo clique grava a evolução em nome de quem escreveu e encerra. Dados fictícios.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class FinalizarDoMedicoGerenteTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public FinalizarDoMedicoGerenteTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    // ==================== A regra ====================

    [Theory]
    [InlineData(PerfilAcesso.Profissional, 2, 2, true, true, ModoDeFinalizar.ComoMedico)]
    [InlineData(PerfilAcesso.Gerente, 2, 2, true, true, ModoDeFinalizar.ComoMedico)]       // o médico-gerente no PRÓPRIO horário
    [InlineData(PerfilAcesso.Gerente, 2, 2, false, false, ModoDeFinalizar.ComoMedico)]
    [InlineData(PerfilAcesso.Gerente, null, 2, false, true, ModoDeFinalizar.GerenteConclui)]
    [InlineData(PerfilAcesso.Gerente, 3, 2, false, true, ModoDeFinalizar.GerenteConclui)]  // o horário é de outro
    [InlineData(PerfilAcesso.Gerente, 3, 2, true, true, ModoDeFinalizar.GerenteSalvaEConclui)]
    [InlineData(PerfilAcesso.Gerente, null, 2, true, false, ModoDeFinalizar.GerenteNaoPodeSalvar)]
    [InlineData(PerfilAcesso.Gerente, null, null, true, true, ModoDeFinalizar.GerenteSalvaEConclui)] // sem profissional: não é "o próprio"
    public void Quem_finaliza_decide_como(PerfilAcesso perfil, int? doUsuario, int? doHorario, bool textoNaoSalvo,
        bool podeEditar, ModoDeFinalizar esperado)
        => Assert.Equal(esperado, FinalizacaoDaSessao.Modo(perfil, doUsuario, doHorario, textoNaoSalvo, podeEditar));

    [Fact]
    public void Gerente_no_proprio_horario_nao_e_tratado_como_gerente()
    {
        Assert.False(FinalizacaoDaSessao.ComoGerente(PerfilAcesso.Gerente, 2, 2));
        Assert.True(FinalizacaoDaSessao.ComoGerente(PerfilAcesso.Gerente, 3, 2));
        Assert.False(FinalizacaoDaSessao.ComoGerente(PerfilAcesso.Profissional, 3, 2));
    }

    // ==================== A tela, clicada ====================

    // A espera é pela TELA (o aviso de conclusão, o diálogo), nunca pelo banco: o banco das telas é UMA
    // SqliteConnection, e ler por ela da thread do teste enquanto o Finalizar grava numa transação pela mesma
    // conexão travava o lote do CI para sempre. O banco só é lido depois que a tela disse que terminou.
    // O Timeout faz um travamento futuro reprovar em 2 min, em vez de prender o CI.

    [Fact(Timeout = 120_000)]
    public async Task Medico_gerente_finaliza_com_texto_nao_salvo_e_a_evolucao_grava_em_nome_dele_no_mesmo_clique()
    {
        var (paciente, agendamento, profissionalId) = Semear();
        var medicoGerente = Usuario(PerfilAcesso.Gerente, profissionalId);
        new SessaoUsuario().Entrar(medicoGerente);
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();

        tela.WaitForAssertion(() => Assert.True(Botao(tela, "Salvar e finalizar") is { } b && !b.HasAttribute("disabled")), Prazo);
        Assert.Null(Botao(tela, "Concluir sessão")); // o rótulo é o do médico
        await DigitarAsync(tela, "Dor lombar melhor após a sessão. Mantida a conduta.");
        Botao(tela, "Salvar e finalizar")!.Click();

        tela.WaitForAssertion(() => Assert.True(tela.Markup.Contains("Sessão concluída") || dialogos.Atual is not null), Prazo);
        Assert.Null(dialogos.Atual); // nenhuma pergunta de gerente
        using var db = Db();
        Assert.NotNull(db.Agendamentos.AsNoTracking().Single(a => a.Id == agendamento.Id).FimAtendimentoEm);
        var evolucao = db.Evolucoes.AsNoTracking().Single(e => e.PacienteId == paciente.Id);
        Assert.Equal("Dor lombar melhor após a sessão. Mantida a conduta.", evolucao.TextoEvolucao);
        Assert.Equal(medicoGerente.Login, evolucao.CriadoPor);
        Assert.Contains(db.Auditoria.AsNoTracking(), a => a.Acao == "EvolucaoRegistrada" && a.PacienteId == paciente.Id);
    }

    [Fact(Timeout = 120_000)]
    public async Task Gerente_conclui_sessao_de_outro_com_texto_nao_salvo_grava_antes_de_concluir()
    {
        var (paciente, agendamento, _) = Semear();
        // A direção que ESCREVE é profissional de saúde (outro médico): o acesso sem profissional
        // vinculado não escreve evolução (R1-A17, homologação 11/12/2026) — ver o teste abaixo.
        var gerente = Usuario(PerfilAcesso.Gerente, profissionalId: OutroProfissional());
        new SessaoUsuario().Entrar(gerente);
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();

        tela.WaitForAssertion(() => Assert.True(Botao(tela, "Concluir sessão") is { } b && !b.HasAttribute("disabled")), Prazo);
        await DigitarAsync(tela, "Complemento escrito pela direção.");
        Botao(tela, "Concluir sessão")!.Click();

        tela.WaitForAssertion(() => Assert.NotNull(dialogos.Atual), Prazo);
        Assert.Equal(FinalizacaoDaSessao.PerguntaGerenteSalvaTitulo, dialogos.Atual!.Titulo);
        await tela.InvokeAsync(() => dialogos.Responder(dialogos.Atual!, true));

        tela.WaitForAssertion(() => Assert.Contains("Sessão concluída", tela.Markup), Prazo);
        using var db = Db();
        Assert.NotNull(db.Agendamentos.AsNoTracking().Single(a => a.Id == agendamento.Id).FimAtendimentoEm);
        var evolucao = db.Evolucoes.AsNoTracking().Single(e => e.PacienteId == paciente.Id);
        Assert.Equal("Complemento escrito pela direção.", evolucao.TextoEvolucao);
        Assert.Equal(gerente.Login, evolucao.CriadoPor);
    }

    /// <summary>R1-A17 (homologação 11/12/2026): a gestão sem profissional vinculado gravava
    /// sessão com autor "—". A folha abre só para leitura, com o porquê, e a conclusão segue.</summary>
    [Fact(Timeout = 120_000)]
    public async Task Gerente_sem_profissional_le_a_folha_sem_escrever_e_ainda_conclui()
    {
        var (paciente, agendamento, _) = Semear();
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, profissionalId: null));
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();

        tela.WaitForAssertion(() => Assert.True(Botao(tela, "Concluir sessão") is { } b && !b.HasAttribute("disabled")), Prazo);
        Botao(tela, "Concluir sessão")!.Click();
        tela.WaitForAssertion(() => Assert.NotNull(dialogos.Atual), Prazo);
        Assert.Equal(FinalizacaoDaSessao.PerguntaGerenteTitulo, dialogos.Atual!.Titulo);
        await tela.InvokeAsync(() => dialogos.Responder(dialogos.Atual!, false));

        // A folha diz por que não se escreve aqui (o Aviso da seção do atendimento).
        tela.WaitForAssertion(() => Assert.Contains("Este acesso não está vinculado a um profissional", tela.Markup), Prazo);
        Assert.StartsWith("Só profissional de saúde escreve evolução.",
            Clinica.Ui.Blazor.Componentes.SecoesDoPaciente.FolhaDoAtendimento.FraseSemProfissional);
    }

    // D161 (F11.4): no PRÓPRIO horário o médico-gerente é o médico — o "Salvar sessão" grava, conclui e gera as
    // guias, como o Salvar do Profissional. No horário de OUTRO profissional ele continua só gravando.
    [Fact(Timeout = 120_000)]
    public async Task D161_medico_gerente_no_proprio_horario_salvar_conclui_e_no_de_outro_so_grava()
    {
        var (paciente, agendamento, profissionalId) = Semear();
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, profissionalId));
        using (var ctx = Contexto())
        {
            var tela = Abrir(ctx, paciente, agendamento);
            // Homologação 20/12: no próprio horário fica UM botão — o "Salvar sessão" fazia o mesmo e saiu.
            tela.WaitForAssertion(() => Assert.True(Botao(tela, "Salvar e finalizar") is { } b && !b.HasAttribute("disabled")), Prazo);
            Assert.Null(Botao(tela, "Salvar sessão"));
            await DigitarAsync(tela, "Sessão do próprio médico-gerente.");
            Botao(tela, "Salvar e finalizar")!.Click();
            tela.WaitForAssertion(() => Assert.Contains("Sessão salva e concluída", tela.Markup), Prazo);
        }
        using (var db = Db())
            Assert.NotNull(db.Agendamentos.AsNoTracking().Single(a => a.Id == agendamento.Id).FimAtendimentoEm);

        var (paciente2, agendamento2, _) = Semear();
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, OutroProfissional()));
        using (var ctx = Contexto())
        {
            var tela = Abrir(ctx, paciente2, agendamento2);
            tela.WaitForAssertion(() => Assert.True(Botao(tela, "Salvar sessão") is { } b && !b.HasAttribute("disabled")), Prazo);
            await DigitarAsync(tela, "Complemento da direção, sem concluir.");
            Botao(tela, "Salvar sessão")!.Click();
            tela.WaitForAssertion(() => Assert.Contains("Sessão registrada no prontuário.", tela.Markup), Prazo);
            Assert.DoesNotContain("Sessão salva e concluída", tela.Markup);
        }
        using (var db = Db())
            Assert.Null(db.Agendamentos.AsNoTracking().Single(a => a.Id == agendamento2.Id).FimAtendimentoEm);

        Assert.True(FinalizacaoDaSessao.SalvarConclui(PerfilAcesso.Profissional, 3, 2));
        Assert.True(FinalizacaoDaSessao.SalvarConclui(PerfilAcesso.Gerente, 2, 2));
        Assert.False(FinalizacaoDaSessao.SalvarConclui(PerfilAcesso.Gerente, 3, 2));
        Assert.False(FinalizacaoDaSessao.SalvarConclui(PerfilAcesso.Gerente, null, null));
    }

    // D170 (F11.4): o clique duplo no "Salvar e finalizar" concluía uma vez, mas o 2º clique (que chega depois de o
    // botão sumir) trocava "Sessão concluída" por "Não há atendimento em curso para finalizar.".
    [Fact(Timeout = 120_000)]
    public async Task D170_segundo_clique_depois_de_concluir_nao_vira_erro_e_nao_conclui_de_novo()
    {
        var (paciente, agendamento, profissionalId) = Semear();
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, profissionalId));
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);

        tela.WaitForAssertion(() => Assert.True(Botao(tela, "Salvar e finalizar") is { } b && !b.HasAttribute("disabled")), Prazo);
        await DigitarAsync(tela, "Sessão do clique duplo.");
        Botao(tela, "Salvar e finalizar")!.Click();
        tela.WaitForAssertion(() => Assert.Contains("Sessão concluída", tela.Markup), Prazo);

        // O 2º clique, já com a sessão concluída neste circuito. O Blazor Server ainda entrega o evento ao botão que
        // sumiu até o navegador confirmar o desenho que o tirou: é o handler sendo chamado de novo, e a tela redesenha.
        await tela.InvokeAsync(() => tela.Instance.FinalizarSessaoAsync());
        tela.Render();
        Assert.Contains("Sessão concluída", tela.Markup);
        Assert.DoesNotContain(FinalizacaoDaSessao.SemAtendimento, tela.Markup);
        using var db = Db();
        Assert.Single(db.Atendimentos.AsNoTracking().Where(a => a.PacienteId == paciente.Id));
    }

    // D170: durante a conclusão o botão de finalizar da SEÇÃO também fica desligado (a ocupação era só a da seção,
    // e quem conclui é a tela): com a pergunta do gerente aberta, um 2º clique não tem onde cair.
    [Fact(Timeout = 120_000)]
    public async Task D170_botao_concluir_da_secao_fica_desligado_durante_a_conclusao()
    {
        var (paciente, agendamento, _) = Semear();
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, profissionalId: OutroProfissional()));
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();

        // O da seção (embaixo da folha), não o do cabeçalho: o do cabeçalho já ficava desligado.
        AngleSharp.Dom.IElement? DaSecao() => tela.FindAll(".at-folha-pagina button").FirstOrDefault(b => b.TextContent.Trim() == "Concluir sessão");
        tela.WaitForAssertion(() => Assert.True(DaSecao() is { } b && !b.HasAttribute("disabled")), Prazo);
        DaSecao()!.Click();
        tela.WaitForAssertion(() => Assert.NotNull(dialogos.Atual), Prazo);
        tela.WaitForAssertion(() => Assert.True(DaSecao()!.HasAttribute("disabled")), Prazo);

        await tela.InvokeAsync(() => dialogos.Responder(dialogos.Atual!, false));
        tela.WaitForAssertion(() => Assert.True(DaSecao() is { } b && !b.HasAttribute("disabled")), Prazo);
    }

    // D240: concluída pelo botão da FOLHA (outro componente), a tela soltava a ocupação sem se redesenhar, e o "Registrar
    // materiais" aparecia desligado até alguém trocar de seção.
    [Fact(Timeout = 120_000)]
    public async Task D240_concluida_pela_folha_a_sessao_oferece_registrar_materiais_ligado()
    {
        var (paciente, agendamento, _) = Semear();
        var gerente = Usuario(PerfilAcesso.Gerente, profissionalId: OutroProfissional());
        new SessaoUsuario().Entrar(gerente);
        using (var db = Db())
        {
            var repo = new ClinicaRepositorio(db);
            await new PoliticaMateriaisService(repo).SalvarAsync(ModoMateriais.Gestao, gerente.Id);
            // A política só alcança o que terminou depois de ligada: aqui, ligada desde ontem.
            await repo.SalvarConfiguracaoAsync(PoliticaMateriaisService.Chave, System.Text.Json.JsonSerializer.Serialize(
                new PoliticaMateriais(ModoMateriais.Gestao, DateTime.Today.AddDays(-1))));
            await repo.SalvarAsync();
        }
        try
        {
            using var ctx = Contexto();
            var tela = Abrir(ctx, paciente, agendamento);
            var dialogos = ctx.Services.GetRequiredService<Dialogos>();
            AngleSharp.Dom.IElement? DaSecao() => tela.FindAll(".at-folha-pagina button").FirstOrDefault(b => b.TextContent.Trim() == "Concluir sessão");
            tela.WaitForAssertion(() => Assert.True(DaSecao() is { } b && !b.HasAttribute("disabled")), Prazo);
            DaSecao()!.Click();
            // Cada pergunta do gerente se responde uma vez (a de sessão sem texto pode vir em seguida). A pergunta mora em
            // OUTRO componente: abrir não redesenha esta tela, e o WaitForAssertion só confere de novo quando ela redesenha.
            bool Concluiu() => tela.Markup.Contains("Sessão concluída");
            for (var i = 0; i < 3 && !Concluiu(); i++)
            {
                for (var ate = DateTime.UtcNow + Prazo; dialogos.Atual is null && !Concluiu() && DateTime.UtcNow < ate;) await Task.Delay(50);
                if (dialogos.Atual is { } pergunta) await tela.InvokeAsync(() => dialogos.Responder(pergunta, true));
            }
            tela.WaitForAssertion(() => Assert.Contains("Sessão concluída", tela.Markup), Prazo);
            tela.WaitForAssertion(() => Assert.NotNull(Botao(tela, "Registrar materiais")), Prazo);
            tela.WaitForAssertion(() => Assert.False(Botao(tela, "Registrar materiais")!.HasAttribute("disabled")), TimeSpan.FromSeconds(5));
        }
        finally
        {
            using var db = Db();
            await new PoliticaMateriaisService(new ClinicaRepositorio(db)).SalvarAsync(ModoMateriais.Desativado, gerente.Id);
        }
    }

    // D256 (homologação 23/12): a sessão que o Prof. A já escreveu e o gerente B conclui sem tocar em nada era tratada
    // como texto novo: gravava de novo, o registro passava para o nome do gerente e nascia uma "correção".
    [Theory(Timeout = 120_000)]
    [InlineData(false)]
    [InlineData(true)] // o mapa e a formatação também não são "texto novo"
    public async Task D256_gerente_conclui_a_sessao_ja_escrita_por_outro_sem_virar_o_autor(bool comMapaEFormatacao)
    {
        var (paciente, agendamento, autor) = Semear();
        await EscreverAsync(paciente, agendamento, autor, comMapaEFormatacao);
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, OutroProfissional()));
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();

        tela.WaitForAssertion(() => Assert.True(Botao(tela, "Concluir sessão") is { } b && !b.HasAttribute("disabled")), Prazo);
        tela.WaitForAssertion(() => Assert.NotEmpty(tela.FindComponents<EditorTextoClinico>()), Prazo);
        Botao(tela, "Concluir sessão")!.Click();
        await PerguntaAsync(dialogos);
        Assert.Equal(FinalizacaoDaSessao.PerguntaGerenteTitulo, dialogos.Atual!.Titulo);
        await tela.InvokeAsync(() => dialogos.Responder(dialogos.Atual!, true));

        tela.WaitForAssertion(() => Assert.Contains("Sessão concluída", tela.Markup), Prazo);
        using var db = Db();
        Assert.NotNull(db.Agendamentos.AsNoTracking().Single(a => a.Id == agendamento.Id).FimAtendimentoEm);
        var evolucao = db.Evolucoes.AsNoTracking().Single(e => e.PacienteId == paciente.Id);
        Assert.Equal(autor, evolucao.ProfissionalId);
        Assert.Equal(TextoDoAutor, evolucao.TextoEvolucao);
        Assert.Empty(db.VersoesEvolucao.AsNoTracking().Where(v => v.EvolucaoId == evolucao.Id));
    }

    [Fact(Timeout = 120_000)]
    public async Task D256_com_texto_novo_o_gerente_grava_no_nome_dele_e_a_versao_do_autor_fica()
    {
        var (paciente, agendamento, autor) = Semear();
        await EscreverAsync(paciente, agendamento, autor, comMapaEFormatacao: false);
        var direcao = OutroProfissional();
        new SessaoUsuario().Entrar(Usuario(PerfilAcesso.Gerente, direcao));
        using var ctx = Contexto();
        var tela = Abrir(ctx, paciente, agendamento);
        var dialogos = ctx.Services.GetRequiredService<Dialogos>();

        tela.WaitForAssertion(() => Assert.True(Botao(tela, "Concluir sessão") is { } b && !b.HasAttribute("disabled")), Prazo);
        await DigitarAsync(tela, TextoDoAutor + " Complemento da direção.");
        Botao(tela, "Concluir sessão")!.Click();
        await PerguntaAsync(dialogos);
        Assert.Equal(FinalizacaoDaSessao.PerguntaGerenteSalvaTitulo, dialogos.Atual!.Titulo);
        await tela.InvokeAsync(() => dialogos.Responder(dialogos.Atual!, true));

        tela.WaitForAssertion(() => Assert.Contains("Sessão concluída", tela.Markup), Prazo);
        using var db = Db();
        var evolucao = db.Evolucoes.AsNoTracking().Single(e => e.PacienteId == paciente.Id);
        Assert.Equal(direcao, evolucao.ProfissionalId);
        Assert.Equal(TextoDoAutor + " Complemento da direção.", evolucao.TextoEvolucao);
        Assert.Equal(autor, db.VersoesEvolucao.AsNoTracking().Single(v => v.EvolucaoId == evolucao.Id).ProfissionalId);
    }

    // A trava do serviço: por qualquer porta, gravar o mesmo conteúdo não troca o autor. O mapa é conteúdo.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task D256_o_servico_so_troca_o_autor_quando_o_conteudo_muda(bool mudaOTexto, bool mudaOMapa)
    {
        var (paciente, agendamento, autor) = Semear();
        var id = await EscreverAsync(paciente, agendamento, autor, comMapaEFormatacao: true);
        var direcao = OutroProfissional();

        using (var db = Db())
            await new ProntuarioService(new ClinicaRepositorio(db)).SalvarAsync(
                Escrita(paciente, agendamento, direcao, id, mudaOTexto ? TextoDoAutor + " Mudou." : TextoDoAutor),
                "direcao", mapa: MapaEscrito(mudaOMapa ? .5 : .4));

        using var conferencia = Db();
        var evolucao = conferencia.Evolucoes.AsNoTracking().Single(e => e.Id == id);
        var mudou = mudaOTexto || mudaOMapa;
        Assert.Equal(mudou ? direcao : autor, evolucao.ProfissionalId);
        Assert.Equal(mudou ? 1 : 0, conferencia.VersoesEvolucao.AsNoTracking().Count(v => v.EvolucaoId == id));
    }

    private const string TextoDoAutor = "Sessão escrita pelo profissional que atendeu.";

    private static Evolucao Escrita(Paciente paciente, Agendamento agendamento, int profissionalId, int id, string texto) => new()
    {
        Id = id, PacienteId = paciente.Id, AgendamentoId = agendamento.Id, ProfissionalId = profissionalId,
        Data = DateOnly.FromDateTime(agendamento.DataHora), TextoEvolucao = texto
    };

    private static MapaCorporal MapaEscrito(double x) => new()
    {
        Observacoes = "Pontos da sessão",
        Pontos = [new PontoMapa { Face = FaceCorpo.Frente, X = x, Y = .6, Nome = "VB34", Ordem = 1 }]
    };

    private async Task<int> EscreverAsync(Paciente paciente, Agendamento agendamento, int autor, bool comMapaEFormatacao)
    {
        using var db = Db();
        var dados = Escrita(paciente, agendamento, autor, 0, TextoDoAutor);
        if (comMapaEFormatacao)
            dados.TextoEvolucaoFormatado = TextoFormatado.Guardar([new TrechoTexto("Sessão", Negrito: true), new TrechoTexto(TextoDoAutor["Sessão".Length..])]);
        return (await new ProntuarioService(new ClinicaRepositorio(db)).SalvarAsync(dados, "autor",
            mapa: comMapaEFormatacao ? MapaEscrito(.4) : null)).Id;
    }

    /// <summary>A pergunta mora em OUTRO componente: abrir não redesenha esta tela, então se confere de tempo em tempo.</summary>
    private static async Task PerguntaAsync(Dialogos dialogos)
    {
        for (var ate = DateTime.UtcNow + Prazo; dialogos.Atual is null && DateTime.UtcNow < ate;) await Task.Delay(50);
        Assert.NotNull(dialogos.Atual);
    }

    private int OutroProfissional()
    {
        using var db = Db();
        var p = new Profissional { Nome = $"Dra. Direção {Guid.NewGuid():N}"[..24], NomeCurto = "Direção" };
        db.Add(p);
        db.SaveChanges();
        return p.Id;
    }

    // ==================== Apoio ====================

    private IRenderedComponent<TelaDoPaciente> Abrir(TestContext ctx, Paciente paciente, Agendamento agendamento)
    {
        ctx.Services.GetRequiredService<PedidoDaTelaDoPaciente>().Definir(
            new PacienteNoPosto(paciente.Id, paciente.Nome, agendamento.Id, null, DateOnly.FromDateTime(agendamento.DataHora)),
            TelaDoPacienteNaTela.Atendimento);
        return ctx.RenderComponent<TelaDoPaciente>();
    }

    /// <summary>O que o módulo JS do editor faz a cada tecla: devolve os trechos lidos do campo.</summary>
    private static async Task DigitarAsync(IRenderedFragment f, string texto)
    {
        f.WaitForAssertion(() => Assert.NotEmpty(f.FindComponents<EditorTextoClinico>()), Prazo);
        var editor = f.FindComponent<EditorTextoClinico>();
        await editor.InvokeAsync(() => editor.Instance.Mudou([new TrechoTexto(texto)]));
    }

    private static AngleSharp.Dom.IElement? Botao(IRenderedFragment f, string rotulo)
        => f.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == rotulo);

    private UsuarioSistema Usuario(PerfilAcesso perfil, int? profissionalId)
    {
        var marca = Guid.NewGuid().ToString("N")[..10];
        using var db = Db();
        var u = new UsuarioSistema
        {
            Nome = $"Usuário {marca}", Login = $"u{marca}", Perfil = perfil, ProfissionalId = profissionalId,
            Ativo = true, CriadoEm = DateTime.Today
        };
        db.Add(u);
        db.SaveChanges();
        return u;
    }

    /// <summary>Um profissional, um paciente particular e um horário de HOJE, PRÓPRIOS do teste.</summary>
    private (Paciente Paciente, Agendamento Agendamento, int ProfissionalId) Semear()
    {
        var marca = Guid.NewGuid().ToString("N")[..10];
        using var db = Db();
        var prof = new Profissional { Nome = $"Dr. Finaliza {marca}", NomeCurto = $"Finaliza {marca}" };
        var paciente = new Paciente { Nome = $"Paciente Finaliza {marca}", ConvenioCodigo = "Particular" };
        db.AddRange(prof, paciente);
        db.SaveChanges();
        var ag = new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = prof.Id, DataHora = DateTime.Today.AddHours(9),
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
            ModalidadeCodigo = nameof(ModalidadeAtendimento.AcupunturaSimples), Status = StatusAgendamento.Agendado,
            DuracaoMinutos = 30, CriadoPor = "teste", CriadoEm = DateTime.Today
        };
        db.Add(ag);
        db.SaveChanges();
        return (paciente, ag, prof.Id);
    }

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext Contexto()
    {
        var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(new HostMudo());
        return ctx;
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
