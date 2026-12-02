using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Clinica.Domain.Entities;

namespace Clinica.Application.Grd;

/// <summary>Texto das páginas de um PDF (a implementação mora na Infrastructure, com o PdfPig).</summary>
public interface IExtratorTextoPdf
{
    IReadOnlyList<string> Paginas(byte[] pdf);
}

/// <summary>
/// Um formato de GRD que o sistema sabe ler. É o PONTO DE EXTENSÃO do "Conferir GRD": Unimed e
/// Petrobras entram como mais um leitor em <see cref="LeitoresDeGrd.Todos"/>, sem mexer na
/// conciliação, que só enxerga a <see cref="GrdImportada"/> já normalizada.
/// </summary>
public interface ILeitorGrd
{
    /// <summary>Gravado na GRD ("AmilCsv", "SulAmericaPdf").</summary>
    string Formato { get; }

    /// <summary>Para a tela: "Amil (CSV)".</summary>
    string Descricao { get; }

    /// <summary>Pedaço do nome do convênio no cadastro, sem acento e em maiúsculas, para pré-escolher o convênio.</summary>
    string ConvenioSugerido { get; }

    bool Reconhece(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf);

    /// <summary>Lê as guias. Recusa (InvalidOperationException, com frase para a tela) o que não entende.</summary>
    GrdImportada Ler(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf);
}

public static class LeitoresDeGrd
{
    public static readonly IReadOnlyList<ILeitorGrd> Todos = [new LeitorGrdAmilCsv(), new LeitorGrdSulAmericaPdf()];

    public const string NaoReconhecido =
        "Este arquivo não é uma GRD que o sistema sabe ler. Hoje: Amil (o CSV do portal) e SulAmérica (o PDF \"Protocolo de Remessa de Contas\").";

    /// <summary>Acha o leitor e lê; carimba nome e hash do arquivo.</summary>
    public static (ILeitorGrd Leitor, GrdImportada Grd) Ler(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf)
    {
        if (conteudo.Length == 0) throw new InvalidOperationException("O arquivo está vazio.");
        var leitor = Todos.FirstOrDefault(l => SemFalhar(() => l.Reconhece(nomeArquivo, conteudo, pdf)))
            ?? throw new InvalidOperationException(NaoReconhecido);
        var grd = leitor.Ler(nomeArquivo, conteudo, pdf);
        if (grd.Guias.Count == 0) throw new InvalidOperationException("A GRD foi reconhecida, mas nenhuma guia pôde ser lida dela.");
        grd.Formato = leitor.Formato;
        grd.NomeArquivo = Cortar(Path.GetFileName(nomeArquivo), GrdImportada.ArquivoMaximo)!;
        grd.HashArquivo = Convert.ToHexString(SHA256.HashData(conteudo)).ToLowerInvariant();
        if (grd.ValorTotal == 0) grd.ValorTotal = grd.Guias.Sum(g => g.Valor);
        return (leitor, grd);
    }

    private static bool SemFalhar(Func<bool> f)
    {
        try { return f(); } catch { return false; }
    }

    internal static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"R$ 1.462,56", "51,00", "R$ 51,00" (com espaço inseparável) → decimal.</summary>
    internal static decimal Dinheiro(string? texto)
    {
        var limpo = Regex.Replace(texto ?? "", @"[^\d,\.]", "");
        return decimal.TryParse(limpo, NumberStyles.Number, PtBr, out var v) ? v : 0m;
    }

    internal static DateOnly Data(string texto)
        => DateOnly.TryParseExact(texto.Trim(), "dd/MM/yyyy", PtBr, DateTimeStyles.None, out var d)
            ? d : throw new InvalidOperationException($"Data inválida na GRD: \"{texto.Trim()}\".");

    internal static string? Cortar(string? texto, int maximo)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Trim();
        return t.Length <= maximo ? t : t[..maximo];
    }

    /// <summary>Maiúsculas sem acento: para comparar nome, cabeçalho e convênio.</summary>
    public static string Normalizar(string? texto)
    {
        var d = (texto ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    /// <summary>UTF-8 quando é UTF-8 válido (com ou sem BOM); senão Latin-1, que é como o portal da Amil exporta.</summary>
    internal static string Texto(byte[] conteudo)
    {
        try { return new UTF8Encoding(false, true).GetString(conteudo).TrimStart('﻿'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(conteudo); }
    }
}

/// <summary>
/// Amil: CSV do portal, separado por ";", em Latin-1, com as colunas Número da guia; Número da
/// carteirinha; Nome do beneficiário; Data de atendimento; Senha; Tipo; Qtd itens; Valor informado
/// da guia. O tipo sai do valor (R$ 100 consulta, R$ 51 tratamento) ou, fora da tabela, da senha. Não traz lote.
/// </summary>
public sealed class LeitorGrdAmilCsv : ILeitorGrd
{
    public string Formato => "AmilCsv";
    public string Descricao => "Amil (CSV)";
    public string ConvenioSugerido => "AMIL";

    public bool Reconhece(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf)
    {
        if (conteudo.Length > 4 && conteudo[0] == '%' && conteudo[1] == 'P') return false;
        var cabecalho = LeitoresDeGrd.Normalizar(LeitoresDeGrd.Texto(conteudo).Split('\n')[0]);
        return cabecalho.Contains("NUMERO DA GUIA") && cabecalho.Contains("SENHA") && cabecalho.Contains(';');
    }

    public GrdImportada Ler(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf)
    {
        var linhas = LeitoresDeGrd.Texto(conteudo).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var colunas = linhas[0].Split(';').Select(LeitoresDeGrd.Normalizar).Select(c => c.Trim()).ToList();
        int Coluna(string inicio) => colunas.FindIndex(c => c.StartsWith(inicio, StringComparison.Ordinal)) is var i and >= 0
            ? i : throw new InvalidOperationException($"O CSV da Amil não tem a coluna \"{inicio.ToLowerInvariant()}\".");
        var (guia, carteira, nome, data, senha, valor) = (Coluna("NUMERO DA GUIA"), Coluna("NUMERO DA CARTEIRINHA"),
            Coluna("NOME DO BENEFICIARIO"), Coluna("DATA DE ATENDIMENTO"), Coluna("SENHA"), Coluna("VALOR"));

        var grd = new GrdImportada();
        foreach (var linha in linhas.Skip(1))
        {
            var c = linha.Split(';');
            // A última linha do portal é "Total;;;;;;;R$ 355,00": é o total declarado, não uma guia.
            if (LeitoresDeGrd.Normalizar(c[0]).Trim().StartsWith("TOTAL", StringComparison.Ordinal))
            {
                grd.ValorTotal = LeitoresDeGrd.Dinheiro(c[^1]);
                continue;
            }
            if (c.Length <= new[] { guia, carteira, nome, data, senha, valor }.Max() || string.IsNullOrWhiteSpace(c[guia]) || string.IsNullOrWhiteSpace(c[data])) continue;
            var s = c[senha].Trim();
            var v = LeitoresDeGrd.Dinheiro(c[valor]);
            grd.Guias.Add(new GuiaDaGrd
            {
                NumeroGuia = LeitoresDeGrd.Cortar(c[guia], GuiaDaGrd.NumeroMaximo)!,
                Carteirinha = LeitoresDeGrd.Cortar(c[carteira], GuiaDaGrd.NumeroMaximo),
                NomeBeneficiario = LeitoresDeGrd.Cortar(c[nome], GuiaDaGrd.NomeMaximo) ?? "",
                DataAtendimento = LeitoresDeGrd.Data(c[data]),
                Senha = LeitoresDeGrd.Cortar(s, GuiaDaGrd.NumeroMaximo),
                Tipo = Tipo(s, v),
                Valor = v
            });
        }
        return grd;
    }

    /// <summary>Valor da consulta e da sessão de tratamento na tabela da Amil (dez/2026).</summary>
    public const decimal ValorConsulta = 100m, ValorTratamento = 51m;

    /// <summary>
    /// O tipo pelo VALOR quando ele é um dos dois da tabela; senão pela senha (CO… consulta, TR… tratamento).
    /// O valor vence porque a Amil já mandou senha CO… numa sessão de acupuntura (R$ 51): nas GRDs de
    /// set–out/2026, 2 das 75 senhas CO… vieram com o valor do tratamento — a lógica da direção já usava o valor.
    /// </summary>
    public static TipoGuiaGrd Tipo(string? senha, decimal valor) => valor switch
    {
        ValorConsulta => TipoGuiaGrd.Consulta,
        ValorTratamento => TipoGuiaGrd.Tratamento,
        _ => (senha ?? "").StartsWith("CO", StringComparison.OrdinalIgnoreCase) ? TipoGuiaGrd.Consulta : TipoGuiaGrd.Tratamento
    };
}

/// <summary>
/// SulAmérica: o PDF "Protocolo de Remessa de Contas". A primeira página é o protocolo (lote,
/// fechamento, quantidade, tipo e total); cada guia vem em uma ou mais páginas "Página X de N",
/// todas com o "Nº Guia no Prestador". Tipo de GRD 1 = consulta (sem senha: a baixa usa o nº da
/// guia), 2 = SP/SADT (a senha de 10 dígitos, e a data é a da execução do procedimento).
/// O texto vem como "rótulo" numa linha e o valor na seguinte.
/// </summary>
public sealed class LeitorGrdSulAmericaPdf : ILeitorGrd
{
    public string Formato => "SulAmericaPdf";
    public string Descricao => "SulAmérica (PDF)";
    public string ConvenioSugerido => "SUL";

    public bool Reconhece(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf)
        => conteudo.Length > 4 && conteudo[0] == '%' && conteudo[1] == 'P'
           && pdf.Paginas(conteudo) is { Count: > 0 } p && p[0].Contains("Protocolo de Remessa de Contas");

    public GrdImportada Ler(string nomeArquivo, byte[] conteudo, IExtratorTextoPdf pdf) => Ler(pdf.Paginas(conteudo));

    /// <summary>A leitura a partir do TEXTO das páginas (é o que os testes exercitam).</summary>
    public static GrdImportada Ler(IReadOnlyList<string> paginas)
    {
        if (paginas.Count == 0 || !paginas[0].Contains("Protocolo de Remessa de Contas"))
            throw new InvalidOperationException(LeitoresDeGrd.NaoReconhecido);
        var protocolo = paginas[0];
        string? Campo(string texto, string padrao) => Regex.Match(texto, padrao) is { Success: true } m ? m.Groups[1].Value.Trim() : null;

        var grd = new GrdImportada
        {
            Lote = LeitoresDeGrd.Cortar(Campo(protocolo, @"Lote/GRD:\s*(\d+)"), GrdImportada.LoteMaximo),
            DataFechamento = Campo(protocolo, @"Data Fechamento:\s*([\d/]{10})") is { } f ? LeitoresDeGrd.Data(f) : null,
            ValorTotal = LeitoresDeGrd.Dinheiro(Campo(protocolo, @"Valor Total:\s*(R\$\s*[\d\.,]+)"))
        };

        // As páginas de cada guia, juntas (a consulta ocupa duas: a segunda só com as assinaturas).
        var porGuia = new List<(string Numero, StringBuilder Texto)>();
        foreach (var pagina in paginas.Skip(1))
        {
            var numero = Campo(pagina, @"N[º°o]\s*Guia no Prestador\s*(\d+)");
            if (numero is null) continue;
            var atual = porGuia.FirstOrDefault(g => g.Numero == numero);
            if (atual.Texto is null) porGuia.Add(atual = (numero, new StringBuilder()));
            atual.Texto.Append('\n').Append(pagina.Replace("\r", ""));
        }

        foreach (var (numero, sb) in porGuia)
        {
            var t = sb.ToString();
            var consulta = t.Contains("18 - Data do Atendimento");
            var data = consulta
                ? Campo(t, @"18 - Data do Atendimento\s*\n\s*([\d/]{10})")
                : Campo(t, @"\n[ \t]*\d+[ \t]+(\d\d/\d\d/\d{4})[ \t]");
            if (data is null) throw new InvalidOperationException($"A guia {numero} da GRD não traz a data do atendimento.");
            var valor = consulta
                ? Campo(t, @"22 - Valor do Procedimento\s*\n\s*(R\$\s*[\d\.,]+)")
                : Campo(t, @"65 - Total Geral \(R\$\)\s*\n\s*([\d\.,]+)");
            grd.Guias.Add(new GuiaDaGrd
            {
                NumeroGuia = numero,
                Senha = consulta ? null : LeitoresDeGrd.Cortar(Campo(t, @"\n\s*5 - Senha\s*\n\s*(\S+)"), GuiaDaGrd.NumeroMaximo),
                GuiaPrincipal = consulta ? null : LeitoresDeGrd.Cortar(Campo(t, @"3 - Número da Guia Principal\s*\n\s*(\S+)"), GuiaDaGrd.NumeroMaximo),
                Carteirinha = LeitoresDeGrd.Cortar(Campo(t, @"Número da Carteira\s*\n\s*(\d+)"), GuiaDaGrd.NumeroMaximo),
                NomeBeneficiario = LeitoresDeGrd.Cortar(Campo(t, @"\n\s*(?:7|10) - Nome\s*\n(.+)"), GuiaDaGrd.NomeMaximo) ?? "",
                DataAtendimento = LeitoresDeGrd.Data(data),
                Tipo = consulta ? TipoGuiaGrd.Consulta : TipoGuiaGrd.Tratamento,
                Valor = LeitoresDeGrd.Dinheiro(valor),
                Observacoes = Observacoes(t)
            });
        }
        return grd;
    }

    private static string? Observacoes(string t)
    {
        var m = Regex.Match(t, @"(?:23|58) - Observação / Justificativa\s*\n(.*?)(?=\n\s*(?:24|59) - |\nPágina|\z)", RegexOptions.Singleline);
        if (!m.Success) return null;
        var linhas = m.Groups[1].Value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();
        return LeitoresDeGrd.Cortar(string.Join("\n", linhas), GuiaDaGrd.ObservacaoMaximo);
    }
}
