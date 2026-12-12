using System.Text.RegularExpressions;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O MÍNIMO DA GESTÃO WEB (dez/2026, X2-D1). O <c>deploy/gestao/gestao-privilegio-minimo.sql</c> tira o DELETE
/// do papel da gestão em toda tabela e o devolve numa lista. Lista escrita à mão é a que a próxima parcela
/// não alcança: um <c>Remove</c> novo no repositório, numa tabela fora dela, passaria em todos os testes
/// (SQLite não tem privilégio) e daria 42501 na gestão. Aqui a lista é conferida contra o código e o modelo.
/// </summary>
public sealed class GestaoPrivilegioMinimoTests
{
    /// <summary>Os arquivos da Infrastructure que a gestão web alcança e que apagam linhas (o resto do
    /// Tablet/ é do portal e da Assinaturas.Api; o BackupService não é registrado na gestão).</summary>
    private static readonly string[] QueApagam =
    [
        "src/Clinica.Infrastructure/ClinicaRepositorio.cs",
        "src/Clinica.Infrastructure/EntradaNoCrmService.cs",
        "src/Clinica.Infrastructure/Tablet/AdministracaoDoSegundoFator.cs",
    ];

    [Fact]
    public void Toda_tabela_que_o_codigo_da_gestao_apaga_tem_DELETE()
    {
        var tabelaDoDbSet = TabelaPorDbSet();
        var apagadas = new HashSet<string>();
        foreach (var arquivo in QueApagam)
        {
            var codigo = File.ReadAllText(Path.Combine(Raiz(), arquivo));
            foreach (Match m in Regex.Matches(codigo, @"\b_?db\.(\w+)\.(?:Remove|RemoveRange)\(|\b_?db\.(\w+)\.Where\([^;]*?\.ExecuteDelete"))
            {
                var dbSet = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                tabelaDoDbSet.Should().ContainKey(dbSet, $"{dbSet} ({arquivo}) é um DbSet do ClinicaDbContext");
                apagadas.Add(tabelaDoDbSet[dbSet]);
            }
        }
        apagadas.Should().HaveCountGreaterThan(20, "a varredura acha os Remove do repositório");
        ComDelete().Should().Contain(apagadas,
            "tabela apagada pelo código da gestão sem GRANT DELETE no gestao-privilegio-minimo.sql vira 42501 na gestão");
    }

    [Fact]
    public void Toda_tabela_dos_arquivos_existe_no_modelo()
    {
        using var db = Contexto();
        var tabelas = db.Model.GetEntityTypes().Select(e => e.GetTableName()).OfType<string>().ToHashSet();
        var sql = SemComentarios(Ler("deploy/gestao/gestao-privilegio-minimo.sql"));
        var citadas = Regex.Matches(sql, "\"([A-Z]\\w+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        citadas.Should().NotBeEmpty();
        tabelas.Should().Contain(citadas, "nome errado num GRANT/REVOKE para o psql com ON_ERROR_STOP");
    }

    [Fact]
    public void Registro_clinico_continua_sem_DELETE()
    {
        // As raízes clínicas e o que não se apaga (papel-gestao.sql): nenhuma volta pela lista do mínimo.
        var papel = SemComentarios(Ler("deploy/gestao/papel-gestao.sql"));
        var protegidas = Regex.Matches(papel, @"REVOKE DELETE ON ([^;]+?) FROM")
            .SelectMany(m => Regex.Matches(m.Groups[1].Value, "\"(\\w+)\"").Select(x => x.Groups[1].Value)).ToHashSet();
        protegidas.Should().Contain(["Evolucoes", "AnexosPaciente", "CertificadosA1"]);
        ComDelete().Should().NotIntersectWith(protegidas);
    }

    private static HashSet<string> ComDelete()
    {
        var sql = SemComentarios(Ler("deploy/gestao/gestao-privilegio-minimo.sql"));
        var grant = Regex.Match(sql, @"GRANT DELETE ON ([^;]+?) TO ""clinica-gestao""");
        grant.Success.Should().BeTrue();
        return Regex.Matches(grant.Groups[1].Value, "\"(\\w+)\"").Select(m => m.Groups[1].Value).ToHashSet();
    }

    private static Dictionary<string, string> TabelaPorDbSet()
    {
        using var db = Contexto();
        return typeof(ClinicaDbContext).GetProperties()
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .ToDictionary(p => p.Name, p => db.Model.FindEntityType(p.PropertyType.GetGenericArguments()[0])!.GetTableName()!);
    }

    private static ClinicaDbContext Contexto() => new(new DbContextOptionsBuilder<ClinicaDbContext>()
        .UseNpgsql("Host=nao-conecta;Database=x;Username=u;Password=p").Options);

    private static string SemComentarios(string sql) => Regex.Replace(sql, @"--[^\n]*", string.Empty);

    private static string Ler(string relativo) => File.ReadAllText(Path.Combine(Raiz(), relativo));

    private static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Clinica.sln"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Clinica.sln não encontrado.");
    }
}
