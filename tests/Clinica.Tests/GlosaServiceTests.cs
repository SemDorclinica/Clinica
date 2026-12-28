using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

public class GlosaServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public GlosaServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    private async Task<CodigoFaturamento> CriarCodigoBaixadoAsync()
    {
        var p = new Paciente { Nome = "P", Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var atendimentos = new AtendimentoService(_repo);
        var r = await atendimentos.LancarAsync(p.Id, new DateOnly(2026, 7, 10), ModalidadeAtendimento.AcupunturaComEletro);
        var codigo = r.Atendimento.Codigos.First();
        await new FaturamentoService(_repo).DarBaixaAsync(codigo.Id, new DateOnly(2026, 7, 11), "9001", "sec", null);
        return codigo;
    }

    [Fact]
    public async Task FluxoGlosa_Registrar_Reapresentar_Recuperar()
    {
        var codigo = await CriarCodigoBaixadoAsync();
        var glosas = new GlosaService(_repo);

        await glosas.RegistrarAsync(codigo.Id, new DateOnly(2026, 7, 20), "código inconsistente");
        (await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == codigo.Id)).Glosa.Should().Be(StatusGlosa.Glosada);

        (await glosas.ListarAsync(somenteEmAberto: true)).Should().ContainSingle(c => c.Id == codigo.Id);

        await glosas.ReapresentarAsync(codigo.Id, new DateOnly(2026, 7, 22));
        (await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == codigo.Id)).Glosa.Should().Be(StatusGlosa.Reapresentada);

        await glosas.MarcarRecuperadaAsync(codigo.Id);
        (await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == codigo.Id)).Glosa.Should().Be(StatusGlosa.Recuperada);

        // Recuperada não aparece mais entre as glosas em aberto.
        (await glosas.ListarAsync(somenteEmAberto: true)).Should().NotContain(c => c.Id == codigo.Id);
    }

    [Fact]
    public async Task D75_glosa_sobre_glosa_em_aberto_so_troca_com_confirmacao_e_sem_ela_nada_muda()
    {
        var codigo = await CriarCodigoBaixadoAsync();
        var glosas = new GlosaService(_repo);
        await glosas.RegistrarAsync(codigo.Id, new DateOnly(2026, 7, 20), null, "1810");

        // F1.5: o formulário mostra a glosa em aberto antes de trocar.
        var frase = await glosas.GlosaEmAbertoAsync(codigo.Id);
        frase.Should().Contain("1810").And.Contain("20/07/2026");

        // Sem confirmar, a 1810 continua, com a data e o prazo dela.
        await FluentActions.Awaiting(() => glosas.RegistrarAsync(codigo.Id, new DateOnly(2026, 7, 25), null, "2001")).Should()
            .ThrowAsync<InvalidOperationException>().WithMessage("*1810*confirme a troca*");
        _db.ChangeTracker.Clear();
        var depoisDaRecusa = await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == codigo.Id);
        depoisDaRecusa.MotivoGlosaCodigo.Should().Be("1810");
        depoisDaRecusa.DataGlosa.Should().Be(new DateOnly(2026, 7, 20));

        // Com a confirmação, troca, e a trilha guarda a anterior.
        await glosas.RegistrarAsync(codigo.Id, new DateOnly(2026, 7, 25), null, "2001", "gerente", trocarAGlosaEmAberto: true);
        _db.ChangeTracker.Clear();
        (await _db.Codigos.AsNoTracking().FirstAsync(c => c.Id == codigo.Id)).MotivoGlosaCodigo.Should().Be("2001");
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "Glosa").OrderBy(e => e.Id).ToListAsync())
            .Last().Detalhe.Should().Contain("trocou a glosa anterior (motivo 1810, de 20/07/2026)");
    }

    [Fact]
    public async Task NaoPodeGlosarGuiaNaoFaturada()
    {
        var p = new Paciente { Nome = "P", Convenio = Convenio.Amil, Sexo = Sexo.Masculino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        var r = await new AtendimentoService(_repo).LancarAsync(p.Id, new DateOnly(2026, 7, 10), ModalidadeAtendimento.AcupunturaSimples);
        var codigo = r.Atendimento.Codigos.First(); // não baixado

        var acao = () => new GlosaService(_repo).RegistrarAsync(codigo.Id, new DateOnly(2026, 7, 20), "x");
        await acao.Should().ThrowAsync<InvalidOperationException>();
    }

    // Homologação 11/12/2026 — B3 (glosa em 2030), B10 (data apagada = 01/01/0001) e A4 (9999 sem complemento).
    [Theory]
    [InlineData(1, 1, 1, "Informe a data da glosa.")]
    [InlineData(2030, 5, 5, "*não pode ser no futuro*")]
    [InlineData(2026, 7, 1, "*é antes da baixa (11/07/2026)*")]
    public async Task Data_da_glosa_vazia_futura_ou_antes_da_baixa_e_recusada(int ano, int mes, int dia, string mensagem)
    {
        var codigo = await CriarCodigoBaixadoAsync();

        var acao = () => new GlosaService(_repo).RegistrarAsync(codigo.Id, new DateOnly(ano, mes, dia), "x", "2006");

        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage(mensagem);
        (await _repo.ObterCodigoAsync(codigo.Id))!.Glosa.Should().Be(StatusGlosa.SemGlosa);
    }

    [Fact]
    public async Task Motivo_9999_exige_o_complemento()
    {
        var codigo = await CriarCodigoBaixadoAsync();

        var acao = () => new GlosaService(_repo).RegistrarAsync(codigo.Id, new DateOnly(2026, 7, 20), "  ", "9999");

        await acao.Should().ThrowAsync<InvalidOperationException>().WithMessage("*9999*complemento*");
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
