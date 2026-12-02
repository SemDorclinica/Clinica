using Clinica.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A corrida que reprovava as telas Blazor ao acaso, feita de propósito e sem sorte: um contexto
/// LENDO (comando ativo na conexão) enquanto outro nasce sobre a mesma conexão.
/// </summary>
public sealed class ConexaoSqliteDoTesteTests
{
    [Fact]
    public void Contexto_novo_nasce_enquanto_outro_le_a_mesma_conexao()
    {
        if (BancoDosTestes.NoPostgres) return; // no Postgres cada contexto tem banco e conexão próprios
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opcoes = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options;
        using (var db = new ClinicaDbContext(opcoes)) db.Database.EnsureCreated();

        // Comando ATIVO na conexão: um leitor aberto, como a leitura em segundo plano de uma tela.
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 UNION ALL SELECT 2";
        using var leitor = cmd.ExecuteReader();
        Assert.True(leitor.Read());

        // Antes: SqliteException "unable to delete/modify user-function due to active statements".
        using var outro = new ClinicaDbContext(opcoes);
        Assert.Equal(0, outro.Pacientes.Count());
        // As funções do EF continuam valendo (registradas uma vez, pelo primeiro contexto).
        Assert.Equal("1", conn.Escalar("SELECT 'abc' REGEXP 'b'"));
    }

    [Fact]
    public void Sem_a_troca_o_ef_reproduz_o_erro_do_ci()
    {
        if (BancoDosTestes.NoPostgres) return;
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        // O UseSqlite do EF, direto (sem a sobrecarga dos testes): a prova de que a causa é essa.
        var opcoes = SqliteDbContextOptionsBuilderExtensions.UseSqlite(new DbContextOptionsBuilder<ClinicaDbContext>(), conn).Options;
        // O primeiro contexto registra as funções sem problema (não havia nenhuma a substituir).
        using (var db = new ClinicaDbContext(opcoes)) db.Database.EnsureCreated();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 UNION ALL SELECT 2";
        using var leitor = cmd.ExecuteReader();
        Assert.True(leitor.Read());

        // O segundo, com um comando ativo, tenta SUBSTITUIR as funções: é o erro 5 do CI.
        var erro = Assert.Throws<SqliteException>(() => new ClinicaDbContext(opcoes).Pacientes.Count());
        Assert.Equal(5, erro.SqliteErrorCode);
        Assert.Contains("user-function", erro.Message);
    }
}

file static class Comandos
{
    public static string? Escalar(this SqliteConnection conn, string sql)
    {
        using var c = conn.CreateCommand();
        c.CommandText = sql;
        return Convert.ToString(c.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
