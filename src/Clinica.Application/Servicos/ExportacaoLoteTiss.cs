using System.Text;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela de lotes TISS AFIRMA e decide ao exportar (out/2026, subiu do TissViewModel
/// do WPF quando a tela virou Blazor): o agrupamento por operadora, as frases das três
/// confirmações (operadoras, radar de glosas, dados incompletos), o nome dos arquivos, o
/// pacote .zip quando sai mais de um lote, a validação do XML gerado e as frases do retorno.
///
/// Mora aqui, e não no Razor, porque são DECISÕES com consequência: agrupar por outro
/// critério criaria dois lotes "da mesma" operadora; a frase errada no retorno diria que
/// tudo foi aceito com guias glosadas. Razor desenha; isto decide — e tem teste.
/// </summary>
public static class ExportacaoLoteTiss
{
    /// <summary>Quantos alertas do radar entram na pergunta (o resto fica para a próxima rodada).</summary>
    public const int AlertasNaPergunta = 8;

    /// <summary>Quantos problemas de validação por lote entram no aviso.</summary>
    public const int ProblemasPorLote = 6;

    /// <summary>As guias candidatas de UMA operadora (e de um modelo de guia) — um lote, um XML.</summary>
    public sealed record GrupoDeOperadora(string ConvenioCodigo, string Nome, IReadOnlyList<CodigoFaturamento> Guias)
    {
        /// <summary>D56: o modelo, quando a operadora tem guias dos dois no período (o nome diz qual).</summary>
        public ModeloDaGuiaTiss? Modelo { get; init; }
    }

    /// <summary>
    /// UM LOTE POR OPERADORA (parcela 60): o XML tem um destino só. Agrupa pela MESMA
    /// resolução do serviço (<see cref="LoteTissService.ConvenioDaGuia"/>) e ordena pelo nome
    /// do catálogo — o que a confirmação lista e a ordem em que os lotes nascem.
    /// D56: e UM LOTE POR MODELO DE GUIA — o <c>guiasTISS</c> do padrão leva um tipo só, então a
    /// operadora com consulta e SP/SADT no período sai em dois lotes ("— consultas", "— SP/SADT").
    /// </summary>
    public static IReadOnlyList<GrupoDeOperadora> Agrupar(IEnumerable<CodigoFaturamento> candidatas)
        => candidatas
            .GroupBy(LoteTissService.ConvenioDaGuia)
            .SelectMany(g =>
            {
                var nome = CatalogoConvenios.Nome(g.Key);
                var modelos = TissExportService.SepararPorModelo(g);
                return modelos.Count <= 1
                    ? [new GrupoDeOperadora(g.Key, nome, g.ToList())]
                    : modelos.Select(m => new GrupoDeOperadora(g.Key, $"{nome} — {NomeDoModelo(m.Modelo)}", m.Codigos) { Modelo = m.Modelo });
            })
            .OrderBy(g => g.Nome, StringComparer.CurrentCulture)
            .ToList();

    private static string NomeDoModelo(ModeloDaGuiaTiss modelo)
        => modelo == ModeloDaGuiaTiss.SpSadt ? "SP/SADT" : "consultas";

    /// <summary>A pergunta "Um lote por operadora" — só existe com duas ou mais.</summary>
    public static string ConfirmacaoDeOperadoras(IReadOnlyList<GrupoDeOperadora> grupos)
        => (grupos.Any(g => g.Modelo is not null)
               ? $"As guias do período saem em {grupos.Count} lotes — um por operadora e por modelo de guia (consulta ou SP/SADT), cada um com o seu XML:\n\n• "
               : "As guias do período são de " + grupos.Count + " operadoras — sai um lote (e um XML) para cada uma:\n\n• ") +
           string.Join("\n• ", grupos.Select(g => $"{g.Nome}: {Plural.Contar(g.Guias.Count, "guia", "guias")}")) +
           "\n\nGerar os lotes?";

    /// <summary>A pergunta do radar de glosas, com no máximo <see cref="AlertasNaPergunta"/> alertas.</summary>
    public static string ConfirmacaoDoRadar(IReadOnlyList<string> alertas)
        => "Risco de glosa detectado neste lote:\n\n• " +
           string.Join("\n\n• ", alertas.Take(AlertasNaPergunta)) +
           (alertas.Count > AlertasNaPergunta ? $"\n\n… e mais {Plural.Contar(alertas.Count - AlertasNaPergunta, "alerta", "alertas")}." : string.Empty) +
           "\n\nExportar mesmo assim?";

    /// <summary>A pergunta dos dados do prestador incompletos para o TISS.</summary>
    public static string ConfirmacaoDePendencias(IReadOnlyList<string> pendencias)
        => "O lote será gerado com pendências que a operadora pode rejeitar:\n\n• " +
           string.Join("\n• ", pendencias) +
           $"\n\nCorrija na tela {ParametrosService.OndeFicamPrestadorECodigosTuss} ou exporte mesmo assim.\n\nExportar mesmo assim?";

    /// <summary>Nome de operadora vira pedaço de nome de arquivo: sem caractere proibido, sem espaço.</summary>
    public static string NomeSeguroDeArquivo(string nome)
    {
        var invalidos = Path.GetInvalidFileNameChars().Concat(['\\', '/', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var limpo = new string(nome.Select(c => invalidos.Contains(c) || char.IsWhiteSpace(c) ? '-' : c).ToArray());
        return limpo.Trim('-');
    }

    /// <summary>
    /// O nome do XML de um lote. Lote único sai com o nome de sempre; com várias operadoras,
    /// cada um leva o nome dela — dois arquivos com o mesmo nome se sobrescreveriam.
    /// D38 (homologação 11/12/2026): o nome é o NÚMERO do lote, como a 2ª via. Antes levava o mês
    /// do campo "Até" (TISS-Lote-000004-2030-12.xml para guias de 12/2026), e o mesmo lote parecia
    /// dois na pasta.
    /// </summary>
    public static string NomeDoArquivo(int numeroLote, string? nomeOperadora)
        => nomeOperadora is null
            ? $"TISS-Lote-{numeroLote:000000}.xml"
            : $"TISS-Lote-{numeroLote:000000}-{NomeSeguroDeArquivo(nomeOperadora)}.xml";

    /// <summary>O nome da 2ª via de um lote já criado: o mesmo do lote gerado sozinho (D38).</summary>
    public static string NomeDaSegundaVia(int numeroLote) => NomeDoArquivo(numeroLote, null);

    /// <summary>O XML como ele vai para o disco: UTF-8 sem BOM, como o WPF gravava.</summary>
    public static byte[] Bytes(string xml) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(xml);

    /// <summary>A pasta onde o app guarda a cópia de cada lote e os .xsd da ANS (%APPDATA%\ClinicaFaturamento\tiss).</summary>
    public static string PastaTiss() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClinicaFaturamento", "tiss");

    /// <summary>
    /// Valida o XML gerado: sempre a validação estrutural; e contra o XSD oficial da ANS na
    /// versão que o arquivo declara (D55) — o de <paramref name="pastaSchemas"/>, se houver, ou o
    /// embutido na DLL. Falha de leitura do XSD não derruba a exportação — vai para o log, e a
    /// estrutural continua valendo.
    /// </summary>
    public static IReadOnlyList<string> ValidarXml(string xml, string? pastaSchemas)
    {
        var problemas = new List<string>(TissValidador.Validar(xml));
        // XML que nem abre: o schema só repetiria a mesma frase com outro prefixo.
        if (problemas.Any(p => p.StartsWith("XML malformado", StringComparison.Ordinal))) return problemas;
        try
        {
            // Homologação 11/12/2026 (B8): o XSD da pasta só existia em quem o copiou à mão — no
            // servidor web, nunca. Sem pasta (ou sem .xsd nela), vale o XSD embutido na DLL.
            var versao = TissXsdEmbutido.VersaoDaConferencia(xml);
            var xsd = XsdDaPasta(pastaSchemas, versao);
            var doSchema = xsd is not null ? TissValidador.ValidarComXsd(xml, xsd) : TissXsdEmbutido.Validar(xml);
            problemas.AddRange(ResumirErrosDoSchema(doSchema, versao));
        }
        catch (Exception ex)
        {
            Diagnostico.Registrar("Validação XSD do lote TISS", ex);
        }
        return problemas;
    }

    /// <summary>
    /// O .xsd da pasta da máquina que serve para a versão do arquivo. O da própria versão vem
    /// primeiro. Sem ele, a 4.01.00 fica com o primeiro da pasta, como sempre foi; as outras vão
    /// para o embutido, porque o da pasta é de outra versão e acusaria erro num arquivo certo (D55).
    /// </summary>
    private static string? XsdDaPasta(string? pasta, string versao)
    {
        if (pasta is null || !Directory.Exists(pasta)) return null;
        var daVersao = Path.Combine(pasta, TissXsdEmbutido.ArquivoDaVersao(versao));
        if (File.Exists(daVersao)) return daVersao;
        return versao == OperadorasTiss.VersaoPadrao
            ? Directory.GetFiles(pasta, "*.xsd").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault()
            : null;
    }

    /// <summary>
    /// Os erros do schema em português curto: sem o namespace repetido em cada linha e sem a
    /// mesma frase várias vezes (o lote de 4 guias dava 33 linhas que eram 6 problemas). A frase
    /// diz a versão em que o arquivo foi conferido.
    /// </summary>
    public static IReadOnlyList<string> ResumirErrosDoSchema(IEnumerable<string> erros, string versao)
        => erros
            .Select(e => e.Replace(" in namespace 'http://www.ans.gov.br/padroes/tiss/schemas'", string.Empty)
                          .Replace("XSD: ", string.Empty).Trim())
            .GroupBy(e => e)
            .Select(g => $"Padrão TISS {TissXsdEmbutido.VersaoCurta(versao)} (XSD){(g.Count() == 1 ? "" : $", {g.Count()}×")}: {g.Key}")
            .ToList();

    /// <summary>
    /// O que o lote levaria de errado no número da guia (Homologação B1 e A2): número com mais de
    /// 20 caracteres (o XSD recusa o lote inteiro) e o mesmo número em mais de uma guia (no TISS
    /// o numeroGuiaPrestador identifica UMA guia; a operadora recusa ou glosa a repetida).
    /// </summary>
    public static IReadOnlyList<string> CriticasDasGuias(IEnumerable<CodigoFaturamento> guias)
    {
        var lista = guias.Where(c => !string.IsNullOrWhiteSpace(c.NumeroGuiaReal)).ToList();
        var criticas = new List<string>();
        foreach (var c in lista.Where(c => c.NumeroGuiaReal!.Trim().Length > RegraNumeroGuia.TamanhoMaximo))
            criticas.Add($"A guia nº {c.NumeroGuiaReal!.Trim()} tem mais de {RegraNumeroGuia.TamanhoMaximo} caracteres: o padrão TISS recusa o lote. Estorne a baixa e corrija o número.");
        foreach (var g in lista.GroupBy(c => c.NumeroGuiaReal!.Trim()).Where(g => g.Select(c => c.AtendimentoId).Distinct().Count() > 1))
            criticas.Add($"O nº de guia {g.Key} está em {g.Select(c => c.AtendimentoId).Distinct().Count()} atendimentos diferentes: no TISS cada número identifica uma guia só.");
        return criticas;
    }

    /// <summary>
    /// A frase de abertura quando o lote tem guias baixadas SEM a guia ANS conferida: é a causa
    /// de quase todos os erros do schema (falta profissional, CNES, valor), e quem lê a lista
    /// crua do XSD não descobre isso sozinho.
    /// </summary>
    public static string? AvisoDeGuiasSemConferencia(IEnumerable<CodigoFaturamento> guias)
    {
        var sem = guias.Count(c => c.Baixado && c.GuiaAns is null);
        return sem == 0
            ? null
            : $"{Plural.Contar(sem, "guia foi baixada", "guias foram baixadas")} sem a guia ANS conferida. O arquivo {Plural.Palavra(sem, "dessa guia", "dessas guias")} NÃO passa no padrão TISS " +
              "(faltam profissional executante, CNES e valores) e a operadora recusa o lote se ele for enviado por arquivo. " +
              $"Use este XML só para conferência, ou fature {Plural.Palavra(sem, "essa guia", "essas guias")} pelo portal da operadora.";
    }

    /// <summary>
    /// Guarda uma cópia do lote (histórico auditável do que foi enviado à operadora). Cópia é
    /// conveniência: falhar aqui não desfaz a exportação — vai para o log e devolve nulo.
    /// </summary>
    public static string? ArquivarCopia(string xml, int numeroLote, string pasta, DateTime agora)
    {
        try
        {
            Directory.CreateDirectory(pasta);
            var arquivo = Path.Combine(pasta, $"TISS-Lote-{numeroLote:000000}-{agora:yyyy-MM-dd-HHmm}.xml");
            File.WriteAllBytes(arquivo, Bytes(xml));
            return arquivo;
        }
        catch (Exception ex)
        {
            Diagnostico.Registrar("Arquivar cópia do lote TISS", ex);
            return null;
        }
    }

    /// <summary>O pedaço do aviso de validação de UM lote (vazio = nada a dizer).</summary>
    public static string? ProblemasDoLote(int numeroLote, string nomeOperadora, IReadOnlyList<string> problemas)
        => problemas.Count == 0
            ? null
            : $"Lote nº {numeroLote} ({nomeOperadora}):\n• " + string.Join("\n• ", problemas.Take(ProblemasPorLote));

    /// <summary>O aviso "Validação do XML TISS", depois de os lotes estarem gerados.</summary>
    public static string AvisoDeValidacao(IReadOnlyList<string> avisos)
        => "Os lotes foram gerados, mas a validação encontrou problemas que a operadora pode recusar:\n\n" +
           string.Join("\n\n", avisos) +
           $"\n\nCorrija os cadastros (ou a tela {ParametrosService.OndeFicamPrestadorECodigosTuss}) e use o botão " +
           $"\"{RotuloDaSegundaVia}\" (o ícone de download na linha do lote) para gerar o arquivo de novo antes de enviar.";

    /// <summary>D37: o nome do botão de 2ª via, como ele aparece (dica e leitor de tela) na linha do lote.</summary>
    public const string RotuloDaSegundaVia = "Baixar novamente o XML deste lote (2ª via)";

    /// <summary>D37: "nº 14 — Unimed, 1 guia" — o lote gerado, com o plural certo.</summary>
    public static string LoteGerado(int numero, string operadora, int guias)
        => $"nº {numero} — {operadora}, {guias} {(guias == 1 ? "guia" : "guias")}";

    /// <summary>
    /// D269: onde sai o XML de UM lote quando a exportação gera vários. No aplicativo, dentro da pasta
    /// escolhida; na web não há pasta para escolher, e cada lote baixa o seu arquivo.
    /// </summary>
    public static string DestinoDoLote(string? pasta, string nomeDoArquivo)
        => pasta is null ? DestinoDeArquivo.MarcaDeDownload + nomeDoArquivo : Path.Combine(pasta, nomeDoArquivo);

    /// <summary>D37: o destino como a pessoa o entende — a marca do download é interna e não vai para a tela.</summary>
    public static string DestinoNaTela(string destino)
        => DestinoDeArquivo.NaTela(destino) + (DestinoDeArquivo.EhDownload(destino) ? " baixado" : string.Empty);

    /// <summary>
    /// A frase depois de gerar, com ONDE foi gravado (o arquivo ou a pasta), como no WPF. Com vários
    /// downloads ela não afirma que todos chegaram (D269): o navegador pode perguntar antes do segundo
    /// ou barrar, e a tela não fica sabendo. O lote já existe, então a frase diz como pegar o arquivo.
    /// </summary>
    public static string MensagemDeGerados(IReadOnlyList<string> gerados, string destino)
        => gerados.Count switch
        {
            0 => "Nenhum lote gerado — outra máquina exportou as guias no meio-tempo.",
            1 => $"Lote {gerados[0]}: {DestinoNaTela(destino)}",
            _ => DestinoDeArquivo.EhDownload(destino)
                ? $"{gerados.Count} lotes gerados: {string.Join(" · ", gerados)}. Cada lote baixa o seu arquivo XML; se o navegador perguntar, permita os downloads. " +
                  $"Se algum arquivo não baixar, use \"{RotuloDaSegundaVia}\" (o ícone de download na linha do lote)."
                : $"{gerados.Count} lotes gerados em {destino}: " + string.Join(" · ", gerados)
        };

    /// <summary>
    /// O texto do demonstrativo XML que a operadora mandou. A maioria declara UTF-8, mas há
    /// operadora que manda ISO-8859-1/windows-1252 — ler esse como UTF-8 estragaria os acentos
    /// do motivo da glosa. Quem decide é a declaração do próprio arquivo; sem ela, UTF-8 (com
    /// o BOM respeitado, como o File.ReadAllText do WPF fazia).
    /// </summary>
    public static string LerDemonstrativo(byte[] conteudo)
    {
        var inicio = Encoding.ASCII.GetString(conteudo, 0, Math.Min(conteudo.Length, 200)).ToLowerInvariant();
        if (inicio.Contains("encoding=\"iso-8859-1\"") || inicio.Contains("encoding='iso-8859-1'")
            || inicio.Contains("encoding=\"windows-1252\"") || inicio.Contains("encoding='windows-1252'"))
            return Encoding.Latin1.GetString(conteudo);
        using var leitor = new StreamReader(new MemoryStream(conteudo), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return leitor.ReadToEnd();
    }

    /// <summary>As ressalvas da importação do demonstrativo (nulo = importação limpa).</summary>
    public static string? RessalvasDaImportacao(ResultadoImportacaoRetorno resultado)
    {
        if (resultado.GuiasForaDoLote.Count == 0 && resultado.GuiasSemRetorno.Count == 0) return null;
        return ((resultado.GuiasForaDoLote.Count > 0
                   ? $"Guias no XML que NÃO são deste lote: {string.Join(", ", resultado.GuiasForaDoLote.Take(10))}. Confira se o arquivo é do lote certo.\n\n"
                   : string.Empty) +
               (resultado.GuiasSemRetorno.Count > 0
                   ? $"Guias do lote sem retorno no XML: {string.Join(", ", resultado.GuiasSemRetorno.Take(10))}. Elas ficam como aceitas — ajuste manualmente se necessário."
                   : string.Empty)).TrimEnd();
    }

    /// <summary>A confirmação do retorno registrado.</summary>
    public static string MensagemDoRetorno(int numeroLote, int glosadas)
        => glosadas == 0
            ? $"Retorno do lote nº {numeroLote} registrado — todas as guias aceitas."
            : $"Retorno do lote nº {numeroLote} registrado — {Plural.Contar(glosadas, "guia glosada foi", "guias glosadas foram")} para o Controle de glosas, com prazo de recurso correndo.";
}
