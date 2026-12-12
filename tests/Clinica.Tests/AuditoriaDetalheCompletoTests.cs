using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Clinica.Tests;

public class AuditoriaDetalheCompletoTests
{
    [Fact]
    public async Task Migracao_preserva_historico_e_recusa_reversao_que_truncaria_detalhes()
    {
        if (!BancoDosTestes.NoPostgres) return; // Executado pelo job PostgreSQL, com migrations reais.
        using var conexao = new SqliteConnection("DataSource=:memory:");
        conexao.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>()
            .UseSqlite(conexao).Options);
        var migrador = db.GetService<IMigrator>();
        const string anterior = "20261001015315_ConclusaoAutomaticaSafeId";
        const string atual = "20261001180000_AuditoriaPreservaDetalheCompleto";

        const string preservado = "Registro anterior preservado.";
        var antigo = await InserirAuditoriaAsync(db, "TesteHistorico", preservado);
        await migrador.MigrateAsync(anterior);
        await migrador.MigrateAsync(atual);
        (await DetalheAsync(db, antigo)).Should().Be(preservado);

        var detalhe = "Contexto da execução · " + new string('á', 1000);
        var novo = await InserirAuditoriaAsync(db, "TesteJustificativa", detalhe);
        var reverter = () => migrador.MigrateAsync(anterior);
        await reverter.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "P0001");
        (await DetalheAsync(db, novo)).Should().Be(detalhe);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(atual);
    }
    [Theory]
    [InlineData("20260928211121_ChecagemNaoExecutavel")]
    [InlineData("20261001015315_ConclusaoAutomaticaSafeId")]
    [InlineData("20261001140452_CertificadosA1Profissionais")]
    [InlineData("20261001180000_AuditoriaPreservaDetalheCompleto")]
    public async Task Pacote_A1_reaplicavel_preserva_pdf_e_amplia_auditoria(string anterior)
    {
        if (!BancoDosTestes.NoPostgres) return; // Exercita o SQL real no banco isolado do job PostgreSQL.
        using var conexao = new SqliteConnection("DataSource=:memory:");
        conexao.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>()
            .UseSqlite(conexao).Options);
        await db.GetService<IMigrator>().MigrateAsync(anterior);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Implantacao", "documento-historico.pdf"));
        var arquivo = new ArquivoAssinado { Conteudo = bytes, NomeArquivo = "ficticio-historico.pdf" };
        db.ArquivosAssinados.Add(arquivo);
        await db.SaveChangesAsync();
        const string preservado = "Registro anterior preservado.";
        var antigo = await InserirAuditoriaAsync(db, "TesteHistorico", preservado);
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Implantacao", "migracao-a1.sql"));
        await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(sql);
        db.ChangeTracker.Clear();
        (await db.ArquivosAssinados.SingleAsync(x => x.Id == arquivo.Id)).Conteudo.Should().Equal(bytes);
        (await DetalheAsync(db, antigo)).Should().Be(preservado);
        (await db.CertificadosA1.CountAsync()).Should().Be(0);
        var detalhe = "Contexto da execução · " + new string('á', 1000);
        var novo = await InserirAuditoriaAsync(db, "TesteJustificativa", detalhe);
        (await DetalheAsync(db, novo)).Should().Be(detalhe);
        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(new[] {
            "20261001140452_CertificadosA1Profissionais", "20261001180000_AuditoriaPreservaDetalheCompleto" });
    }

    // O banco destes testes está numa migration ANTIGA, e a entidade é a de hoje: colunas que a Auditoria ganhou
    // depois (AgendamentoId, homologação R2 R29-A1) não existem nele. Escrever pela entidade mandaria a coluna nova;
    // por isso a linha entra por SQL com as colunas de sempre e a leitura projeta só o Detalhe.
    private static async Task<int> InserirAuditoriaAsync(ClinicaDbContext db, string acao, string detalhe)
    {
        // A hora vem do próprio banco (LOCALTIMESTAMP): parâmetro DateTime em SQL cru o Npgsql manda como timestamptz.
        return (await db.Database.SqlQuery<int>(
            $"INSERT INTO \"Auditoria\" (\"DataHora\", \"Operador\", \"Acao\", \"Detalhe\") VALUES (LOCALTIMESTAMP, {"?"}, {acao}, {detalhe}) RETURNING \"Id\" AS \"Value\"")
            .ToListAsync()).Single();
    }

    private static Task<string?> DetalheAsync(ClinicaDbContext db, int id)
        => db.Auditoria.AsNoTracking().Where(e => e.Id == id).Select(e => e.Detalhe).SingleAsync();
}
