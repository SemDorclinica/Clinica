using System.Text.RegularExpressions;
using Clinica.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// As migrations da suíte aplicadas pelo SERVIDOR: o ensaio na homologação (migrar) e, com o MESMO pacote que
/// a homologação aceitou, a produção (pendentes-producao e migrar-producao), antes de trocar o portal e a gestão.
///
/// O que vale para os dois:
/// · COMO QUEM: a conexão entra como postgres e troca para o DONO do histórico de migrations (SET ROLE vale para a
///   sessão, e o EF reusa a conexão aberta). Na produção o dono é o "clinica", sem superusuário: a tabela nova
///   nasce do mesmo dono de sempre, a gestão ganha o acesso pelo ALTER DEFAULT PRIVILEGES dele, e um 42501
///   aparece aqui em vez de derrubar a abertura dos apps (X2-A1).
/// · TUDO OU NADA: as pendentes vão numa transação só. O EF abre uma por migration; com a transação daqui já
///   aberta, ele a usa. Falhou uma, o banco volta ao que era. Migration com suppressTransaction (nenhuma hoje) é
///   recusada pelo EF antes de rodar; o ensaio acusa, porque passa por aqui também.
/// </summary>
static class Migrar
{
    /// <summary>A mesma trava dos apps (ShellBootstrap.ChaveLockMigration): um só migra por vez.</summary>
    private const long ChaveLockMigration = 727411;
    private static readonly TimeSpan PrazoDaTrava = TimeSpan.FromMinutes(2);

    public static async Task Homologacao(string banco)
    {
        await using var db = Contexto(banco);
        await db.Database.OpenConnectionAsync();
        var dono = await DonoDoHistoricoAsync(db);
        // Sem o papel dos apps (banco recém-semeado, tudo do postgres), migra como postgres.
        if (dono is not null && dono != "postgres")
        {
            await AssumirAsync(db, dono);
            Console.WriteLine($"HOMOLOGACAO_MIGRA_COMO; papel={dono}");
        }
        var (aplicadas, ultima) = await AplicarTudoOuNadaAsync(db);
        Console.WriteLine($"HOMOLOGACAO_MIGRADA; aplicadas_agora={aplicadas}; ultima={ultima}");
    }

    /// <summary>Só lê: é o que o clinica-deploy pergunta para saber se precisa do backup.</summary>
    public static async Task PendentesProducao(string banco)
    {
        await using var db = Contexto(banco);
        await AbrirProducaoAsync(db);
        var pendentes = (await db.Database.GetPendingMigrationsAsync()).ToList();
        Console.WriteLine($"PRODUCAO_PENDENTES; total={pendentes.Count}; quais={(pendentes.Count == 0 ? "nenhuma" : string.Join(',', pendentes))}");
    }

    public static async Task Producao(string banco)
    {
        await using var db = Contexto(banco);
        await AbrirProducaoAsync(db);
        // Diferente dos apps, que depois do prazo seguem sem a trava para não deixar a clínica fechada: aqui
        // ninguém está esperando a tela abrir, então sem a trava NÃO migra.
        await TravarAsync(db);
        // Um app aberto com uma transação pendurada não pode deixar a clínica inteira na fila atrás do ALTER TABLE.
        await db.Database.ExecuteSqlRawAsync("SET lock_timeout = '15s'");
        var (aplicadas, ultima) = await AplicarTudoOuNadaAsync(db);
        // A trava é de sessão: fechar a conexão a solta (Pooling=false, a sessão acaba de verdade).
        Console.WriteLine($"PRODUCAO_MIGRADA; aplicadas_agora={aplicadas}; ultima={ultima}");
    }

    private static ClinicaDbContext Contexto(string banco)
    {
        var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseNpgsql(
            new NpgsqlConnectionStringBuilder {Host="/var/run/postgresql",Port=45432,Database=banco,Username="postgres",
                IncludeErrorDetail=false,Pooling=false}.ConnectionString).Options);
        // O padrão de 30 s é para tela; um índice numa tabela grande da produção pode levar mais.
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        return db;
    }

    private static async Task AbrirProducaoAsync(ClinicaDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        var dono = await DonoDoHistoricoAsync(db)
            ?? throw new InvalidOperationException("O banco não tem o histórico de migrations: não é o banco da suíte.");
        // Migrar como superusuário esconderia o 42501 e criaria tabela que os apps e a gestão não alcançam.
        var superusuario = await db.Database.SqlQuery<bool>($"SELECT rolsuper AS \"Value\" FROM pg_roles WHERE rolname={dono}").SingleAsync();
        if (superusuario) throw new InvalidOperationException($"O histórico de migrations é do superusuário {dono}; esperado o papel dos apps.");
        await AssumirAsync(db, dono);
        Console.WriteLine($"PRODUCAO_MIGRA_COMO; papel={dono}");
    }

    private static Task<string?> DonoDoHistoricoAsync(ClinicaDbContext db) => db.Database.SqlQueryRaw<string?>(
        "SELECT pg_get_userbyid(relowner)::text AS \"Value\" FROM pg_class WHERE oid=to_regclass('public.\"__EFMigrationsHistory\"')")
        .FirstOrDefaultAsync();

    private static async Task AssumirAsync(ClinicaDbContext db, string dono)
    {
        if (!Regex.IsMatch(dono, "^[a-z][a-z0-9_-]*$")) throw new InvalidOperationException("Dono inesperado do histórico de migrations.");
        // Nome de papel não aceita parâmetro; o formato acabou de ser conferido.
#pragma warning disable EF1002
        await db.Database.ExecuteSqlRawAsync($"SET ROLE \"{dono}\"");
#pragma warning restore EF1002
    }

    private static async Task TravarAsync(ClinicaDbContext db)
    {
        var limite = DateTime.UtcNow + PrazoDaTrava;
        while (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({ChaveLockMigration}) AS \"Value\"").SingleAsync())
        {
            if (DateTime.UtcNow >= limite)
                throw new TimeoutException($"Um app está com a trava das migrations há mais de {PrazoDaTrava.TotalMinutes:0} minutos.");
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<(int Aplicadas, string Ultima)> AplicarTudoOuNadaAsync(ClinicaDbContext db)
    {
        // Contadas DEPOIS da trava: um app pode ter migrado enquanto se esperava por ela.
        var pendentes = (await db.Database.GetPendingMigrationsAsync()).ToList();
        if (pendentes.Count > 0)
        {
            await using var tudo = await db.Database.BeginTransactionAsync();
            await db.Database.MigrateAsync();
            if ((await db.Database.GetPendingMigrationsAsync()).Any())
                throw new InvalidOperationException("Sobrou migration pendente depois de aplicar.");
            await tudo.CommitAsync();
        }
        return (pendentes.Count, (await db.Database.GetAppliedMigrationsAsync()).LastOrDefault() ?? "nenhuma");
    }
}
