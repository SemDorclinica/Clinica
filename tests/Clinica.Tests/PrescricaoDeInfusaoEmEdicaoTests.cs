using Clinica.Application.Abstracoes;
using Clinica.Application.Assinatura;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O editor da prescrição de infusão depois de sair do WPF (out/2026): o estado e a gravação do
/// antigo <c>PrescricaoInternaEdicaoViewModel</c> moram em <see cref="PrescricaoDeInfusaoEmEdicao"/>
/// (Application), e estes testes são o PORTE das conferências que a ferramenta
/// <c>tools/VerificarInfusao</c> fazia sobre o ViewModel — a ferramenta saiu junto com a janela.
/// O que ela renderizava em PNG não tem porte: o leiaute é Razor, e quem o abre e clica é o
/// <c>TelasBlazorAbremTests</c>.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class PrescricaoDeInfusaoEmEdicaoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly DbContextOptions<ClinicaDbContext> _opcoes;
    private readonly ServiceProvider _provedor;
    private readonly IServiceScopeFactory _escopos;
    private static Task<bool> Sim(string _, string __) => Task.FromResult(true);

    public PrescricaoDeInfusaoEmEdicaoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _opcoes = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        using (var db = new ClinicaDbContext(_opcoes)) db.Database.EnsureCreated();
        var s = new ServiceCollection();
        s.AddClinica("Host=teste;Database=teste");
        s.AddScoped(_ => new ClinicaDbContext(_opcoes));
        _provedor = s.BuildServiceProvider();
        _escopos = _provedor.GetRequiredService<IServiceScopeFactory>();
    }

    public void Dispose()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        _provedor.Dispose();
        _conn.Dispose();
    }

    [Fact]
    public async Task Abre_com_uma_infusao_e_a_lidocaina_orienta_quantidade_sem_preencher_a_dose()
    {
        var c = await CenarioAsync();
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();

        editor.MensagemEhErro.Should().BeFalse(editor.Mensagem);
        editor.Infusoes.Should().HaveCount(1, "só a Infusão 1 ao abrir");

        var lidocaina = BuscaMedicamentos.Buscar(editor.CatalogoMedicamentos, "li").First();
        editor.Infusoes[0].Itens[0].Descricao = lidocaina.Texto;
        editor.Infusoes[0].Itens[0].Dose.Should().BeNull("escolher o medicamento não define dose");
        editor.Infusoes[0].Itens[0].DicaDose.Should().Be("Quantidade em mL");
    }

    [Fact]
    public async Task Modelo_guarda_a_composicao_sem_notas_do_paciente_e_nao_reaproveita_horario()
    {
        var c = await CenarioAsync();
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();
        var grupo = editor.Infusoes[0];
        grupo.Itens[0].Descricao = "Lidocaína 2%";
        grupo.Volume = "250 mL"; grupo.Itens[0].Dose = "7 mL"; grupo.Horario = "09:00";
        grupo.Itens[0].Observacoes = "Nota do paciente fictício";

        (await editor.SalvarModeloAsync(grupo, "Composição demonstrativa")).Should().BeTrue(editor.Mensagem);
        var modelo = editor.Modelos.Single(m => m.Nome == "Composição demonstrativa");
        var conteudo = ModeloInfusao.Ler(modelo.ConfiguracaoInfusao);
        conteudo.Indicacao.Should().BeNull();
        conteudo.Observacoes.Should().BeNull();
        conteudo.Itens.Should().OnlyContain(i => i.Observacoes == null, "o modelo é da clínica, a nota é do paciente");

        editor.CriarInfusao();
        editor.Infusoes.Should().HaveCount(2);
        await editor.AplicarModeloAsync(editor.Infusoes[1], modelo, Sim);
        editor.Infusoes[1].Horario.Should().BeNull("o modelo não reaproveita horário");
    }

    [Fact]
    public async Task Rascunho_conserva_as_duas_infusoes_e_reabrir_devolve_dose_e_preparo()
    {
        var c = await CenarioAsync();
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();
        editor.Infusoes[0].Itens[0].Descricao = "Lidocaína 2%";
        editor.Infusoes[0].Itens[0].Dose = "7 mL";
        editor.Infusoes[0].Volume = "250 mL";
        editor.CriarInfusao();
        editor.Infusoes[1].Itens[0].Descricao = "Dexametasona 4 mg";
        editor.Infusoes[1].Diluente = "Diluente demonstrativo";
        editor.Infusoes[1].Volume = "100 mL";

        await editor.SalvarRascunhoAsync();
        editor.MensagemEhErro.Should().BeFalse(editor.Mensagem);

        await using var db = new ClinicaDbContext(_opcoes);
        var p = await db.PrescricoesInternas.Include(x => x.Itens).SingleAsync();
        p.Itens.OrderBy(i => i.Ordem).Select(i => i.GrupoInfusao).Should().Equal(1, 2);

        var reaberta = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId, prescricaoId: p.Id);
        await reaberta.InicializarAsync();
        reaberta.Infusoes.Should().HaveCount(2);
        reaberta.Infusoes[0].Itens[0].Dose.Should().Be("7 mL");
        reaberta.Infusoes[1].Volume.Should().Be("100 mL");
    }

    [Fact]
    public void Itens_antigos_independentes_nao_viram_uma_mistura()
    {
        var legado = GrupoInfusaoEdicao.Carregar([new() { Descricao = "A" }, new() { Descricao = "B" }], false, null, null);
        legado.Should().HaveCount(2);
    }

    [Fact]
    public async Task Com_continuidade_libera_sem_registrar_assinatura_inexistente_e_sem_pedir_certificado()
    {
        var c = await CenarioAsync(continuidade: true);
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();
        editor.ContinuidadeAtiva.Should().BeTrue();
        editor.Infusoes[0].Itens[0].Descricao = "Lidocaína 2%";
        editor.Infusoes[0].Itens[0].Dose = "7 mL";
        var pediuCertificado = false;

        await editor.AssinarAsync(Sim, _ => { pediuCertificado = true; return Task.FromResult<CertificadoAssinatura?>(null); });

        editor.MensagemEhErro.Should().BeFalse(editor.Mensagem);
        editor.Liberou.Should().BeTrue();
        editor.Assinou.Should().BeFalse();
        pediuCertificado.Should().BeFalse();
        await using var db = new ClinicaDbContext(_opcoes);
        var p = await db.PrescricoesInternas.SingleAsync();
        p.Situacao.Should().Be(SituacaoPrescricao.Liberada);
        p.AssinadaEm.Should().BeNull();
    }

    [Fact]
    public async Task Sem_continuidade_desistir_no_seletor_grava_o_rascunho_e_nao_libera()
    {
        var c = await CenarioAsync();
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();
        editor.Infusoes[0].Itens[0].Descricao = "Lidocaína 2%";

        await editor.AssinarAsync(Sim, _ => Task.FromResult<CertificadoAssinatura?>(null));

        editor.Liberou.Should().BeFalse();
        await using var db = new ClinicaDbContext(_opcoes);
        (await db.PrescricoesInternas.SingleAsync()).Situacao.Should().Be(SituacaoPrescricao.Rascunho);
    }

    /// <summary>D101 (homologação 19/12/2026): na gestão web o seletor do A1 devolve nulo sempre, e o botão saía calado.</summary>
    [Fact]
    public async Task Onde_a_infusao_nao_se_assina_o_desistiu_diz_o_motivo_e_onde_assinar()
    {
        var c = await CenarioAsync();
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();
        editor.Infusoes[0].Itens[0].Descricao = "Lidocaína 2%";

        await editor.AssinarAsync(Sim, _ => Task.FromResult<CertificadoAssinatura?>(null), InfusaoSemAssinaturaNesteAcesso.Prescricao);

        editor.Mensagem.Should().Be(InfusaoSemAssinaturaNesteAcesso.Prescricao);
        editor.Mensagem.Should().Contain("no posto").And.Contain("A1");
        editor.MensagemEhErro.Should().BeTrue();
        editor.Liberou.Should().BeFalse();
        await using var db = new ClinicaDbContext(_opcoes);
        (await db.PrescricoesInternas.SingleAsync()).Situacao.Should().Be(SituacaoPrescricao.Rascunho);

        // As duas telas leem a porta, e a gestão web diz que não assina a infusão.
        string Ler(params string[] partes)
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
            return File.ReadAllText(Path.Combine([d!.FullName, .. partes]));
        }
        Ler("src", "Clinica.Ui.Blazor", "Formularios", "Infusao", "PrescricaoDeInfusaoForm.razor")
            .Should().Contain("Assinatura.AssinaInfusao ? null : InfusaoSemAssinaturaNesteAcesso.Prescricao");
        Ler("src", "Clinica.Ui.Blazor", "Formularios", "Infusao", "FolhaDeExecucaoForm.razor")
            .Should().Contain("if (!Assinatura.AssinaInfusao) Falar(InfusaoSemAssinaturaNesteAcesso.Execucao, true);");
        Ler("src", "Clinica.Gestao.Web", "Hospedagem", "AssinaturaNaGestao.cs").Should().Contain("public bool AssinaInfusao => false;");
    }

    /// <summary>R2-A1 (homologação 11/12/2026): a gerente sem profissional vinculado via
    /// "Assinar e enviar à sala" aceso e criava prescrição "prescrita por —".</summary>
    [Fact]
    public async Task Gerente_sem_profissional_vinculado_nao_assina_nem_cria_prescricao()
    {
        var c = await CenarioAsync();
        await using (var db = new ClinicaDbContext(_opcoes))
        {
            var gerente = await new AcessoService(new ClinicaRepositorio(db))
                .CriarAsync("Gerente de demonstração", "demo.gerente.infusao", "Teste#Gerente2026", PerfilAcesso.Gerente);
            await db.SaveChangesAsync();
            new SessaoUsuario().Entrar(gerente);
        }
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", profissionalId: null);
        await editor.InicializarAsync();
        editor.Infusoes[0].Itens[0].Descricao = "Lidocaína 2%";

        PrescricaoDeInfusaoEmEdicao.PodePrescrever.Should().BeTrue("a gerente tem todas as permissões");
        editor.PodeAssinar.Should().BeFalse("sem profissional não há prescritor");

        await editor.AssinarAsync(Sim, _ => Task.FromResult<CertificadoAssinatura?>(null));

        editor.Mensagem.Should().Be(PrescricaoDeInfusaoEmEdicao.FraseSemPrescritor);
        editor.MensagemEhErro.Should().BeTrue();
        await using var conferir = new ClinicaDbContext(_opcoes);
        (await conferir.PrescricoesInternas.CountAsync()).Should().Be(0);
    }

    /// <summary>R2-D1 (homologação 11/12/2026): "Use Liberar para enfermagem" com o botão
    /// "Assinar e enviar à sala" na tela.</summary>
    [Fact]
    public async Task Rascunho_salvo_cita_o_botao_que_esta_na_tela()
    {
        var c = await CenarioAsync();
        var editor = new PrescricaoDeInfusaoEmEdicao(_escopos, c.PacienteId, "Paciente fictício", c.ProfissionalId);
        await editor.InicializarAsync();
        editor.Infusoes[0].Itens[0].Descricao = "Lidocaína 2%";

        await editor.SalvarRascunhoAsync();

        editor.MensagemEhErro.Should().BeFalse(editor.Mensagem);
        editor.Mensagem.Should().Be($"Rascunho salvo. Para enviar, use {editor.RotuloLiberacao}.");
        editor.Mensagem.Should().Contain("Assinar e enviar à sala");
    }

    /// <summary>D106 (homologação 19/12/2026): "Use Assinar e enviar à sala para enviar à sala." repetia o destino.</summary>
    [Fact]
    public void A_frase_do_rascunho_nao_repete_enviar_a_sala_com_a_chave_ligada_ou_desligada()
    {
        PrescricaoDeInfusaoEmEdicao.FraseDoRascunho("Assinar e enviar à sala")
            .Should().Be("Rascunho salvo. Para enviar, use Assinar e enviar à sala.");
        PrescricaoDeInfusaoEmEdicao.FraseDoRascunho("Liberar para enfermagem")
            .Should().Be("Rascunho salvo. Para enviar, use Liberar para enfermagem.");
    }

    // ==================== Apoio ====================

    private sealed record Cenario(int PacienteId, int ProfissionalId);

    private async Task<Cenario> CenarioAsync(bool continuidade = false)
    {
        await using var db = new ClinicaDbContext(_opcoes);
        var paciente = new Paciente { Nome = "Paciente fictício — demonstração" };
        var profissional = new Profissional { Nome = "Médico de demonstração", RegistroConselho = "CRM-SP 123456", Cpf = "11111111111", Ativo = true };
        db.Pacientes.Add(paciente); db.Profissionais.Add(profissional);
        await db.SaveChangesAsync();
        var repo = new ClinicaRepositorio(db);
        var usuario = await new AcessoService(repo).CriarAsync(profissional.Nome, "demo.infusao", "Teste#Infusao2026", PerfilAcesso.Profissional);
        usuario.ProfissionalId = profissional.Id; usuario.Profissional = profissional;
        await db.SaveChangesAsync();
        if (continuidade)
        {
            await repo.SalvarConfiguracaoAsync(ContinuidadeSemAssinatura.Configuracao, "true");
            await repo.SalvarAsync();
        }
        new SessaoUsuario().Entrar(usuario);
        return new Cenario(paciente.Id, profissional.Id);
    }
}
