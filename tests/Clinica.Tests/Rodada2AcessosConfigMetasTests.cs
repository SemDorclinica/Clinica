using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Rodada 2 da homologação de 11/12 (Atrapalha e Detalhes) — Acessos, Configurações e Metas:
/// G1-A2 (login longo), G2-D1 (inativos), G5-D3 (último gestor sob trava), G1-A6 (teto do
/// backup), D48/G1-D3 (sessões inteiras), G1-D4 (mês fechado), D49 (substituir pede confirmação).
/// Dados fictícios.
/// </summary>
public class Rodada2AcessosConfigMetasTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public Rodada2AcessosConfigMetasTests()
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

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }

    private static string Ler(params string[] partes) => File.ReadAllText(Path.Combine([Raiz(), .. partes]));

    // ================================================================ G1-A6 backup

    [Theory]
    [InlineData("31", "8")]
    [InlineData("7", "61")]
    [InlineData("0", "8")]
    public void G1_A6_backup_recusa_intervalo_e_copias_fora_do_teto(string intervalo, string copias)
    {
        ConfiguracoesDaClinicaNaTela.LerPoliticaBackup(intervalo, copias, out var erro).Should().BeNull();
        erro.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void G1_A6_backup_aceita_os_limites()
    {
        ConfiguracoesDaClinicaNaTela.LerPoliticaBackup("30", "60", out var erro)
            .Should().Be((ConfiguracoesDaClinicaNaTela.IntervaloBackupMaximo, ConfiguracoesDaClinicaNaTela.CopiasBackupMaximo));
        erro.Should().BeNull();
    }

    // ================================================================ Metas

    [Fact]
    public void D48_sessoes_fracionadas_sao_recusadas_na_tela()
    {
        MetasNaTela.TentarLerAlvo("2,5", IndicadorMeta.Sessoes, out _, out var erro).Should().BeFalse();
        erro.Should().Contain("inteiro");
        MetasNaTela.TentarLerAlvo("120", IndicadorMeta.Sessoes, out var valor, out _).Should().BeTrue();
        valor.Should().Be(120);
    }

    [Fact]
    public async Task D48_sessoes_fracionadas_sao_recusadas_no_servico()
    {
        var metas = new MetaService(_repo, new FinanceiroService(_repo), new IndicadoresService(_repo, new ParametrosService(_repo)));
        await FluentActions.Awaiting(() => metas.DefinirAsync(2026, 12, IndicadorMeta.Sessoes, 2.5m))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*inteiro*");
        (await metas.DefinirAsync(2026, 12, IndicadorMeta.Sessoes, 3m)).Valor.Should().Be(3m);
    }

    [Fact]
    public void G1_D4_mes_fechado_avisa_e_mes_corrente_nao()
    {
        var hoje = new DateOnly(2026, 12, 11);
        MetasNaTela.AvisoDeMesFechado(2025, 1, hoje).Should().Contain("retroativo");
        MetasNaTela.AvisoDeMesFechado(2026, 11, hoje).Should().NotBeNull();
        MetasNaTela.AvisoDeMesFechado(2026, 12, hoje).Should().BeNull();
        MetasNaTela.AvisoDeMesFechado(2027, 1, hoje).Should().BeNull();
    }

    [Fact]
    public void D49_substituir_meta_pergunta_com_o_antes_e_o_depois()
    {
        var frase = MetasNaTela.PerguntaDeSubstituicao(IndicadorMeta.Sessoes, 100, 120);
        frase.Should().Contain("100").And.Contain("120").And.Contain("Substituir meta");
        var form = Ler("src", "Clinica.Ui.Blazor", "Formularios", "Gestao", "MetaForm.razor");
        form.Should().Contain("PerguntaDeSubstituicao").And.Contain("_substituir");
    }

    // ================================================================ Acessos

    private static LinhaDeAcesso Linha(int id, bool ativo) => new(
        id, $"Pessoa {id}", $"pessoa{id}", "Recepção", "padrão do perfil", false, "—",
        ativo ? "Ativo" : "Inativo", "—", ativo, false, false);

    [Fact]
    public void G2_D1_lista_abre_so_com_ativos_e_a_caixinha_traz_os_inativos()
    {
        var linhas = new[] { Linha(1, true), Linha(2, false), Linha(3, false) };
        AcessosNaTela.Visiveis(linhas, mostrarInativos: false).Select(l => l.Id).Should().Equal(1);
        AcessosNaTela.Visiveis(linhas, mostrarInativos: true).Should().HaveCount(3);
        AcessosNaTela.RotuloMostrarInativos(linhas).Should().Be("Mostrar inativos (2)");
        AcessosNaTela.RotuloMostrarInativos([Linha(1, true)]).Should().BeNull("sem inativo, a caixinha não aparece");
    }

    [Fact]
    public void G1_A2_login_longo_corta_com_reticencias_e_guarda_o_inteiro_no_title()
    {
        var css = Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "telas", "acessos.css");
        css.Should().MatchRegex(@"\.ac-login\{[^}]*text-overflow:ellipsis[^}]*max-width");
        Ler("src", "Clinica.Ui.Blazor", "Telas", "Gestao", "AcessosDaClinica.razor")
            .Should().Contain("class=\"ac-login\" title=\"@l.Login\"");
    }

    [Fact]
    public async Task G5_D3_ultimo_gestor_continua_protegido_dentro_da_trava()
    {
        var acesso = new AcessoService(_repo);
        var a = await acesso.CriarAsync("Gerente A", "gerente.a", "SenhaFicticia#2026", PerfilAcesso.Gerente);
        var b = await acesso.CriarAsync("Gerente B", "gerente.b", "SenhaFicticia#2026", PerfilAcesso.Gerente);

        // Um sai da gestão: passa (sobra o outro).
        await acesso.AtualizarAsync(a.Id, a.Nome, PerfilAcesso.Recepcao, null, Permissao.Nenhuma, Permissao.Nenhuma, true);
        // O outro, agora o último, é recusado — e nada fica gravado pela metade.
        await FluentActions.Awaiting(() => acesso.AtualizarAsync(b.Id, b.Nome, PerfilAcesso.Recepcao, null,
                Permissao.Nenhuma, Permissao.Nenhuma, true))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*último usuário*");
        await FluentActions.Awaiting(() => acesso.ExcluirAsync(b.Id))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*último usuário*");

        _db.ChangeTracker.Clear();
        (await acesso.ObterAsync(b.Id))!.Pode(Permissao.GerenciarUsuarios).Should().BeTrue();
        (await acesso.ObterAsync(b.Id))!.Ativo.Should().BeTrue();
    }

    [Fact]
    public void G5_D3_atualizar_e_excluir_correm_sob_a_trava_da_gestao()
    {
        var servico = Ler("src", "Clinica.Application", "Servicos", "AcessoService.cs");
        servico.Should().Contain("ExecutarGestaoAtomicaAsync(() => AtualizarNaTravaAsync(");
        servico.Should().Contain("ExecutarGestaoAtomicaAsync(async () => { await ExcluirNaTravaAsync(");
    }

    // ================================================================ A40

    [Fact]
    public void A40_pagina_reserva_o_espaco_da_bola_do_chat_no_fim()
    {
        Ler("src", "Clinica.Ui.Blazor", "Ativos", "css", "telas", "chat-equipe.css")
            .Should().Contain("body:has(.chat-flutuante) .pagina{padding-bottom:");
    }
}
