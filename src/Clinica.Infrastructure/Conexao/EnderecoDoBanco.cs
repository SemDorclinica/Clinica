using System.Text.RegularExpressions;
using Npgsql;

namespace Clinica.Infrastructure.Conexao;

/// <summary>
/// Troca do endereço do banco (dez/2026): o IP fixo da VPS da Locaweb (que perde pacotes) dá
/// lugar a um NOME, para que a mudança de servidor seja uma troca no DNS, e não uma visita a
/// cada máquina da clínica. Ver <c>docs/endereco-do-banco-por-nome.md</c>.
/// </summary>
/// <remarks>
/// Só o Host muda. Porta, usuário, senha, modo de SSL, certificados e qualquer outra chave
/// ficam como estavam: a regra mora aqui, sem disco e sem DPAPI, para ser testada em Linux.
/// </remarks>
public static partial class EnderecoDoBanco
{
    /// <summary>O IP da VPS 1 (Locaweb), o único endereço que a migração troca.</summary>
    public const string IpAntigo = "177.153.66.251";

    /// <summary>O nome que passa a apontar para o servidor do banco.</summary>
    public const string NomeNovo = "banco.clinicasemdormacae.com.br";

    /// <summary>
    /// Devolve a conexão com o <see cref="IpAntigo"/> trocado pelo <see cref="NomeNovo"/>, ou
    /// <c>null</c> quando não há o que trocar: outro host, conexão já migrada, texto vazio ou
    /// ilegível. Devolver <c>null</c> é o que torna a migração idempotente.
    /// </summary>
    public static string? TrocarHost(string? conexao)
    {
        if (string.IsNullOrWhiteSpace(conexao)) return null;
        var texto = conexao.Trim();

        if (texto.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            texto.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            return TrocarNaUri(texto);

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(texto);
        }
        catch (ArgumentException)
        {
            return null; // não é uma connection string que o Npgsql entende: não se mexe
        }

        if (string.IsNullOrWhiteSpace(builder.Host)) return null;

        // O Npgsql aceita vários hosts ("a,b") e porta junto do host ("a:45432").
        var trocou = false;
        var hosts = builder.Host.Split(',').Select(parte =>
        {
            var item = parte.Trim();
            var doisPontos = item.IndexOf(':');
            var nome = doisPontos < 0 ? item : item[..doisPontos];
            if (nome != IpAntigo) return item;
            trocou = true;
            return NomeNovo + (doisPontos < 0 ? "" : item[doisPontos..]);
        }).ToList();

        if (!trocou) return null;
        builder.Host = string.Join(",", hosts);
        return builder.ConnectionString;
    }

    /// <summary>
    /// O host da conexão, para o LOG. Nunca a conexão inteira: ela leva a senha do banco e a
    /// do certificado. Devolve "?" quando não consegue ler.
    /// </summary>
    public static string HostPara(string? conexao)
    {
        if (string.IsNullOrWhiteSpace(conexao)) return "?";
        var texto = conexao.Trim();
        try
        {
            if (texto.Contains("://", StringComparison.Ordinal))
                return Uri.TryCreate(texto, UriKind.Absolute, out var uri) ? uri.Host : "?";
            return new NpgsqlConnectionStringBuilder(texto).Host ?? "?";
        }
        catch (ArgumentException)
        {
            return "?";
        }
    }

    /// <summary>
    /// Na URI (postgresql://usuario:senha@host:porta/banco?…) troca só o host, no texto: o
    /// <see cref="UriBuilder"/> reescreveria o escape da senha e da consulta.
    /// </summary>
    private static string? TrocarNaUri(string uri)
    {
        var achado = HostDaUri().Match(uri);
        return achado.Success
            ? uri[..achado.Groups["antes"].Length] + NomeNovo + uri[achado.Length..]
            : null;
    }

    // O host vem depois do esquema e do usuário:senha@ opcional, e termina em porta, caminho,
    // consulta ou no fim do texto (o "(?=…)" impede casar 177.153.66.2510).
    [GeneratedRegex(@"^(?<antes>postgres(?:ql)?://(?:[^@/?#]*@)?)177\.153\.66\.251(?=[:/?#]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HostDaUri();
}
