using System.Reflection;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Acesso à identidade visual da Clínica SemDor embarcada no assembly (Recursos/Marca),
/// para desenhar a logo no cabeçalho dos PDFs. Carrega uma única vez e nunca lança —
/// se o recurso não existir, retorna null e o documento é gerado sem a logo.
/// </summary>
public static class MarcaSemDor
{
    // Cores OFICIAIS da marca, medidas em Recursos/Marca/simbolo-cor.png: o azul forte do
    // símbolo e os acentos claros da "gota". Regra do dono: nada de azul-marinho, nem faixa ou
    // fundo azul no papel — o azul forte entra só em texto, fio e no próprio logo.
    public const string Navy = "#153194";
    public const string Azul = Navy;
    public const string AzulMedio = "#5E87D9";
    public const string AzulClaro = "#B0D3F3";

    private static readonly Lazy<byte[]?> _logo = new(() => Carregar("logo-cor.png"));
    private static readonly Lazy<byte[]?> _simbolo = new(() => Carregar("simbolo-cor.png"));

    /// <summary>Logo horizontal (símbolo + "Clínica SemDor"), ou null se o recurso faltar.</summary>
    public static byte[]? Logo => _logo.Value;

    /// <summary>Somente o símbolo, ou null se o recurso faltar.</summary>
    public static byte[]? Simbolo => _simbolo.Value;

    private static readonly Lazy<byte[]?> _logoMaterYang = new(() => Carregar("logo-mater-yang.png"));

    /// <summary>
    /// A logo da Mater Yang (dez/2026), o setor de gestante, acupuntura e fertilidade: a versão
    /// FORTE pedida pelo dono (contorno engrossado, rosa #CE2C74 e verde-água #0C707A, fundo
    /// transparente, 1111×900) — a recortada do original, de traço fino e cor clara, "nem
    /// aparecia" no papel. Null se o recurso faltar.
    /// </summary>
    public static byte[]? LogoMaterYang => _logoMaterYang.Value;

    // ---- Onde a logo entra no cabeçalho dos documentos clínicos (A4, em pontos) ----
    //
    // O papel da Mater Yang é IDÊNTICO ao da SemDor e só a logo muda (decisão do dono, dez/2026,
    // com a referência em Shared/Clinica/mater-yang/mockup-final). A da SemDor ocupa a faixa de
    // 130 de largura no topo do cabeçalho (x 42,5–172,5, y 42,5–82,9). A da Mater Yang, quase
    // redonda e de traço mais fino, precisa de altura para ser lida: 72 de altura, com a BASE em
    // y 88 e o topo subindo para a margem de cima (y 16). A FAIXA reservada no cabeçalho é a
    // mesma da SemDor, então nenhum outro elemento do papel se mexe.

    /// <summary>A largura da logo da SemDor no cabeçalho.</summary>
    public const float LarguraSemDor = 130;

    /// <summary>A altura da logo da Mater Yang no cabeçalho.</summary>
    public const float AlturaMaterYang = 72;

    /// <summary>Quanto a logo da Mater Yang sobe da faixa reservada (a margem de cima é 42,5; o topo dela fica em 16).</summary>
    public const float SubidaMaterYang = 26.5f;

    /// <summary>
    /// A altura da faixa da logo no cabeçalho — a da logo da SemDor em 130 de largura (≈40,4),
    /// lida do PNG embutido. É a MESMA nas duas marcas.
    /// </summary>
    public static float AlturaDaFaixa
        => Logo is { } png && TamanhoPng(png) is { L: > 0 } t ? LarguraSemDor * t.A / t.L : 40.39f;

    /// <summary>A largura da logo da Mater Yang, pela proporção do PNG (≈88,9 em 72 de altura).</summary>
    public static float LarguraMaterYang
        => LogoMaterYang is { } png && TamanhoPng(png) is { A: > 0 } t ? AlturaMaterYang * t.L / t.A : 88.6f;

    /// <summary>Largura e altura de um PNG, lidas do cabeçalho IHDR (sem decodificar a imagem).</summary>
    public static (int L, int A) TamanhoPng(byte[] png)
        => png.Length < 24 ? (0, 0)
            : ((png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19],
               (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);

    /// <summary>
    /// A logo do cabeçalho do documento clínico conforme quem o emite. Nulo, SemDor e o
    /// sentinela de versão mais nova saem com a logo da SemDor. Se a da Mater Yang faltar no
    /// assembly, o papel sai SEM logo, e não com a da SemDor: trocar a marca que a pessoa
    /// escolheu seria pior que omiti-la.
    /// </summary>
    public static byte[]? LogoDe(EmissorDocumento? emissor)
        => emissor is EmissorDocumento.MaterYang ? LogoMaterYang : Logo;

    private static byte[]? Carregar(string arquivo)
    {
        try
        {
            var asm = typeof(MarcaSemDor).Assembly;
            // Nome do recurso embarcado: <RootNamespace>.Recursos.Marca.<arquivo>
            var nome = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(".Marca." + arquivo, StringComparison.OrdinalIgnoreCase)
                                     || n.EndsWith("." + arquivo, StringComparison.OrdinalIgnoreCase));
            if (nome is null) return null;

            using var stream = asm.GetManifestResourceStream(nome);
            if (stream is null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception ex)
        {
            Diagnostico.Registrar("Marca — logo embutida não pôde ser lida", ex);
            return null;
        }
    }
}
