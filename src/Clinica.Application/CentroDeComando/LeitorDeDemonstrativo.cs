using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// Lê um demonstrativo de operadora PARA CONFERÊNCIA. Nunca grava, nunca dá baixa, nunca muda
/// a produção: devolve itens que viram SUGESTÕES de vínculo (<see cref="SugestaoDeVinculos"/>)
/// e a gerente decide.
///
/// Formatos:
/// <list type="bullet">
/// <item>XML TISS (<c>mensagemTISS</c>) com <c>demonstrativoAnaliseConta</c> ou
/// <c>demonstrativoPagamento</c> — a estrutura do padrão ANS (4.01.00; a 4.03.00 tem os mesmos
/// nomes de elemento, por isso a leitura é por nome local). Amil e SulAmérica.</item>
/// <item>Planilha CSV (<c>;</c>, <c>,</c> ou tabulação) com cabeçalho — exportação do APS da
/// Saúde Petrobras e da SulAmérica. As colunas são reconhecidas por apelidos; o layout real
/// ainda não foi visto e a tela diz isso.</item>
/// </list>
/// A Unimed Costa do Sol fica só no lançamento manual por enquanto.
/// </summary>
public static class LeitorDeDemonstrativo
{
    public const int TamanhoMaximo = 20 * 1024 * 1024;

    public static LeituraDeDemonstrativo Ler(string nomeArquivo, byte[] conteudo, OperadoraRecuperacao esperada)
    {
        if (!OperadorasDaRecuperacao.AceitaArquivo(esperada))
            return LeituraDeDemonstrativo.Falha($"A {OperadorasDaRecuperacao.Nome(esperada)} ainda não tem importação: use \"Digitar do demonstrativo\".");
        if (conteudo is null || conteudo.Length == 0)
            return LeituraDeDemonstrativo.Falha("O arquivo está vazio.");
        if (conteudo.Length > TamanhoMaximo)
            return LeituraDeDemonstrativo.Falha("O arquivo passa de 20 MB: não parece um demonstrativo.");

        var inicio = Encoding.Latin1.GetString(conteudo, 0, Math.Min(conteudo.Length, 512)).TrimStart('﻿', 'ï', '»', '¿', ' ', '\r', '\n', '\t');
        if (inicio.StartsWith("OFXHEADER", StringComparison.OrdinalIgnoreCase) || inicio.Contains("<OFX>", StringComparison.OrdinalIgnoreCase))
            return LeituraDeDemonstrativo.Falha("Este é um extrato bancário (OFX), não um demonstrativo da operadora. O extrato é conciliado no Financeiro.");
        if (inicio.StartsWith("%PDF", StringComparison.Ordinal))
            return LeituraDeDemonstrativo.Falha("PDF não é lido: baixe o demonstrativo em XML ou planilha, ou digite os valores.");

        var leitura = inicio.StartsWith('<')
            ? LerTiss(nomeArquivo, conteudo)
            : LerPlanilha(nomeArquivo, conteudo, esperada);

        if (leitura.Demonstrativo is { Operadora: { } dela } d && dela != esperada)
            return LeituraDeDemonstrativo.Falha(
                $"Este demonstrativo é da {OperadorasDaRecuperacao.Nome(dela)} (registro ANS {d.RegistroAns}), não da {OperadorasDaRecuperacao.Nome(esperada)}.");
        if (leitura.Demonstrativo is { RegistroAns: { } reg, Operadora: null })
            return LeituraDeDemonstrativo.Falha($"O registro ANS {reg} do arquivo não é de nenhuma das quatro operadoras da recuperação.");
        return leitura;
    }

    // ------------------------------------------------------------------ XML TISS

    public static LeituraDeDemonstrativo LerTiss(string nomeArquivo, byte[] conteudo)
    {
        XDocument doc;
        try
        {
            var config = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = TamanhoMaximo * 2L };
            using var ms = new MemoryStream(conteudo, writable: false);
            using var leitor = XmlReader.Create(ms, config);
            doc = XDocument.Load(leitor);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException or DecoderFallbackException)
        {
            return LeituraDeDemonstrativo.Falha($"O arquivo não é um XML legível: {ex.Message}");
        }

        if (doc.Root is null || doc.Root.Name.LocalName != "mensagemTISS")
            return LeituraDeDemonstrativo.Falha("O XML não é uma mensagem TISS (falta a raiz <mensagemTISS>).");

        var analises = Todos(doc.Root, "demonstrativoAnaliseConta").ToList();
        var pagamentos = Todos(doc.Root, "demonstrativoPagamento").ToList();
        if (analises.Count == 0 && pagamentos.Count == 0)
            return LeituraDeDemonstrativo.Falha("A mensagem TISS não traz demonstrativo de análise de conta nem de pagamento (é outro tipo de transação).");

        var avisos = new List<string>();
        var itens = new List<ItemDoDemonstrativo>();
        var primeiro = (analises.Count > 0 ? analises[0] : pagamentos[0]);
        var cab = Filho(primeiro, "cabecalhoDemonstrativo");
        var registro = Texto(cab, "registroANS") ?? Texto(Filho(Filho(doc.Root, "cabecalho"), "origem"), "registroANS");
        var numero = Texto(cab, "numeroDemonstrativo");
        var emissao = Data(Texto(cab, "dataEmissao"));

        foreach (var analise in analises) LerAnalise(analise, itens, avisos);
        foreach (var pagamento in pagamentos) LerPagamento(pagamento, itens, avisos);

        if (itens.Count == 0) avisos.Add("Nenhuma guia individual no arquivo: só totais, que não viram vínculo por guia.");

        var formato = analises.Count > 0 ? FormatoDoDemonstrativo.TissAnaliseDeConta : FormatoDoDemonstrativo.TissPagamento;
        return new LeituraDeDemonstrativo(new DemonstrativoLido(
            nomeArquivo, formato, registro, OperadorasDaRecuperacao.DoRegistroAns(registro), numero, emissao,
            LayoutConfirmado: false, itens, avisos), null);
    }

    private static void LerAnalise(XElement analise, List<ItemDoDemonstrativo> itens, List<string> avisos)
    {
        foreach (var protocolo in Todos(analise, "dadosProtocolo"))
        {
            var lote = Texto(protocolo, "numeroLotePrestador");
            var numeroProtocolo = Texto(protocolo, "numeroProtocolo");
            // Glosa do PROTOCOLO não é glosa de cada guia: marcar todas seria inventar.
            var glosaDoProtocolo = Filho(protocolo, "GlosaProtocolo") ?? Filho(protocolo, "glosaProtocolo");
            if (glosaDoProtocolo is not null)
            {
                var cods = Todos(glosaDoProtocolo, "codigoGlosa").Select(e => e.Value.Trim()).Where(v => v.Length > 0).Distinct();
                avisos.Add($"Protocolo {numeroProtocolo ?? "?"} (lote {lote ?? "?"}) tem glosa do protocolo inteiro ({string.Join(", ", cods)}): confira com a operadora; não foi marcada guia a guia.");
            }

            foreach (var guia in Filhos(protocolo, "relacaoGuias"))
            {
                var codigos = Todos(guia, "codigoGlosa").Concat(Todos(guia, "tipoGlosa"))
                    .Select(e => e.Value.Trim()).Where(v => v.Length > 0).Distinct().ToList();
                itens.Add(new ItemDoDemonstrativo(
                    Texto(guia, "numeroGuiaPrestador"), Texto(guia, "numeroGuiaOperadora"), Texto(guia, "numeroCarteira"),
                    Data(Texto(guia, "dataInicioFat")), lote, numeroProtocolo,
                    Valor(Texto(guia, "valorInformadoGuia")), Valor(Texto(guia, "valorLiberadoGuia")), Valor(Texto(guia, "valorGlosaGuia")),
                    codigos, DataPagamento: null, Situacao: Texto(guia, "situacaoGuia")));
            }
        }
    }

    private static void LerPagamento(XElement pagamento, List<ItemDoDemonstrativo> itens, List<string> avisos)
    {
        foreach (var porData in Todos(pagamento, "pagamentosPorData"))
        {
            var dataPagamento = Data(Texto(Filho(porData, "dadosPagamento"), "dataPagamento"));
            foreach (var protocolo in Todos(porData, "relacaoProtocolos"))
            {
                var lote = Texto(protocolo, "numeroLote");
                var numeroProtocolo = Texto(protocolo, "numeroProtocolo");
                var guias = Filhos(protocolo, "guiasDoLote").ToList();
                if (guias.Count == 0)
                {
                    avisos.Add($"Protocolo {numeroProtocolo ?? "?"} (lote {lote ?? "?"}): {TextoDaRecuperacao.DinheiroOuNaoApurado(Valor(Texto(protocolo, "valorLiberado")))} liberado sem detalhe por guia.");
                    continue;
                }
                foreach (var guia in guias)
                {
                    var glosa = Valor(Texto(guia, "valorGlosaGuia"));
                    itens.Add(new ItemDoDemonstrativo(
                        Texto(guia, "numeroGuiaPrestador"), Texto(guia, "numeroGuiaOperadora"), Carteira: null,
                        DataAtendimento: null, lote, numeroProtocolo,
                        Valor(Texto(guia, "valorProcessadoGuia")), Valor(Texto(guia, "valorLiberadoGuia")), glosa,
                        [], dataPagamento, Situacao: Texto(guia, "tipoPagamento") == "2" ? "pagamento de recurso" : null));
                }
            }

            foreach (var dc in Todos(porData, "debitosCreditos"))
            {
                var indicador = Texto(dc, "indicador") == "1" ? "Débito" : "Crédito";
                avisos.Add($"{indicador} de {TextoDaRecuperacao.DinheiroOuNaoApurado(Valor(Texto(dc, "valorDbCr")))} em {TextoDaRecuperacao.Data(dataPagamento)} ({Texto(dc, "descricaoDbCr") ?? "sem descrição"}): não pertence a uma guia.");
            }
        }

        foreach (var dc in Todos(pagamento, "debitosCreditosDemonstrativo"))
        {
            var indicador = Texto(dc, "indicador") == "1" ? "Débito" : "Crédito";
            avisos.Add($"{indicador} de {TextoDaRecuperacao.DinheiroOuNaoApurado(Valor(Texto(dc, "valorDbCr")))} no demonstrativo ({Texto(dc, "descricaoDbCr") ?? "sem descrição"}): não pertence a uma guia.");
        }
    }

    private static IEnumerable<XElement> Todos(XElement? pai, string nome)
        => pai?.Descendants().Where(e => e.Name.LocalName == nome) ?? [];

    private static IEnumerable<XElement> Filhos(XElement? pai, string nome)
        => pai?.Elements().Where(e => e.Name.LocalName == nome) ?? [];

    private static XElement? Filho(XElement? pai, string nome)
        => pai?.Elements().FirstOrDefault(e => e.Name.LocalName == nome);

    private static string? Texto(XElement? pai, string nome)
        => Filho(pai, nome)?.Value.Trim() is { Length: > 0 } v ? v : null;

    // ------------------------------------------------------------------ Planilha

    private static readonly Dictionary<string, string> Apelidos = new()
    {
        ["numeroguiaprestador"] = "guia", ["guiaprestador"] = "guia", ["guiadoprestador"] = "guia", ["guia"] = "guia",
        ["numeroguia"] = "guia", ["nguia"] = "guia", ["noguia"] = "guia", ["numerodaguia"] = "guia",
        ["numeroguiaoperadora"] = "guiaOperadora", ["guiaoperadora"] = "guiaOperadora", ["guiadaoperadora"] = "guiaOperadora",
        ["carteira"] = "carteira", ["numerocarteira"] = "carteira", ["carteirinha"] = "carteira", ["matricula"] = "carteira",
        ["codigobeneficiario"] = "carteira", ["numerodacarteira"] = "carteira",
        ["dataatendimento"] = "data", ["datarealizacao"] = "data", ["dataexecucao"] = "data", ["datadoatendimento"] = "data", ["data"] = "data",
        ["valorinformado"] = "informado", ["valorapresentado"] = "informado", ["valorcobrado"] = "informado",
        ["valorliberado"] = "liberado", ["valorpago"] = "liberado", ["valoraprovado"] = "liberado", ["valorliquido"] = "liberado",
        ["valorglosa"] = "glosa", ["valorglosado"] = "glosa", ["glosa"] = "glosa",
        ["codigoglosa"] = "codigoGlosa", ["motivoglosa"] = "codigoGlosa", ["codigodaglosa"] = "codigoGlosa",
        ["datapagamento"] = "pagamento", ["datacredito"] = "pagamento", ["previsaopagamento"] = "pagamento", ["datadopagamento"] = "pagamento",
        ["lote"] = "lote", ["numerolote"] = "lote", ["numerodolote"] = "lote",
        ["protocolo"] = "protocolo", ["numeroprotocolo"] = "protocolo",
        ["situacao"] = "situacao", ["status"] = "situacao"
    };

    public static LeituraDeDemonstrativo LerPlanilha(string nomeArquivo, byte[] conteudo, OperadoraRecuperacao operadora)
    {
        var texto = Decodificar(conteudo);
        var linhas = texto.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
        if (linhas.Count < 2) return LeituraDeDemonstrativo.Falha("A planilha precisa de um cabeçalho e ao menos uma linha.");

        var separador = new[] { ';', '\t', ',' }.OrderByDescending(s => Dividir(linhas[0], s).Count).First();
        var cabecalho = Dividir(linhas[0], separador).Select(c => OperadorasDaRecuperacao.Normalizar(c)).ToList();
        var coluna = new Dictionary<string, int>();
        for (var i = 0; i < cabecalho.Count; i++)
            if (Apelidos.TryGetValue(cabecalho[i], out var campo) && !coluna.ContainsKey(campo)) coluna[campo] = i;

        var temChave = coluna.ContainsKey("guia") || coluna.ContainsKey("guiaOperadora") || (coluna.ContainsKey("carteira") && coluna.ContainsKey("data"));
        var temValor = coluna.ContainsKey("liberado") || coluna.ContainsKey("glosa") || coluna.ContainsKey("codigoGlosa") || coluna.ContainsKey("informado");
        if (!temChave || !temValor)
            return LeituraDeDemonstrativo.Falha(
                "Não reconheci as colunas de um demonstrativo: são precisas a guia (ou carteira + data) e algum valor (liberado, pago ou glosa). " +
                "Se o arquivo é mesmo o demonstrativo, mande um exemplo sem dados de paciente para ajustarmos o leitor.");

        var itens = new List<ItemDoDemonstrativo>();
        var avisos = new List<string>();
        for (var n = 1; n < linhas.Count; n++)
        {
            var c = Dividir(linhas[n], separador);
            string? Campo(string nome) => coluna.TryGetValue(nome, out var i) && i < c.Count && c[i].Trim().Length > 0 ? c[i].Trim() : null;
            var item = new ItemDoDemonstrativo(
                Campo("guia"), Campo("guiaOperadora"), Campo("carteira"), Data(Campo("data")), Campo("lote"), Campo("protocolo"),
                Valor(Campo("informado")), Valor(Campo("liberado")), Valor(Campo("glosa")),
                Campo("codigoGlosa") is { } g ? g.Split(['/', '|', ' '], StringSplitOptions.RemoveEmptyEntries) : [],
                Data(Campo("pagamento")), Campo("situacao"));
            if ((item.NumeroGuiaPrestador is null && item.NumeroGuiaOperadora is null && item.Carteira is null)
                || OperadorasDaRecuperacao.Normalizar(item.NumeroGuiaPrestador ?? string.Empty) is "total" or "totais" or "totalgeral")
            {
                avisos.Add($"Linha {n + 1} sem guia nem carteira: ignorada (pode ser um total).");
                continue;
            }
            itens.Add(item);
        }

        avisos.Insert(0, $"Planilha lida pelas colunas reconhecidas ({string.Join(", ", coluna.Keys)}). O layout da {OperadorasDaRecuperacao.Nome(operadora)} ainda não foi confirmado com um arquivo real.");
        return new LeituraDeDemonstrativo(new DemonstrativoLido(
            nomeArquivo, FormatoDoDemonstrativo.Planilha, RegistroAns: null, Operadora: null, Numero: null, DataEmissao: null,
            LayoutConfirmado: false, itens, avisos), null);
    }

    private static string Decodificar(byte[] conteudo)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(conteudo).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            // Portais antigos exportam em ISO-8859-1.
            return Encoding.Latin1.GetString(conteudo);
        }
    }

    internal static List<string> Dividir(string linha, char separador)
    {
        var campos = new List<string>();
        var sb = new StringBuilder();
        var aspas = false;
        for (var i = 0; i < linha.Length; i++)
        {
            var ch = linha[i];
            if (ch == '"')
            {
                if (aspas && i + 1 < linha.Length && linha[i + 1] == '"') { sb.Append('"'); i++; }
                else aspas = !aspas;
            }
            else if (ch == separador && !aspas) { campos.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        campos.Add(sb.ToString());
        return campos;
    }

    // ------------------------------------------------------------------ Valores

    /// <summary>"1.234,56", "R$ 1234,56" ou "1234.56" (TISS). Ilegível = null, nunca zero.</summary>
    public static decimal? Valor(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase).Replace(" ", string.Empty).Replace(" ", string.Empty);
        if (t.Contains(',')) t = t.Replace(".", string.Empty).Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static DateOnly? Data(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Trim();
        if (t.Length > 10) t = t[..10];
        return DateOnly.TryParseExact(t, ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "yyyyMMdd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}
