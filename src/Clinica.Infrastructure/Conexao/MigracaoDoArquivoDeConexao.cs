using System.Text;

namespace Clinica.Infrastructure.Conexao;

/// <summary>O que a migração do endereço fez com o arquivo de conexão.</summary>
public enum SituacaoDaMigracao
{
    /// <summary>Não há arquivo: primeiro acesso, nada a migrar.</summary>
    SemArquivo,
    /// <summary>O arquivo não abre (corrompido, de outro usuário do Windows): ficou intocado.</summary>
    Ilegivel,
    /// <summary>Outro host ou já migrado: ficou intocado.</summary>
    NadaATrocar,
    /// <summary>O nome novo não conectou: o arquivo ficou intocado e a próxima abertura tenta de novo.</summary>
    RecusadaNoTeste,
    /// <summary>Conectou pelo nome, mas o disco recusou a gravação: o arquivo antigo continua valendo.</summary>
    FalhaAoGravar,
    /// <summary>Gravado com o nome novo; a cópia do anterior ficou ao lado.</summary>
    Migrada
}

/// <param name="Situacao">O que aconteceu.</param>
/// <param name="Copia">Caminho da cópia do arquivo anterior, quando houve uma.</param>
public sealed record ResultadoDaMigracao(SituacaoDaMigracao Situacao, string? Copia = null);

/// <summary>
/// Aplica <see cref="EnderecoDoBanco.TrocarHost"/> ao arquivo de conexão criptografado dos apps.
/// O DPAPI, o teste de conexão e o log chegam por delegados: o Windows fica no shell, e a regra
/// (o que se grava, quando, com qual cópia) fica aqui, testável em Linux.
/// </summary>
/// <remarks>
/// Antes de gravar, a conexão nova é TESTADA: se o nome ainda não existe no DNS, ou se o
/// certificado do servidor não traz o nome (com <c>SSL Mode=VerifyFull</c>), gravar levaria a
/// clínica a uma tela de erro na abertura seguinte. Testando, o pior caso é continuar no IP e
/// tentar de novo na próxima abertura.
/// </remarks>
public sealed class MigracaoDoArquivoDeConexao
{
    /// <summary>Sufixo da cópia do arquivo anterior. Voltar atrás é renomeá-la para <c>conexao.dat</c>.</summary>
    public const string SufixoDaCopia = ".antes-endereco-";

    private readonly Func<byte[], byte[]> _abrir;
    private readonly Func<byte[], byte[]> _proteger;
    private readonly Func<string, Task<(bool Ok, string Mensagem)>> _testar;
    private readonly Action<string> _anotar;
    private readonly Func<DateTime> _agora;

    /// <param name="abrir">Descriptografa o conteúdo do arquivo (DPAPI no Windows).</param>
    /// <param name="proteger">Criptografa o conteúdo a gravar (DPAPI no Windows).</param>
    /// <param name="testar">Abre uma conexão de verdade com a string migrada.</param>
    /// <param name="anotar">Linha de log. Nunca recebe a connection string, só hosts e caminhos.</param>
    /// <param name="agora">Relógio, para o nome da cópia.</param>
    public MigracaoDoArquivoDeConexao(
        Func<byte[], byte[]> abrir,
        Func<byte[], byte[]> proteger,
        Func<string, Task<(bool Ok, string Mensagem)>> testar,
        Action<string> anotar,
        Func<DateTime> agora)
    {
        _abrir = abrir;
        _proteger = proteger;
        _testar = testar;
        _anotar = anotar;
        _agora = agora;
    }

    /// <summary>
    /// A mesma troca para a conexão que vem da VARIÁVEL DE AMBIENTE (o kit da frota,
    /// <c>tools/vps/montar-kit.sh</c>, grava com <c>setx /M</c>, e ela vence o arquivo). Sem
    /// administrador não se regrava a variável da máquina: a troca vale SÓ nesta execução, e o
    /// log diz como fixá-la. Devolve a conexão a usar, ou <c>null</c> para seguir com a de antes.
    /// </summary>
    public static async Task<string?> MigrarNaMemoriaAsync(
        string? conexao, Func<string, Task<(bool Ok, string Mensagem)>> testar, Action<string> anotar)
    {
        var migrada = EnderecoDoBanco.TrocarHost(conexao);
        if (migrada is null) return null;

        var (ok, mensagem) = await testar(migrada).ConfigureAwait(false);
        if (!ok)
        {
            anotar($"Variável de ambiente: o nome {EnderecoDoBanco.NomeNovo} não conectou; segue em " +
                   $"{EnderecoDoBanco.IpAntigo}. Motivo: {mensagem}");
            return null;
        }

        anotar($"Variável de ambiente: {EnderecoDoBanco.IpAntigo} → {EnderecoDoBanco.NomeNovo} só nesta " +
               "execução; para fixar, rode de novo o setx /M do kit com o nome no Host.");
        return migrada;
    }

    /// <summary>
    /// Lê <paramref name="origem"/> e, se ela usa o IP antigo e o nome novo conecta, grava a
    /// conexão migrada em <paramref name="destino"/>, guardando antes uma cópia do destino que
    /// existia. Origem e destino são o mesmo arquivo, salvo quando a conexão vem herdada do
    /// faturamento (que não é nosso para regravar).
    /// </summary>
    public async Task<ResultadoDaMigracao> MigrarAsync(string origem, string destino)
    {
        if (!File.Exists(origem)) return new(SituacaoDaMigracao.SemArquivo);

        string conexao;
        try
        {
            conexao = Encoding.UTF8.GetString(_abrir(File.ReadAllBytes(origem)));
        }
        catch (Exception ex)
        {
            _anotar($"O arquivo {origem} não pôde ser lido ({ex.GetType().Name}); ficou como estava.");
            return new(SituacaoDaMigracao.Ilegivel);
        }

        var migrada = EnderecoDoBanco.TrocarHost(conexao);
        if (migrada is null) return new(SituacaoDaMigracao.NadaATrocar);

        var (ok, mensagem) = await _testar(migrada).ConfigureAwait(false);
        if (!ok)
        {
            _anotar($"O nome {EnderecoDoBanco.NomeNovo} não conectou; a conexão continua em " +
                    $"{EnderecoDoBanco.IpAntigo} e a próxima abertura tenta de novo. Motivo: {mensagem}");
            return new(SituacaoDaMigracao.RecusadaNoTeste);
        }

        string? copia = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destino))!);
            if (File.Exists(destino))
            {
                copia = destino + SufixoDaCopia + _agora().ToString("yyyyMMddHHmmss");
                File.Copy(destino, copia, overwrite: false);
            }

            // Grava ao lado e troca de uma vez: um corte de luz no meio não deixa arquivo pela metade.
            var temporario = destino + ".gravando";
            File.WriteAllBytes(temporario, _proteger(Encoding.UTF8.GetBytes(migrada)));
            File.Move(temporario, destino, overwrite: true);
        }
        catch (Exception ex)
        {
            _anotar($"O nome {EnderecoDoBanco.NomeNovo} conectou, mas {destino} não pôde ser gravado " +
                    $"({ex.GetType().Name}: {ex.Message}); a conexão antiga continua valendo.");
            return new(SituacaoDaMigracao.FalhaAoGravar, copia);
        }

        var voltar = copia is not null
            ? $"Cópia do anterior: {copia} (para voltar, renomeie-a para {Path.GetFileName(destino)})."
            : $"O original continua em {origem} (para voltar, apague {destino}).";
        _anotar($"Endereço do banco trocado: {EnderecoDoBanco.IpAntigo} → {EnderecoDoBanco.NomeNovo} " +
                $"em {destino}; porta, usuário, senha e certificados preservados. {voltar}");
        return new(SituacaoDaMigracao.Migrada, copia);
    }
}
