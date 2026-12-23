using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>
/// Gera as mensagens TISS (XML, padrão ANS 4.01.00): lote de guias e recurso de glosa.
/// É uma base estruturada com os dados disponíveis + configuração do prestador — pode exigir
/// ajustes conforme a operadora (códigos TUSS, registro ANS, regras específicas).
/// </summary>
public sealed class TissExportService
{
    public const string VersaoPadrao = "4.01.00";

    private static readonly XNamespace Ans = "http://www.ans.gov.br/padroes/tiss/schemas";

    /// <summary>
    /// Pré-validação do lote: lista os dados obrigatórios do prestador que estão
    /// faltando para as guias do lote (registro ANS, código na operadora, CNPJ e os
    /// códigos TUSS dos tipos de procedimento realmente usados). Vazio = pronto.
    /// Operadoras rejeitam lotes com esses campos em branco — melhor avisar antes.
    /// </summary>
    public IReadOnlyList<string> ValidarPrestador(DadosPrestador prestador, IEnumerable<TipoCodigo> tiposUsados)
    {
        var pendencias = new List<string>();

        if (string.IsNullOrWhiteSpace(prestador.RegistroAnsOperadora))
            pendencias.Add("Registro ANS da operadora não informado.");
        if (string.IsNullOrWhiteSpace(prestador.CodigoNaOperadora))
            pendencias.Add("Código do prestador na operadora não informado.");
        if (string.IsNullOrWhiteSpace(prestador.Cnpj))
            pendencias.Add("CNPJ do prestador não informado.");

        foreach (var tipo in tiposUsados.Distinct().OrderBy(t => t))
            if (string.IsNullOrWhiteSpace(prestador.CodigoTuss(tipo)))
                pendencias.Add($"Código TUSS de {RotulosEnum.De(tipo)} não configurado (há guias desse tipo no lote).");

        return pendencias;
    }

    /// <summary>
    /// O que IMPEDE o lote (e não só avisa): guia de eletroacupuntura baixada com o TUSS da eletro vazio, inválido ou
    /// igual ao da acupuntura (31601014) ou da consulta (10101012). Gerar assim mandaria à operadora um procedimento
    /// que a clínica não escolheu. Vazio = pode gerar.
    /// </summary>
    public static IReadOnlyList<string> BloqueiosDoLote(IEnumerable<CodigoFaturamento> codigos, DadosPrestador prestador)
    {
        var eletros = codigos.Where(c => c.Baixado && c.Tipo == TipoCodigo.Eletroacupuntura).ToList();
        if (eletros.Count == 0) return [];
        var bloqueios = new List<string>();
        if (!GuiaAnsNaBaixa.TussDaEletroValido(prestador.CodigoTuss(TipoCodigo.Eletroacupuntura)))
            bloqueios.Add("Código TUSS de Eletroacupuntura não configurado ou inválido: o lote com guia de eletro não é gerado " +
                          "enquanto ele não for informado (8 números, diferente do código da acupuntura e do da consulta). " +
                          ParametrosService.OndeSeInformaOTussDaEletro);
        // O código GRAVADO na guia também vale: guia salva antes da regra, ou editada à mão, com o TUSS da acupuntura.
        var gravadas = eletros.Count(c => c.GuiaAns is { } g
            && !string.IsNullOrWhiteSpace(g.CodigoProcedimento) && !GuiaAnsNaBaixa.TussDaEletroValido(g.CodigoProcedimento));
        if (gravadas > 0)
            bloqueios.Add($"{Plural.Contar(gravadas, "guia de eletroacupuntura está gravada", "guias de eletroacupuntura estão gravadas")} com código de procedimento inválido " +
                          "(o da acupuntura 31601014, o da consulta 10101012 ou sem 8 números): corrija a guia antes de gerar o lote.");
        return bloqueios;
    }

    /// <summary>
    /// D65: a guia de eletro gravada com código de procedimento inválido (conferida antes da regra,
    /// ou corrigida à mão) não sai por porta nenhuma — o lote em arquivo já a barrava
    /// (<see cref="BloqueiosDoLote"/>); o envio pelo web service, o preparo do conector e o teste
    /// do conector recusam com a mesma frase. Nula quando a guia serve.
    /// </summary>
    /// <summary>
    /// D74: o protocolo da operadora, como o recurso de glosa TISS exige (só número, até 12 dígitos). Vazio passa (é
    /// opcional no envio); fora do formato, a frase é a mesma que o recurso dá, para o envio recusar antes.
    /// </summary>
    public static string? RecusaDoProtocolo(int numeroLote, string? protocolo)
        => string.IsNullOrWhiteSpace(protocolo) || System.Text.RegularExpressions.Regex.IsMatch(protocolo.Trim(), "^[0-9]{1,12}$")
            ? null
            : $"Lote {numeroLote}: o protocolo \"{protocolo.Trim()}\" não é só número (até 12 dígitos), como o padrão TISS exige. Confira no portal da operadora.";

    public static string? RecusaDoCodigoDaEletro(CodigoFaturamento codigo)
        => codigo.Tipo == TipoCodigo.Eletroacupuntura && codigo.GuiaAns is { } g
           && !string.IsNullOrWhiteSpace(g.CodigoProcedimento) && !GuiaAnsNaBaixa.TussDaEletroValido(g.CodigoProcedimento)
            ? "A guia de eletroacupuntura está gravada com código de procedimento inválido "
              + "(o da acupuntura 31601014, o da consulta 10101012 ou sem 8 números): corrija a guia antes de enviar."
            : null;

    /// <summary>Lote de guias (ENVIO_LOTE_GUIAS). Só entram guias já baixadas.</summary>
    public string GerarLoteXml(IReadOnlyList<CodigoFaturamento> codigos, DadosPrestador prestador, string numeroLote)
    {
        if (BloqueiosDoLote(codigos, prestador) is { Count: > 0 } bloqueios)
            throw new InvalidOperationException(string.Join(" ", bloqueios));

        var guias = codigos
            .Where(c => c.Baixado)
            .GroupBy(c => c.AtendimentoId)
            .SelectMany(g => SepararGuias(g))
            .SelectMany(SepararConferidas)
            .Select((g, i) => CriarGuia(g, prestador, i + 1))
            .ToList();

        var mensagem = new XElement(Ans + "mensagemTISS",
            new XAttribute(XNamespace.Xmlns + "ans", Ans.NamespaceName),
            Cabecalho("ENVIO_LOTE_GUIAS", numeroLote, prestador),
            new XElement(Ans + "prestadorParaOperadora",
                new XElement(Ans + "loteGuias",
                    new XElement(Ans + "numeroLote", numeroLote),
                    new XElement(Ans + "guiasTISS", guias))));

        return Finalizar(mensagem);
    }

    /// <summary>Uma guia do recurso: a glosa, o que a clínica alega e o valor que ela pede de volta.</summary>
    public sealed record ItemDoRecurso(CodigoFaturamento Codigo, string Justificativa, decimal ValorRecursado);

    /// <summary>Teto do <c>justificativaGuia</c> (st_texto500).</summary>
    public const int JustificativaMaxima = 500;

    /// <summary>
    /// As glosas separadas por lote: o recurso TISS (<c>ctm_recursoGlosa</c>) cita UM lote e UM
    /// protocolo, então sai um arquivo por lote. Glosa sem lote fica de fora (a crítica avisa).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CodigoFaturamento>> SepararPorLote(IEnumerable<CodigoFaturamento> glosadas)
        => glosadas.Where(c => c.GlosaEmAberto && c.Lote is not null)
            .GroupBy(c => c.Lote!.Id)
            .OrderBy(g => g.First().Lote!.Numero)
            .Select(g => (IReadOnlyList<CodigoFaturamento>)g.ToList())
            .ToList();

    /// <summary>O registro ANS do destino do recurso: o do lote; sem ele, o das configurações.</summary>
    public static string? RegistroAnsDoRecurso(LoteTiss? lote, DadosPrestador prestador)
        => string.IsNullOrWhiteSpace(lote?.RegistroAnsOperadora) ? prestador.RegistroAnsOperadora?.Trim() : lote.RegistroAnsOperadora.Trim();

    /// <summary>
    /// B4 (homologação 11/12/2026): o que falta para o recurso passar no padrão, em frase de
    /// faturista, ANTES de gerar. Antes o arquivo saía com registroANS e justificativa vazios e
    /// a operadora o recusava sem a clínica saber. Vazio = pode pedir as justificativas e gerar.
    /// </summary>
    public static IReadOnlyList<string> CriticarRecurso(IEnumerable<CodigoFaturamento> glosadas, DadosPrestador prestador)
    {
        var problemas = new List<string>();
        if (string.IsNullOrWhiteSpace(prestador.CodigoNaOperadora))
            problemas.Add("Falta o código do prestador na operadora (Configurações › Dados do prestador).");
        foreach (var c in glosadas.Where(c => c.GlosaEmAberto))
        {
            var quem = $"Guia {c.NumeroGuiaReal ?? "sem número"} ({c.Atendimento?.Paciente?.Nome ?? "paciente"})";
            if (string.IsNullOrWhiteSpace(c.NumeroGuiaReal))
                problemas.Add($"{quem}: a guia não tem número; o recurso cita o número da guia enviada.");
            var codigo = c.MotivoGlosaCodigo?.Trim();
            if (string.IsNullOrEmpty(codigo) || codigo == Domain.Regras.MotivosGlosa.CodigoOutros)
                problemas.Add($"{quem}: o motivo da glosa está como {(string.IsNullOrEmpty(codigo) ? "não informado" : "9999 (Outro motivo)")}. " +
                              "O recurso TISS exige o código de glosa da tabela da ANS que veio no demonstrativo da operadora: registre a glosa de novo com esse código.");
            if (c.Lote is not { } lote)
            {
                problemas.Add($"{quem}: não está em nenhum lote TISS. O recurso cita o lote e o protocolo da operadora; gere o lote em Lotes e XML TISS e marque-o como enviado, com o protocolo.");
                continue;
            }
            if (!System.Text.RegularExpressions.Regex.IsMatch(RegistroAnsDoRecurso(lote, prestador) ?? "", "^[0-9]{6}$"))
                problemas.Add($"Lote {lote.Numero}: falta o Registro ANS da operadora (6 dígitos), em Configurações › Dados do prestador.");
            if (!System.Text.RegularExpressions.Regex.IsMatch(lote.ProtocoloOperadora?.Trim() ?? "", "^[0-9]{1,12}$"))
                problemas.Add(string.IsNullOrWhiteSpace(lote.ProtocoloOperadora)
                    ? $"Lote {lote.Numero}: falta o protocolo que a operadora deu ao receber o lote. Em Lotes e XML TISS, use Marcar enviado e informe o protocolo."
                    : RecusaDoProtocolo(lote.Numero, lote.ProtocoloOperadora)!);
        }
        return problemas.Distinct().ToList();
    }

    /// <summary>
    /// Recurso de glosa (RECURSO_GLOSA) de UM lote, na estrutura do XSD 4.01.00
    /// (<c>recursoGlosa › guiaRecursoGlosa</c>, objeto 2 = recurso de guia), uma
    /// <c>recursoGuia</c> por guia glosada, com o código ANS da glosa e a justificativa.
    /// A versão anterior emitia <c>numeroGuiaRecursoGlosa/nomePrestador/recursosGuia</c>,
    /// que não existem no padrão (B4). Chame <see cref="CriticarRecurso"/> antes.
    /// </summary>
    public string GerarRecursoGlosaXml(IReadOnlyList<ItemDoRecurso> itens, DadosPrestador prestador,
        string numeroGuiaRecurso, DateOnly dataRecurso)
    {
        if (itens.Count == 0)
            throw new InvalidOperationException("Nenhuma glosa em aberto para recorrer.");
        var lotes = itens.Select(i => i.Codigo.Lote?.Id).Distinct().ToList();
        if (lotes.Count != 1 || lotes[0] is null)
            throw new InvalidOperationException("O recurso TISS é de um lote só: gere um arquivo por lote.");
        if (itens.Count > 100)
            throw new InvalidOperationException("O recurso TISS aceita no máximo 100 guias por arquivo.");
        foreach (var i in itens)
            if (string.IsNullOrWhiteSpace(i.Justificativa))
                throw new InvalidOperationException($"Falta a justificativa do recurso da guia {i.Codigo.NumeroGuiaReal}.");

        var lote = itens[0].Codigo.Lote!;
        var registroAns = RegistroAnsDoRecurso(lote, prestador) ?? string.Empty;
        var nomeOperadora = OperadorasTiss.Todas.FirstOrDefault(o => o.RegistroAns == registroAns)?.Nome
                            ?? (string.IsNullOrWhiteSpace(lote.ConvenioCodigo) ? "Operadora" : lote.ConvenioCodigo!);
        var guias = itens.Select(i => new XElement(Ans + "recursoGuia",
            new XElement(Ans + "numeroGuiaOrigem", i.Codigo.NumeroGuiaReal!.Trim()),
            new XElement(Ans + "opcaoRecursoGuia",
                new XElement(Ans + "recursoGuiaCompleta",
                    new XElement(Ans + "codGlosaGuia", i.Codigo.MotivoGlosaCodigo!.Trim()),
                    new XElement(Ans + "justificativaGuia", Cortar(i.Justificativa.Trim(), JustificativaMaxima))))));

        var mensagem = new XElement(Ans + "mensagemTISS",
            new XAttribute(XNamespace.Xmlns + "ans", Ans.NamespaceName),
            Cabecalho("RECURSO_GLOSA", numeroGuiaRecurso, prestador, registroAns),
            new XElement(Ans + "prestadorParaOperadora",
                new XElement(Ans + "recursoGlosa",
                    new XElement(Ans + "guiaRecursoGlosa",
                        new XElement(Ans + "registroANS", registroAns),
                        new XElement(Ans + "numeroGuiaRecGlosaPrestador", numeroGuiaRecurso),
                        new XElement(Ans + "nomeOperadora", Cortar(nomeOperadora, 70)),
                        new XElement(Ans + "objetoRecurso", "2"),
                        new XElement(Ans + "dadosContratado",
                            new XElement(Ans + "codigoPrestadorNaOperadora", prestador.CodigoNaOperadora?.Trim() ?? string.Empty)),
                        new XElement(Ans + "numeroLote", lote.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        new XElement(Ans + "numeroProtocolo", lote.ProtocoloOperadora?.Trim() ?? string.Empty),
                        new XElement(Ans + "opcaoRecurso", guias),
                        new XElement(Ans + "valorTotalRecursado",
                            itens.Sum(i => i.ValorRecursado).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)),
                        new XElement(Ans + "dataRecurso", dataRecurso.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))))));

        return Finalizar(mensagem);
    }

    // ---------- Blocos comuns ----------

    private static XElement Cabecalho(string tipoTransacao, string sequencial, DadosPrestador prestador,
        string? registroAnsDestino = null)
    {
        var agora = DateTime.Now;
        return new XElement(Ans + "cabecalho",
            new XElement(Ans + "identificacaoTransacao",
                new XElement(Ans + "tipoTransacao", tipoTransacao),
                new XElement(Ans + "sequencialTransacao", sequencial),
                new XElement(Ans + "dataRegistroTransacao", agora.ToString("yyyy-MM-dd")),
                new XElement(Ans + "horaRegistroTransacao", agora.ToString("HH:mm:ss"))),
            new XElement(Ans + "origem",
                new XElement(Ans + "identificacaoPrestador",
                    new XElement(Ans + "codigoPrestadorNaOperadora", prestador.CodigoNaOperadora ?? string.Empty))),
            new XElement(Ans + "destino",
                new XElement(Ans + "registroANS", registroAnsDestino ?? prestador.RegistroAnsOperadora ?? string.Empty)),
            new XElement(Ans + "Padrao", VersaoDoArquivo(registroAnsDestino ?? prestador.RegistroAnsOperadora)));
    }

    /// <summary>
    /// A versão do arquivo (lote e recurso), pelo registro ANS do destino — o lote já sai separado por
    /// operadora. A operadora do catálogo marcada com <see cref="OperadoraTiss.ArquivoNaVersaoDoWebService"/>
    /// (Saúde Petrobras: recusa a 4.01.00 desde 01/08/2026) recebe o arquivo na versão do web service dela;
    /// as outras continuam em <see cref="VersaoPadrao"/> (a Amil, segurada, inclusive). A estrutura da guia
    /// de consulta, do lote e do recurso é a mesma nas duas versões.
    /// </summary>
    public static string VersaoDoArquivo(string? registroAnsOperadora)
        => OperadorasTiss.Todas.FirstOrDefault(o => o.ArquivoNaVersaoDoWebService && o.RegistroAns == registroAnsOperadora?.Trim())
               ?.VersaoTiss(TipoTransacaoTiss.EnvioGuia)
           ?? VersaoPadrao;

    /// <summary>Consulta (de qualquer tipo) — o que sai em guia de consulta, e não SP/SADT.</summary>
    public static bool EhConsulta(TipoCodigo tipo) => tipo is TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade;

    /// <summary>
    /// As GUIAS de um atendimento (out/2026): as consultas numa, os procedimentos noutra.
    /// Até a coleta de preventivo, um atendimento nunca misturava os dois — a modalidade
    /// Consulta só gerava consulta —, e agrupar por atendimento bastava. A consulta com
    /// preventivo são DUAS guias (consulta + SP/SADT do preventivo); agrupadas, a consulta
    /// sairia dentro de uma SP/SADT. Atendimento sem mistura continua com uma guia só, igual.
    /// O PDF da guia usa a mesma separação, para o papel e o XML dizerem o mesmo.
    /// </summary>
    public static List<IReadOnlyList<CodigoFaturamento>> SepararGuias(IEnumerable<CodigoFaturamento> codigos)
    {
        var lista = codigos.ToList();
        var consultas = lista.Where(c => EhConsulta(c.Tipo)).ToList();
        var procedimentos = lista.Where(c => !EhConsulta(c.Tipo)).ToList();
        var guias = new List<IReadOnlyList<CodigoFaturamento>>();
        if (consultas.Count > 0) guias.Add(consultas);
        if (procedimentos.Count > 0) guias.Add(procedimentos);
        return guias;
    }

    /// <summary>
    /// A guia conferida na baixa (nov/2026) é UMA guia de consulta por código: a guia de consulta
    /// do padrão leva um procedimento só, e foi assim que a pessoa a conferiu contra o portal —
    /// inclusive o BSV da Saúde Petrobras, que a clínica lança lá como guia de consulta. Grupo sem
    /// nenhuma guia conferida passa intacto, e o lote dos outros convênios não muda.
    /// </summary>
    private static IEnumerable<IReadOnlyList<CodigoFaturamento>> SepararConferidas(IReadOnlyList<CodigoFaturamento> grupo)
    {
        if (grupo.All(c => c.GuiaAns is null))
        {
            yield return grupo;
            yield break;
        }
        foreach (var conferida in grupo.Where(c => c.GuiaAns is not null))
            yield return [conferida];
        var resto = grupo.Where(c => c.GuiaAns is null).ToList();
        if (resto.Count > 0) yield return resto;
    }

    /// <summary>
    /// D56: as guias separadas pelo MODELO em que saem no XML. O <c>guiasTISS</c> do padrão leva
    /// um tipo de guia só (consulta OU SP/SADT): consulta e SP/SADT da mesma operadora no mesmo
    /// período viram dois lotes. A separação é a MESMA de <see cref="GerarLoteXml"/> (por
    /// atendimento, consultas à parte, conferidas uma a uma), e o modelo, o mesmo de CriarGuia.
    /// </summary>
    public static IReadOnlyList<(ModeloDaGuiaTiss Modelo, IReadOnlyList<CodigoFaturamento> Codigos)> SepararPorModelo(
        IEnumerable<CodigoFaturamento> codigos)
        => codigos
            .GroupBy(c => c.AtendimentoId)
            .SelectMany(g => SepararGuias(g))
            .SelectMany(SepararConferidas)
            .GroupBy(ModeloDaGuia)
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, (IReadOnlyList<CodigoFaturamento>)g.SelectMany(x => x).ToList()))
            .ToList();

    /// <summary>O modelo em que <see cref="CriarGuia"/> escreve a guia.</summary>
    private static ModeloDaGuiaTiss ModeloDaGuia(IReadOnlyList<CodigoFaturamento> grupo)
        => grupo is [{ GuiaAns: { } ans }]
            ? GuiaAnsNaBaixa.ModeloDe(ans)
            : grupo.All(c => EhConsulta(c.Tipo)) ? ModeloDaGuiaTiss.Consulta : ModeloDaGuiaTiss.SpSadt;

    /// <summary>
    /// Consulta pura vira guia de consulta; qualquer procedimento (acupuntura, eletro, BSV,
    /// preventivo) vira guia SP/SADT, como as operadoras esperam no 4.01.
    /// </summary>
    private static XElement CriarGuia(IReadOnlyList<CodigoFaturamento> grupo, DadosPrestador prestador, int numeroGuia)
    {
        // Conferida na baixa: sai como a guia de consulta que foi conferida, seja qual for o tipo.
        if (grupo is [{ GuiaAns: { } ans } conferida])
            return CriarGuiaConsultaConferida(conferida, ans, numeroGuia);

        var somenteConsulta = grupo.All(c => EhConsulta(c.Tipo));
        return somenteConsulta
            ? CriarGuiaConsulta(grupo, prestador, numeroGuia)
            : CriarGuiaSpSadt(grupo, prestador, numeroGuia);
    }

    private static XElement CriarGuiaConsulta(IReadOnlyList<CodigoFaturamento> grupo, DadosPrestador prestador, int numeroGuia)
    {
        var primeiro = grupo.First();

        // Daqui para baixo é a guia SEM conferência: o resumo que o sistema sabia montar sozinho, e
        // que o XSD 4.01.00 recusa (falta executante, acidente, regime e valor). A guia conferida na
        // baixa (Saúde Petrobras, nov/2026) sai completa por CriarGuiaConsultaConferida, em CriarGuia.

        return new XElement(Ans + "guiaConsulta",
            new XElement(Ans + "cabecalhoConsulta",
                new XElement(Ans + "registroANS", prestador.RegistroAnsOperadora ?? string.Empty),
                new XElement(Ans + "numeroGuiaPrestador", primeiro.NumeroGuiaReal ?? numeroGuia.ToString())),
            DadosBeneficiario(primeiro),
            ContratadoExecutante(prestador),
            new XElement(Ans + "dadosAtendimento",
                new XElement(Ans + "dataAtendimento", primeiro.Atendimento?.Data.ToString("yyyy-MM-dd") ?? string.Empty),
                new XElement(Ans + "tipoConsulta", "1"), // 1 = primeira consulta / consulta
                new XElement(Ans + "procedimento",
                    new XElement(Ans + "codigoTabela", "22"),
                    new XElement(Ans + "codigoProcedimento", prestador.CodigoTuss(primeiro.Tipo)))));
    }

    /// <summary>
    /// A guia de consulta na ORDEM e com as tags do XSD 4.01.00 (<c>ctm_consultaGuia</c>), a partir
    /// da guia ANS conferida na baixa. Tag opcional sem valor é OMITIDA (vazia é inválida), o
    /// contratado leva UMA identificação só, e validade da carteira, nome do beneficiário, nome
    /// social e nome do contratado não saem: não existem na guia de consulta do padrão.
    /// </summary>
    private static XElement CriarGuiaConsultaConferida(CodigoFaturamento codigo, GuiaTissConsulta ans, int numeroGuia)
        => CriarGuiaConferida(ans, codigo.NumeroGuiaReal ?? numeroGuia.ToString(), codigo.NumeroGuiaReal);

    /// <summary>
    /// A guia conferida no modelo em que foi conferida: guia de consulta (Saúde Petrobras) ou SP/SADT
    /// (Amil, nov/2026). É a porta do lote do web service e também a do arquivo de lote — que é o
    /// que se sobe no SisAmil (TISS &gt; Importação de arquivos XML) enquanto o web service não está ligado.
    /// </summary>
    /// <param name="numeroDaOperadoraNaConsulta">
    /// A guia de CONSULTA leva o número da guia na operadora (<see cref="OperadoraTiss.NumeroDaOperadoraNaConsulta"/>,
    /// SulAmérica). Falso = como sempre saiu (Petrobras). A SP/SADT o leva sempre que há.
    /// </param>
    public static XElement GuiaConferida(CodigoFaturamento codigo, string numeroGuiaPrestador, bool numeroDaOperadoraNaConsulta = false)
        => GuiaConsultaConferida(codigo, numeroGuiaPrestador, numeroDaOperadoraNaConsulta);

    private static XElement CriarGuiaConferida(GuiaTissConsulta ans, string numeroGuiaPrestador, string? numeroGuiaOperadora,
        bool numeroDaOperadoraNaConsulta = false)
        => GuiaAnsNaBaixa.ModeloDe(ans) == ModeloDaGuiaTiss.SpSadt
            ? CriarGuiaSpSadtConferida(ans, numeroGuiaPrestador, numeroGuiaOperadora)
            : CriarGuiaConsultaConferida(ans, numeroGuiaPrestador, numeroDaOperadoraNaConsulta ? numeroGuiaOperadora : null);

    /// <summary>
    /// A guia de consulta conferida na baixa, como elemento do padrão (<c>guiaConsulta</c>), com o
    /// <c>numeroGuiaPrestador</c> que quem chama escolheu — é a porta do envio pelo web service
    /// (<see cref="TissLoteGuiasWs"/>), onde o número tem de ser único por guia e não repetir
    /// entre lotes (<see cref="NumeroGuiaPrestadorTiss"/>). O arquivo de lote (<see cref="GerarLoteXml"/>)
    /// continua numerando como sempre numerou. Guia sem conferência é recusada: sem os dados
    /// conferidos o XSD 4.01.00 a reprova, e a operadora também.
    /// </summary>
    public static XElement GuiaConsultaConferida(CodigoFaturamento codigo, string numeroGuiaPrestador, bool numeroDaOperadoraNaConsulta = false)
    {
        if (codigo.GuiaAns is not { } ans)
            throw new ArgumentException("Só a guia conferida na baixa (com a guia ANS gravada) sai pelo web service.");
        if (string.IsNullOrWhiteSpace(numeroGuiaPrestador) || numeroGuiaPrestador.Length > NumeroGuiaPrestadorTiss.TamanhoMaximo)
            throw new ArgumentException($"O número da guia no prestador é obrigatório e tem até {NumeroGuiaPrestadorTiss.TamanhoMaximo} caracteres.");
        // O número da guia NA OPERADORA (campo 7), quando o sistema o tem (NumeroGuiaReal): opcional.
        return CriarGuiaConferida(ans, numeroGuiaPrestador, codigo.NumeroGuiaReal, numeroDaOperadoraNaConsulta);
    }

    /// <summary>
    /// A guia SP/SADT na ORDEM e com as tags do XSD 4.03.00 (<c>ctm_sp-sadtGuia</c>; a mesma estrutura da
    /// 4.01.00), a partir da guia conferida na baixa (Amil, nov/2026). Uma consulta ou sessão = UM
    /// procedimento executado. Em <c>dadosAutorizacao</c>: o número da guia na operadora quando há, a
    /// senha, a data dela e a CONFIRMAÇÃO — o token do beneficiário em <c>codValidacao</c>, ou,
    /// sem confirmação, o motivo em <c>ausenciaCodValidacao</c>. O solicitante é a clínica e o profissional
    /// que atendeu; o EXECUTANTE vai na equipe (<c>equipeSadt</c>), pelo CPF — na SP/SADT 4.03,
    /// <c>dadosExecutante</c> só leva a clínica e o CNES. As horas vão quando há.
    /// </summary>
    private static XElement CriarGuiaSpSadtConferida(GuiaTissConsulta ans, string numeroGuiaPrestador, string? numeroGuiaOperadora)
    {
        var data = ans.DataAtendimento.ToString("yyyy-MM-dd");
        var valor = GuiaAnsNaBaixa.ValorNoXml(ans.ValorProcedimento);
        var consulta = ans.TipoAtendimento == Domain.Regras.DominiosTiss.TipoAtendimentoConsulta;
        return new XElement(Ans + "guiaSP-SADT",
            new XElement(Ans + "cabecalhoGuia",
                new XElement(Ans + "registroANS", ans.RegistroAns),
                new XElement(Ans + "numeroGuiaPrestador", numeroGuiaPrestador)),
            new XElement(Ans + "dadosAutorizacao",
                ElementoOpcional("numeroGuiaOperadora", numeroGuiaOperadora?.Trim() is { Length: > 0 and <= 20 } n ? n : null),
                new XElement(Ans + "dataAutorizacao", ans.DataAutorizacao?.ToString("yyyy-MM-dd") ?? data),
                ElementoOpcional("senha", ans.Senha),
                ElementoOpcional("dataValidadeSenha", ans.ValidadeSenha?.ToString("yyyy-MM-dd")),
                ElementoOpcional("ausenciaCodValidacao", ans.AusenciaCodigoValidacao),
                ElementoOpcional("codValidacao", ans.CodigoValidacao)),
            new XElement(Ans + "dadosBeneficiario",
                new XElement(Ans + "numeroCarteira", ans.NumeroCarteira),
                new XElement(Ans + "atendimentoRN", ans.AtendimentoRn ? "S" : "N")),
            new XElement(Ans + "dadosSolicitante",
                new XElement(Ans + "contratadoSolicitante",
                    new XElement(Ans + "codigoPrestadorNaOperadora", ans.CodigoPrestadorNaOperadora)),
                new XElement(Ans + "nomeContratadoSolicitante", Cortar(ans.NomeContratado ?? string.Empty, 70)),
                new XElement(Ans + "profissionalSolicitante",
                    ElementoOpcional("nomeProfissional", ans.NomeProfissional),
                    new XElement(Ans + "conselhoProfissional", ans.ConselhoProfissional),
                    new XElement(Ans + "numeroConselhoProfissional", ans.NumeroConselho),
                    new XElement(Ans + "UF", ans.UfConselho),
                    new XElement(Ans + "CBOS", ans.Cbos))),
            new XElement(Ans + "dadosSolicitacao",
                new XElement(Ans + "dataSolicitacao", data),
                new XElement(Ans + "caraterAtendimento", ans.CaraterAtendimento ?? "1"),
                ElementoOpcional("indCobEspecial", ans.CoberturaEspecial)),
            new XElement(Ans + "dadosExecutante",
                new XElement(Ans + "contratadoExecutante",
                    new XElement(Ans + "codigoPrestadorNaOperadora", ans.CodigoPrestadorNaOperadora)),
                new XElement(Ans + "CNES", ans.Cnes)),
            new XElement(Ans + "dadosAtendimento",
                new XElement(Ans + "tipoAtendimento", ans.TipoAtendimento),
                new XElement(Ans + "indicacaoAcidente", ans.IndicacaoAcidente),
                consulta ? ElementoOpcional("tipoConsulta", ans.TipoConsulta) : null,
                new XElement(Ans + "regimeAtendimento", ans.RegimeAtendimento),
                ElementoOpcional("saudeOcupacional", ans.SaudeOcupacional)),
            new XElement(Ans + "procedimentosExecutados",
                new XElement(Ans + "procedimentoExecutado",
                    new XElement(Ans + "sequencialItem", "1"),
                    new XElement(Ans + "dataExecucao", data),
                    ElementoOpcional("horaInicial", ans.HoraInicial?.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
                    ElementoOpcional("horaFinal", ans.HoraFinal?.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
                    new XElement(Ans + "procedimento",
                        new XElement(Ans + "codigoTabela", ans.CodigoTabela),
                        new XElement(Ans + "codigoProcedimento", ans.CodigoProcedimento),
                        new XElement(Ans + "descricaoProcedimento", Cortar(ans.DescricaoProcedimento ?? string.Empty, 150))),
                    new XElement(Ans + "quantidadeExecutada", "1"),
                    new XElement(Ans + "reducaoAcrescimo", "1.00"),
                    new XElement(Ans + "valorUnitario", valor),
                    new XElement(Ans + "valorTotal", valor),
                    EquipeSadt(ans))),
            ElementoOpcional("observacao", ans.Observacao),
            new XElement(Ans + "valorTotal",
                new XElement(Ans + "valorProcedimentos", valor),
                new XElement(Ans + "valorTotalGeral", valor)));
    }

    /// <summary>
    /// A equipe com o profissional executante (<c>ct_identEquipeSADT</c>), pelo CPF. Sem CPF, não vai (a
    /// conferência da operadora que a exige não deixa chegar aqui).
    /// </summary>
    private static XElement? EquipeSadt(GuiaTissConsulta ans)
    {
        if (string.IsNullOrWhiteSpace(ans.EquipeCpf)) return null;
        return new XElement(Ans + "equipeSadt",
            ElementoOpcional("grauPart", ans.GrauParticipacao),
            // A Amil identifica o profissional pelo CPF (não há "código do profissional" nela).
            new XElement(Ans + "codProfissional", new XElement(Ans + "cpfContratado", ans.EquipeCpf.Trim())),
            new XElement(Ans + "nomeProf", Cortar(ans.NomeProfissional, 70)),
            new XElement(Ans + "conselho", ans.ConselhoProfissional),
            new XElement(Ans + "numeroConselhoProfissional", ans.NumeroConselho),
            new XElement(Ans + "UF", ans.UfConselho),
            new XElement(Ans + "CBOS", ans.Cbos));
    }

    private static string Cortar(string texto, int maximo) => texto.Length <= maximo ? texto : texto[..maximo];

    /// <remarks>
    /// D3 (dez/2026): os três campos opcionais de <c>ctm_consultaGuia</c> que vêm logo depois do cabeçalho — o número
    /// da guia na operadora (só quando quem chama o pede e o sistema o tem), o motivo de ausência e o token
    /// (<c>codValidacao</c>), estes dois só quando a conferência os gravou (a operadora que pede o token;
    /// na Petrobras nenhum dos dois existe, e a guia sai como sempre saiu).
    /// </remarks>
    private static XElement CriarGuiaConsultaConferida(GuiaTissConsulta ans, string numeroGuiaPrestador, string? numeroGuiaOperadora = null)
        => new(Ans + "guiaConsulta",
            new XElement(Ans + "cabecalhoConsulta",
                new XElement(Ans + "registroANS", ans.RegistroAns),
                new XElement(Ans + "numeroGuiaPrestador", numeroGuiaPrestador)),
            ElementoOpcional("numeroGuiaOperadora", numeroGuiaOperadora?.Trim() is { Length: > 0 and <= 20 } n ? n : null),
            ElementoOpcional("ausenciaCodValidacao", ans.AusenciaCodigoValidacao),
            ElementoOpcional("codValidacao", ans.CodigoValidacao),
            new XElement(Ans + "dadosBeneficiario",
                new XElement(Ans + "numeroCarteira", ans.NumeroCarteira),
                new XElement(Ans + "atendimentoRN", ans.AtendimentoRn ? "S" : "N")),
            new XElement(Ans + "contratadoExecutante",
                new XElement(Ans + "codigoPrestadorNaOperadora", ans.CodigoPrestadorNaOperadora),
                new XElement(Ans + "CNES", ans.Cnes)),
            new XElement(Ans + "profissionalExecutante",
                ElementoOpcional("nomeProfissional", ans.NomeProfissional),
                new XElement(Ans + "conselhoProfissional", ans.ConselhoProfissional),
                new XElement(Ans + "numeroConselhoProfissional", ans.NumeroConselho),
                new XElement(Ans + "UF", ans.UfConselho),
                new XElement(Ans + "CBOS", ans.Cbos)),
            new XElement(Ans + "indicacaoAcidente", ans.IndicacaoAcidente),
            new XElement(Ans + "dadosAtendimento",
                ElementoOpcional("coberturaEspecial", ans.CoberturaEspecial),
                new XElement(Ans + "regimeAtendimento", ans.RegimeAtendimento),
                ElementoOpcional("saudeOcupacional", ans.SaudeOcupacional),
                new XElement(Ans + "dataAtendimento", ans.DataAtendimento.ToString("yyyy-MM-dd")),
                new XElement(Ans + "tipoConsulta", ans.TipoConsulta),
                new XElement(Ans + "procedimento",
                    new XElement(Ans + "codigoTabela", ans.CodigoTabela),
                    new XElement(Ans + "codigoProcedimento", ans.CodigoProcedimento),
                    new XElement(Ans + "valorProcedimento", GuiaAnsNaBaixa.ValorNoXml(ans.ValorProcedimento)))),
            ElementoOpcional("observacao", ans.Observacao));

    private static XElement CriarGuiaSpSadt(IReadOnlyList<CodigoFaturamento> grupo, DadosPrestador prestador, int numeroGuia)
    {
        var primeiro = grupo.First();
        var data = primeiro.Atendimento?.Data.ToString("yyyy-MM-dd") ?? string.Empty;

        var procedimentos = grupo.Select((c, i) => new XElement(Ans + "procedimentoExecutado",
            new XElement(Ans + "sequencialItem", i + 1),
            new XElement(Ans + "dataExecucao", data),
            new XElement(Ans + "procedimento",
                new XElement(Ans + "codigoTabela", "22"),
                new XElement(Ans + "codigoProcedimento", prestador.CodigoTuss(c.Tipo)),
                new XElement(Ans + "descricaoProcedimento", c.Tipo.ToString())),
            new XElement(Ans + "quantidadeExecutada", "1")));

        return new XElement(Ans + "guiaSP-SADT",
            new XElement(Ans + "cabecalhoGuia",
                new XElement(Ans + "registroANS", prestador.RegistroAnsOperadora ?? string.Empty),
                new XElement(Ans + "numeroGuiaPrestador", primeiro.NumeroGuiaReal ?? numeroGuia.ToString())),
            DadosBeneficiario(primeiro),
            new XElement(Ans + "dadosSolicitante", ContratadoExecutante(prestador)),
            new XElement(Ans + "dadosExecutante", ContratadoExecutante(prestador)),
            new XElement(Ans + "dadosAtendimento",
                new XElement(Ans + "dataAtendimento", data)),
            new XElement(Ans + "procedimentosExecutados", procedimentos));
    }

    private static XElement DadosBeneficiario(CodigoFaturamento codigo)
    {
        var paciente = codigo.Atendimento?.Paciente;
        // Carteirinha do convênio quando cadastrada; CPF como último recurso.
        // O TISS 4 não transporta mais o nome do beneficiário (privacidade/LGPD).
        var carteira = !string.IsNullOrWhiteSpace(paciente?.Carteirinha)
            ? paciente!.Carteirinha!
            : paciente?.Documento ?? string.Empty;
        return new XElement(Ans + "dadosBeneficiario",
            new XElement(Ans + "numeroCarteira", carteira),
            new XElement(Ans + "atendimentoRN", "N"));
    }

    private static XElement ContratadoExecutante(DadosPrestador prestador)
        => new(Ans + "contratadoExecutante",
            new XElement(Ans + "codigoPrestadorNaOperadora", prestador.CodigoNaOperadora ?? string.Empty),
            ElementoOpcional("cnpjContratado", prestador.Cnpj),
            ElementoOpcional("CNES", prestador.Cnes));

    private static XElement? ElementoOpcional(string nome, string? valor)
        => string.IsNullOrWhiteSpace(valor) ? null : new XElement(Ans + nome, valor);

    /// <summary>Anexa o epílogo (hash MD5 dos valores da mensagem, exigido pelo padrão) e serializa.</summary>
    private static string Finalizar(XElement mensagem)
    {
        mensagem.Add(new XElement(Ans + "epilogo",
            new XElement(Ans + "hash", CalcularHash(mensagem))));

        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null), mensagem);
        return doc.ToString();
    }

    /// <summary>MD5 (hex minúsculo) da concatenação dos valores-texto da mensagem, na ordem do documento.</summary>
    private static string CalcularHash(XElement mensagem)
    {
        var sb = new StringBuilder();
        foreach (var texto in mensagem.DescendantNodes().OfType<XText>())
            sb.Append(texto.Value);

        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
