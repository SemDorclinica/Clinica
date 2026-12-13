namespace Clinica.Application.CentroDeComando;

/// <summary>De onde veio o demonstrativo.</summary>
public enum FormatoDoDemonstrativo
{
    /// <summary>XML TISS, demonstrativo de análise de conta (o que a operadora aceitou e glosou).</summary>
    TissAnaliseDeConta,
    /// <summary>XML TISS, demonstrativo de pagamento (quanto e quando vai pagar).</summary>
    TissPagamento,
    /// <summary>Planilha exportada do portal (APS da Saúde Petrobras, SulAmérica).</summary>
    Planilha,
    /// <summary>Digitado pela gerente a partir do demonstrativo em papel ou PDF (Unimed).</summary>
    Manual
}

/// <summary>
/// Uma guia como o demonstrativo da operadora a descreve. Tudo opcional: cada operadora manda
/// um pedaço, e o que não veio fica null — nunca zero.
/// </summary>
public sealed record ItemDoDemonstrativo(
    string? NumeroGuiaPrestador,
    string? NumeroGuiaOperadora,
    string? Carteira,
    DateOnly? DataAtendimento,
    string? NumeroLote,
    string? Protocolo,
    decimal? ValorInformado,
    decimal? ValorLiberado,
    decimal? ValorGlosa,
    IReadOnlyList<string> CodigosGlosa,
    DateOnly? DataPagamento,
    string? Situacao)
{
    /// <summary>O demonstrativo aponta glosa nesta guia (código ou valor glosado).</summary>
    public bool TemGlosa => CodigosGlosa.Count > 0 || ValorGlosa is > 0m;

    /// <summary>Como a guia aparece para a gerente: o número que o arquivo trouxe.</summary>
    public string Rotulo => NumeroGuiaPrestador ?? NumeroGuiaOperadora
        ?? (Carteira is not null ? $"carteira {Carteira}" : "guia sem número");
}

/// <summary>Um demonstrativo lido. Lido NÃO quer dizer aplicado: nada disto toca o banco.</summary>
/// <param name="LayoutConfirmado">False enquanto nenhum arquivo real da operadora validou o leitor.</param>
/// <param name="Avisos">O que o arquivo diz e não pode virar vínculo por guia (glosa de protocolo, débitos, protocolos sem guia).</param>
public sealed record DemonstrativoLido(
    string Arquivo,
    FormatoDoDemonstrativo Formato,
    string? RegistroAns,
    OperadoraRecuperacao? Operadora,
    string? Numero,
    DateOnly? DataEmissao,
    bool LayoutConfirmado,
    IReadOnlyList<ItemDoDemonstrativo> Itens,
    IReadOnlyList<string> Avisos)
{
    public string Fonte => Formato switch
    {
        FormatoDoDemonstrativo.TissAnaliseDeConta => $"análise de conta {Numero ?? Arquivo}",
        FormatoDoDemonstrativo.TissPagamento => $"demonstrativo de pagamento {Numero ?? Arquivo}",
        FormatoDoDemonstrativo.Planilha => $"planilha {Arquivo}",
        _ => "lançamento manual"
    };
}

/// <summary>O resultado da leitura: o demonstrativo, ou a frase que diz por que não deu.</summary>
public sealed record LeituraDeDemonstrativo(DemonstrativoLido? Demonstrativo, string? Erro)
{
    public static LeituraDeDemonstrativo Falha(string erro) => new(null, erro);
}
