using System.Security.Cryptography;
using System.Text;
using Clinica.Infrastructure.Conexao;
using Npgsql;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A troca do IP da VPS 1 pelo nome do banco (dez/2026). Dados fictícios: senhas, caminhos e
/// nomes de máquina são de exemplo.
/// </summary>
public class EnderecoDoBancoTests : IDisposable
{
    private const string Antiga =
        "Host=177.153.66.251;Port=45432;Database=clinica;Username=clinica;Password=senha-ficticia;" +
        @"SSL Mode=VerifyCA;Root Certificate=C:\ClinicaDB\ca.crt;SSL Certificate=C:\ClinicaDB\recepcao-01.pfx;" +
        "SSL Password=pfx-ficticio;Maximum Pool Size=10";

    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "endereco-banco-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];
    private readonly List<string> _testadas = [];
    private bool _testePassa = true;

    public EnderecoDoBancoTests() => Directory.CreateDirectory(_pasta);

    public void Dispose()
    {
        try { Directory.Delete(_pasta, recursive: true); } catch { /* temporário */ }
    }

    // ---- a regra pura ----

    [Fact]
    public void Ip_antigo_vira_o_nome_e_todo_o_resto_fica_igual()
    {
        var migrada = EnderecoDoBanco.TrocarHost(Antiga);

        Assert.NotNull(migrada);
        var antes = new NpgsqlConnectionStringBuilder(Antiga);
        var depois = new NpgsqlConnectionStringBuilder(migrada);
        Assert.Equal(EnderecoDoBanco.NomeNovo, depois.Host);
        Assert.Equal(45432, depois.Port);
        Assert.Equal("clinica", depois.Database);
        Assert.Equal("clinica", depois.Username);
        Assert.Equal("senha-ficticia", depois.Password);
        Assert.Equal(SslMode.VerifyCA, depois.SslMode);
        Assert.Equal(@"C:\ClinicaDB\ca.crt", depois.RootCertificate);
        Assert.Equal(@"C:\ClinicaDB\recepcao-01.pfx", depois.SslCertificate);
        Assert.Equal("pfx-ficticio", depois.SslPassword);
        Assert.Equal(10, depois.MaxPoolSize);

        // Nenhuma outra chave mudou: comparando tudo, só o Host difere.
        antes.Host = EnderecoDoBanco.NomeNovo;
        Assert.True(antes.EquivalentTo(depois));
    }

    [Fact]
    public void Ja_migrada_nao_tem_o_que_trocar()
    {
        var migrada = EnderecoDoBanco.TrocarHost(Antiga)!;
        Assert.Null(EnderecoDoBanco.TrocarHost(migrada));
    }

    [Theory]
    [InlineData("Host=ep-exemplo.sa-east-1.aws.neon.tech;Database=clinica;Username=u;Password=p;SSL Mode=VerifyFull")]
    [InlineData("Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=p")]
    [InlineData("Host=177.153.66.2510;Database=clinica;Username=u;Password=p")]
    [InlineData("Host=10.177.153.66;Database=clinica;Username=u;Password=p")]
    [InlineData("postgresql://u:p@ep-exemplo.neon.tech/clinica?sslmode=require")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("isto não é uma connection string")]
    [InlineData("Host=177.153.66.251;ChaveQueNaoExiste=1")]
    public void Outro_host_ou_texto_ilegivel_fica_como_esta(string conexao) =>
        Assert.Null(EnderecoDoBanco.TrocarHost(conexao));

    [Fact]
    public void Server_e_porta_no_host_e_varios_hosts_tambem_sao_entendidos()
    {
        var comServer = EnderecoDoBanco.TrocarHost("Server=177.153.66.251;Database=clinica;Username=u;Password=p");
        Assert.Equal(EnderecoDoBanco.NomeNovo, new NpgsqlConnectionStringBuilder(comServer).Host);

        var comPorta = EnderecoDoBanco.TrocarHost("Host=177.153.66.251:45432;Database=clinica;Username=u;Password=p");
        Assert.Equal(EnderecoDoBanco.NomeNovo + ":45432", new NpgsqlConnectionStringBuilder(comPorta).Host);

        var varios = EnderecoDoBanco.TrocarHost("Host=reserva.exemplo,177.153.66.251;Database=clinica;Username=u;Password=p");
        Assert.Equal("reserva.exemplo," + EnderecoDoBanco.NomeNovo, new NpgsqlConnectionStringBuilder(varios).Host);
    }

    [Theory]
    [InlineData("postgresql://clinica:senha%40ficticia@177.153.66.251:45432/clinica?sslmode=verify-ca&sslrootcert=ca.crt",
                "postgresql://clinica:senha%40ficticia@banco.clinicasemdormacae.com.br:45432/clinica?sslmode=verify-ca&sslrootcert=ca.crt")]
    [InlineData("postgres://u:p@177.153.66.251/clinica", "postgres://u:p@banco.clinicasemdormacae.com.br/clinica")]
    [InlineData("POSTGRESQL://177.153.66.251", "POSTGRESQL://banco.clinicasemdormacae.com.br")]
    public void Uri_postgresql_troca_so_o_host_no_texto(string antes, string esperado)
    {
        Assert.Equal(esperado, EnderecoDoBanco.TrocarHost(antes));
        Assert.Null(EnderecoDoBanco.TrocarHost(esperado));
    }

    [Fact]
    public void O_host_do_log_nunca_traz_a_senha()
    {
        Assert.Equal(EnderecoDoBanco.IpAntigo, EnderecoDoBanco.HostPara(Antiga));
        Assert.Equal(EnderecoDoBanco.IpAntigo, EnderecoDoBanco.HostPara("postgresql://u:p@177.153.66.251:45432/clinica"));
        Assert.Equal("?", EnderecoDoBanco.HostPara("lixo sem formato"));
    }

    // ---- o arquivo ----

    [Fact]
    public async Task Arquivo_com_ip_antigo_e_regravado_com_copia_e_log_sem_senha()
    {
        var arquivo = Gravar("conexao.dat", Antiga);
        var original = File.ReadAllBytes(arquivo);

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.Migrada, r.Situacao);
        Assert.Equal(EnderecoDoBanco.NomeNovo, new NpgsqlConnectionStringBuilder(Ler(arquivo)).Host);
        Assert.Single(_testadas);
        Assert.Equal(EnderecoDoBanco.NomeNovo, new NpgsqlConnectionStringBuilder(_testadas[0]).Host);

        // A cópia é o arquivo anterior byte a byte: renomeá-la é voltar atrás.
        Assert.Equal(arquivo + ".antes-endereco-20261214083000", r.Copia);
        Assert.Equal(original, File.ReadAllBytes(r.Copia!));
        Assert.False(File.Exists(arquivo + ".gravando"));

        var log = Assert.Single(_log);
        Assert.Contains(EnderecoDoBanco.IpAntigo, log);
        Assert.Contains(EnderecoDoBanco.NomeNovo, log);
        Assert.Contains(r.Copia!, log);
        Assert.DoesNotContain("senha-ficticia", log);
        Assert.DoesNotContain("pfx-ficticio", log);
    }

    [Fact]
    public async Task Segunda_abertura_nao_mexe_em_nada()
    {
        var arquivo = Gravar("conexao.dat", Antiga);
        await Migracao().MigrarAsync(arquivo, arquivo);
        var depoisDaPrimeira = File.ReadAllBytes(arquivo);
        _log.Clear();
        _testadas.Clear();

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.NadaATrocar, r.Situacao);
        Assert.Equal(depoisDaPrimeira, File.ReadAllBytes(arquivo));
        Assert.Empty(_testadas);
        Assert.Empty(_log);
        Assert.Single(Directory.GetFiles(_pasta, "*.antes-endereco-*"));
    }

    [Fact]
    public async Task Outro_host_nao_e_tocado_nem_testado()
    {
        var arquivo = Gravar("conexao.dat", "Host=ep-exemplo.neon.tech;Database=clinica;Username=u;Password=p");
        var antes = File.ReadAllBytes(arquivo);

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.NadaATrocar, r.Situacao);
        Assert.Equal(antes, File.ReadAllBytes(arquivo));
        Assert.Empty(_testadas);
        Assert.Single(Directory.GetFiles(_pasta));
    }

    [Fact]
    public async Task Uri_postgresql_no_arquivo_tambem_migra()
    {
        var arquivo = Gravar("conexao.dat", "postgresql://u:senha-ficticia@177.153.66.251:45432/clinica?sslmode=verify-ca");

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.Migrada, r.Situacao);
        Assert.Equal("postgresql://u:senha-ficticia@banco.clinicasemdormacae.com.br:45432/clinica?sslmode=verify-ca", Ler(arquivo));
        Assert.DoesNotContain("senha-ficticia", Assert.Single(_log));
    }

    [Fact]
    public async Task Arquivo_corrompido_fica_intocado()
    {
        var arquivo = Path.Combine(_pasta, "conexao.dat");
        File.WriteAllBytes(arquivo, [0x00, 0x13, 0x37, 0xFF]); // não é um DPAPI deste usuário
        var antes = File.ReadAllBytes(arquivo);

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.Ilegivel, r.Situacao);
        Assert.Equal(antes, File.ReadAllBytes(arquivo));
        Assert.Empty(_testadas);
        Assert.Single(Directory.GetFiles(_pasta));
        Assert.Contains("ficou como estava", Assert.Single(_log));
    }

    [Fact]
    public async Task Sem_arquivo_nao_cria_nada()
    {
        var arquivo = Path.Combine(_pasta, "conexao.dat");

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.SemArquivo, r.Situacao);
        Assert.Empty(Directory.GetFiles(_pasta));
    }

    [Fact]
    public async Task Nome_que_nao_conecta_mantem_o_ip_e_tenta_na_proxima()
    {
        var arquivo = Gravar("conexao.dat", Antiga);
        var antes = File.ReadAllBytes(arquivo);
        _testePassa = false;

        var r = await Migracao().MigrarAsync(arquivo, arquivo);

        Assert.Equal(SituacaoDaMigracao.RecusadaNoTeste, r.Situacao);
        Assert.Equal(antes, File.ReadAllBytes(arquivo));
        Assert.Single(Directory.GetFiles(_pasta));
        var log = Assert.Single(_log);
        Assert.Contains("próxima abertura", log);
        Assert.DoesNotContain("senha-ficticia", log);

        // O nome passou a existir: a abertura seguinte migra.
        _testePassa = true;
        Assert.Equal(SituacaoDaMigracao.Migrada, (await Migracao().MigrarAsync(arquivo, arquivo)).Situacao);
    }

    [Fact]
    public async Task Conexao_herdada_do_faturamento_e_gravada_na_suite_sem_tocar_a_dele()
    {
        var faturamento = Gravar(Path.Combine("ClinicaFaturamento", "conexao.dat"), Antiga);
        var antes = File.ReadAllBytes(faturamento);
        var suite = Path.Combine(_pasta, "ClinicaSemDor", "conexao.dat");

        var r = await Migracao().MigrarAsync(faturamento, suite);

        Assert.Equal(SituacaoDaMigracao.Migrada, r.Situacao);
        Assert.Null(r.Copia); // não havia arquivo da suíte; o original é o do faturamento
        Assert.Equal(antes, File.ReadAllBytes(faturamento));
        Assert.Equal(EnderecoDoBanco.NomeNovo, new NpgsqlConnectionStringBuilder(Ler(suite)).Host);
        Assert.Contains("apague", Assert.Single(_log));
    }

    // ---- a variável de ambiente (kit da frota, setx /M) ----

    [Fact]
    public async Task Variavel_com_ip_antigo_troca_so_em_memoria_e_so_se_o_nome_conectar()
    {
        Func<string, Task<(bool Ok, string Mensagem)>> testar = c =>
        {
            _testadas.Add(c);
            return Task.FromResult(_testePassa ? (true, "ok") : (false, "The remote certificate is invalid"));
        };

        var migrada = await MigracaoDoArquivoDeConexao.MigrarNaMemoriaAsync(Antiga, testar, _log.Add);
        Assert.Equal(EnderecoDoBanco.NomeNovo, new NpgsqlConnectionStringBuilder(migrada).Host);
        Assert.Contains("setx", Assert.Single(_log));

        _log.Clear();
        _testePassa = false; // ex.: VerifyFull com o certificado do servidor só com o IP no SAN
        Assert.Null(await MigracaoDoArquivoDeConexao.MigrarNaMemoriaAsync(Antiga, testar, _log.Add));
        Assert.DoesNotContain("senha-ficticia", Assert.Single(_log));

        _testadas.Clear();
        Assert.Null(await MigracaoDoArquivoDeConexao.MigrarNaMemoriaAsync(migrada, testar, _log.Add));
        Assert.Null(await MigracaoDoArquivoDeConexao.MigrarNaMemoriaAsync("Host=localhost;Username=u;Password=p", testar, _log.Add));
        Assert.Empty(_testadas);
    }

    // ---- apoio: um "DPAPI" de mentira, reversível e que recusa o que não reconhece ----

    private static readonly byte[] Marca = "DPAPI-FAKE:"u8.ToArray();

    private static byte[] Proteger(byte[] bytes) => [.. Marca, .. bytes.Select(b => (byte)(b ^ 0x5A))];

    private static byte[] Abrir(byte[] protegido)
    {
        if (protegido.Length < Marca.Length || !protegido.AsSpan(0, Marca.Length).SequenceEqual(Marca))
            throw new CryptographicException("A chave não é válida para uso no estado especificado.");
        return protegido.Skip(Marca.Length).Select(b => (byte)(b ^ 0x5A)).ToArray();
    }

    private MigracaoDoArquivoDeConexao Migracao() => new(
        Abrir,
        Proteger,
        conexao =>
        {
            _testadas.Add(conexao);
            return Task.FromResult(_testePassa ? (true, "Conexão bem-sucedida!") : (false, "No such host is known."));
        },
        _log.Add,
        () => new DateTime(2026, 12, 14, 8, 30, 0));

    private string Gravar(string relativo, string conexao)
    {
        var caminho = Path.Combine(_pasta, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllBytes(caminho, Proteger(Encoding.UTF8.GetBytes(conexao)));
        return caminho;
    }

    private static string Ler(string caminho) => Encoding.UTF8.GetString(Abrir(File.ReadAllBytes(caminho)));
}
