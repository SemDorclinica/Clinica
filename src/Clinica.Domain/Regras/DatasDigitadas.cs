namespace Clinica.Domain.Regras;

/// <summary>
/// Conferência única das datas que a clínica digita (Homologação 11/12/2026: B2, B3, B7, B9,
/// B10, B11, B12, A6, A11, A23, A24 e o R33-B1 da Recepção).
/// <para>
/// O que a homologação achou: um campo de data apagado chega ao serviço como 01/01/0001
/// (o <c>default</c> de DateOnly/DateTime) e era gravado; anos digitados errados (2001 em vez
/// de 2026, 2030, 2099) também. A guia some dos filtros, o tempo médio de baixa fica negativo,
/// a glosa nasce com prazo vencido e o pacote nasce expirado.
/// </para>
/// <para>
/// Regra: toda data digitada é obrigatória, nunca antes de <see cref="AnoMinimo"/> e, salvo
/// quando o campo é de agenda/vencimento, nunca no futuro. Os serviços chamam
/// <see cref="Exigir(DateOnly?, string, DateOnly, bool, DateOnly?, string?)"/>, que lança
/// <see cref="DataDigitadaInvalidaException"/> com a frase pronta para a tela — assim vale para
/// todas as portas (Blazor, WPF e lote), não só para o formulário que lembrou de conferir.
/// </para>
/// </summary>
public static class DatasDigitadas
{
    /// <summary>Nenhuma data de movimento da clínica é anterior a 2000.</summary>
    public const int AnoMinimo = 2000;

    /// <summary>Datas que podem ser futuras (vencimento, validade) não passam de tantos anos à frente.</summary>
    public const int AnosFuturosMaximo = 5;

    /// <summary>O texto de quem não tem data mostrável: nula, 01/01/0001 ou derivada dela (NOVO-2).</summary>
    public const string SemData = "sem data";

    /// <summary>
    /// A data é MOSTRÁVEL? Nula ou anterior a <see cref="AnoMinimo"/> não é: é o <c>default</c> gravado
    /// por um campo apagado, ou uma conta feita sobre ele ("venceu em 30/06/0001" = 01/01/0001 + 180 dias,
    /// NOVO-2 da homologação da Recepção, dez/2026). Quem mostra pergunta aqui.
    /// </summary>
    public static bool Mostravel(DateOnly? data) => data is { } d && d.Year >= AnoMinimo;

    /// <summary>"dd/MM/yyyy" — ou <see cref="SemData"/> quando a data não é <see cref="Mostravel"/>.</summary>
    public static string NaTela(DateOnly? data)
        => Mostravel(data) ? data!.Value.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : SemData;

    /// <summary>
    /// Devolve a frase de recusa, ou null quando a data serve.
    /// </summary>
    /// <param name="data">O que veio da tela (null ou 01/01/0001 = campo vazio).</param>
    /// <param name="campo">Nome do campo com artigo, minúsculo: "a data da baixa".</param>
    /// <param name="hoje">Hoje no fuso da clínica.</param>
    /// <param name="aceitaFuturo">Verdadeiro para vencimento/validade; falso para o que já aconteceu.</param>
    /// <param name="naoAntesDe">Data mínima de negócio (ex.: o atendimento, a venda, o envio do lote).</param>
    /// <param name="nomeDoLimite">Como a frase chama o limite: "o atendimento", "a venda".</param>
    public static string? Conferir(DateOnly? data, string campo, DateOnly hoje,
        bool aceitaFuturo = false, DateOnly? naoAntesDe = null, string? nomeDoLimite = null)
    {
        var Campo = Maiuscula(campo);
        if (data is not { } d || d == default)
            return $"Informe {campo}.";
        if (d.Year < AnoMinimo)
            return $"{Campo} ({d:dd/MM/yyyy}) está com o ano errado: confira o ano digitado.";
        if (!aceitaFuturo && d > hoje)
            return $"{Campo} ({d:dd/MM/yyyy}) não pode ser no futuro.";
        if (aceitaFuturo && d > hoje.AddYears(AnosFuturosMaximo))
            return $"{Campo} ({d:dd/MM/yyyy}) está a mais de {AnosFuturosMaximo} anos daqui: confira o ano digitado.";
        if (naoAntesDe is { } min && min != default && d < min)
            return $"{Campo} ({d:dd/MM/yyyy}) é antes d{ArtigoDe(nomeDoLimite)} ({min:dd/MM/yyyy}).";
        return null;
    }

    /// <inheritdoc cref="Conferir(DateOnly?, string, DateOnly, bool, DateOnly?, string?)"/>
    public static string? Conferir(DateTime? data, string campo, DateOnly hoje,
        bool aceitaFuturo = false, DateOnly? naoAntesDe = null, string? nomeDoLimite = null)
        => Conferir(data is { } d && d != default ? DateOnly.FromDateTime(d) : null, campo, hoje,
            aceitaFuturo, naoAntesDe, nomeDoLimite);

    /// <summary>Como <see cref="Conferir(DateOnly?, string, DateOnly, bool, DateOnly?, string?)"/>, mas lança a recusa.</summary>
    public static void Exigir(DateOnly? data, string campo, DateOnly hoje,
        bool aceitaFuturo = false, DateOnly? naoAntesDe = null, string? nomeDoLimite = null)
    {
        var erro = Conferir(data, campo, hoje, aceitaFuturo, naoAntesDe, nomeDoLimite);
        if (erro is not null) throw new DataDigitadaInvalidaException(erro);
    }

    /// <inheritdoc cref="Exigir(DateOnly?, string, DateOnly, bool, DateOnly?, string?)"/>
    public static void Exigir(DateTime? data, string campo, DateOnly hoje,
        bool aceitaFuturo = false, DateOnly? naoAntesDe = null, string? nomeDoLimite = null)
    {
        var erro = Conferir(data, campo, hoje, aceitaFuturo, naoAntesDe, nomeDoLimite);
        if (erro is not null) throw new DataDigitadaInvalidaException(erro);
    }

    /// <summary>
    /// Período de consulta (relatórios, filtros): as duas pontas preenchidas, ano a partir de
    /// 2000, no máximo 5 anos à frente, e o fim depois do começo (A7, D58).
    /// </summary>
    public static string? ConferirPeriodo(DateOnly? de, DateOnly? ate, DateOnly hoje)
        => Conferir(de, "a data inicial (De)", hoje, aceitaFuturo: true)
           ?? Conferir(ate, "a data final (Até)", hoje, aceitaFuturo: true)
           ?? (ate < de ? $"A data final (Até) ({ate:dd/MM/yyyy}) é antes da inicial (De) ({de:dd/MM/yyyy})." : null);

    /// <summary>
    /// Ano mínimo de uma data CLÍNICA quando a ficha não tem o nascimento: a vida do paciente
    /// começa antes de <see cref="AnoMinimo"/> (alergia desde a infância, exame antigo).
    /// </summary>
    public const int AnoMinimoClinico = 1900;

    /// <summary>
    /// Data da vida do PACIENTE (medida, exame, alergia, problema, prescrição, execução, atestado):
    /// o piso é o nascimento — não o ano 2000 das datas de movimento da clínica. Homologação
    /// 11/12/2026 (Clínico R1-A6, R1-A7, R1-A8, R1-A10, R5-A4, R1-A16): "01/01/1900" para quem
    /// nasceu em 1980 e "2099" eram gravados, ou recusados com o genérico "Confira os dados
    /// informados.". A frase diz o campo e o que corrigir.
    /// </summary>
    /// <param name="nascimento">Nascimento do paciente; null quando a ficha não tem.</param>
    /// <param name="aceitaFuturo">Verdadeiro só para o que pode começar adiante (início do atestado).</param>
    public static string? ConferirClinica(DateOnly? data, string campo, DateOnly hoje, DateOnly? nascimento,
        bool aceitaFuturo = false, DateOnly? naoAntesDe = null, string? nomeDoLimite = null)
    {
        var Campo = Maiuscula(campo);
        if (data is not { } d || d == default)
            return $"Informe {campo}.";
        if (d.Year < AnoMinimoClinico)
            return $"{Campo} ({d:dd/MM/yyyy}) está com o ano errado: confira o ano digitado.";
        if (nascimento is { } nasc && nasc != default && d < nasc)
            return $"{Campo} ({d:dd/MM/yyyy}) é antes do nascimento do paciente ({nasc:dd/MM/yyyy}): confira o ano digitado.";
        if (!aceitaFuturo && d > hoje)
            return $"{Campo} ({d:dd/MM/yyyy}) não pode ser no futuro.";
        if (aceitaFuturo && d > hoje.AddYears(AnosFuturosMaximo))
            return $"{Campo} ({d:dd/MM/yyyy}) está a mais de {AnosFuturosMaximo} anos daqui: confira o ano digitado.";
        if (naoAntesDe is { } min && min != default && d < min)
            return $"{Campo} ({d:dd/MM/yyyy}) é antes d{ArtigoDe(nomeDoLimite)} ({min:dd/MM/yyyy}).";
        return null;
    }

    /// <summary>Como <see cref="ConferirClinica"/>, mas lança a recusa.</summary>
    public static void ExigirClinica(DateOnly? data, string campo, DateOnly hoje, DateOnly? nascimento,
        bool aceitaFuturo = false, DateOnly? naoAntesDe = null, string? nomeDoLimite = null)
    {
        var erro = ConferirClinica(data, campo, hoje, nascimento, aceitaFuturo, naoAntesDe, nomeDoLimite);
        if (erro is not null) throw new DataDigitadaInvalidaException(erro);
    }

    private static string ArtigoDe(string? limite)
    {
        if (string.IsNullOrWhiteSpace(limite)) return "a data mínima";
        // "o atendimento" → "do atendimento"; "a venda" → "da venda".
        return limite.StartsWith("o ") ? "o " + limite[2..]
             : limite.StartsWith("a ") ? "a " + limite[2..]
             : "e " + limite;
    }

    private static string Maiuscula(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>Data digitada recusada; a mensagem já é a frase para a tela.</summary>
public sealed class DataDigitadaInvalidaException(string mensagem) : InvalidOperationException(mensagem);
