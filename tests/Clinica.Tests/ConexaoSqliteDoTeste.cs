using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

#pragma warning disable EF1001 // API interna do provedor SQLite: só nos testes, travada na versão do pacote.
using Microsoft.EntityFrameworkCore.Sqlite.Storage.Internal;

namespace Clinica.Tests;

/// <summary>
/// A CONEXÃO DO EF SOBRE A <see cref="SqliteConnection"/> COMPARTILHADA DO TESTE (dez/2026) — o fim do
/// "SQLite Error 5: 'unable to delete/modify user-function due to active statements'" (e do
/// "database is locked", o mesmo erro 5 com outra frase) que reprovava ao acaso
/// <c>BaixaQueEnviaBlazorTests</c> e <c>TelasBlazorAbremTests/AcessosDaClinica</c>.
///
/// <para><b>A causa.</b> Todo <c>DbContext</c> do teste usa a MESMA conexão em memória
/// (<c>UseSqlite(conn)</c>). O <c>SqliteRelationalConnection</c> do EF, no CONSTRUTOR, registra de
/// novo as funções dele (<c>regexp</c>, <c>ef_add</c>, <c>ef_mod</c>…) com <c>CreateFunction</c> nessa
/// conexão — e o SQLite recusa mexer em função enquanto há um comando ativo nela. Nas telas Blazor
/// isso acontece sempre que um contexto nasce (o do teste conferindo o banco, ou o de uma leitura em
/// segundo plano da tela) enquanto outro contexto ainda lê: quem ganha a corrida decide se o teste
/// passa. Por isso falhava no CI (máquina mais lenta, fatias em paralelo) e passava local.</para>
///
/// <para><b>O conserto.</b> As funções ficam registradas na conexão até ela fechar: basta registrá-las
/// UMA vez por conexão. Esta classe é a do EF menos o re-registro: na primeira vez que vê uma conexão
/// ela cria um <see cref="SqliteRelationalConnection"/> de verdade (que registra as funções, ainda sem
/// comando nenhum ativo — é o contexto que monta o banco); nas seguintes, não toca na conexão.
/// Nada do app muda: em produção cada contexto tem a sua conexão do Postgres.</para>
/// </summary>
internal sealed class ConexaoSqliteDoTeste : RelationalConnection, ISqliteRelationalConnection
{
    private static readonly ConditionalWeakTable<DbConnection, object> Registradas = new();

    /// <summary>Troca, nas opções do contexto, a conexão do provedor SQLite por esta.</summary>
    public static TBuilder Usar<TBuilder>(TBuilder builder) where TBuilder : DbContextOptionsBuilder
    {
        builder.ReplaceService<ISqliteRelationalConnection, ConexaoSqliteDoTeste>();
        return builder;
    }

    public ConexaoSqliteDoTeste(RelationalConnectionDependencies dependencies, IRawSqlCommandBuilder rawSqlCommandBuilder,
        IDiagnosticsLogger<DbLoggerCategory.Infrastructure> logger) : base(dependencies)
    {
        var conexao = RelationalOptionsExtension.Extract(dependencies.ContextOptions).Connection
            ?? throw new InvalidOperationException("Os testes passam a SqliteConnection ao UseSqlite.");
        lock (Registradas)
        {
            if (Registradas.TryGetValue(conexao, out _)) return;
            // O construtor do EF registra as funções nesta conexão (e só isso: ela não é dele, não a fecha).
            using (new SqliteRelationalConnection(dependencies, rawSqlCommandBuilder, logger)) { }
            Registradas.Add(conexao, new object());
        }
    }

    /// <summary>Nunca chamado: a conexão vem pronta do teste.</summary>
    protected override DbConnection CreateDbConnection()
        => throw new InvalidOperationException("Os testes passam a SqliteConnection ao UseSqlite.");

    public ISqliteRelationalConnection CreateReadOnlyConnection()
        => throw new NotSupportedException("O banco em memória do teste não tem conexão só de leitura.");
}
