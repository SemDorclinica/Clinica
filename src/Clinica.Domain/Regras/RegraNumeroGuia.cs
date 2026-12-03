using System.Text.RegularExpressions;

namespace Clinica.Domain.Regras;

/// <summary>
/// O número da guia confere com o que o convênio emite? (parcela 45)
///
/// Por que isto é uma regra de DOMÍNIO e não uma máscara de tela
/// -------------------------------------------------------------
/// A baixa acontece em quatro portas — a tela de baixa do faturamento, a baixa em lote do
/// painel e a rodada de pendências, esta em duas telas (o formulário do painel e a janela
/// bloqueante da abertura do app) — e a validação vale nas quatro. O Gerente não tem porta
/// própria: dá baixa por essas mesmas telas. Uma
/// máscara no <c>TextBox</c> cobre a primeira e deixa as outras três passarem, que é o
/// mesmo defeito recorrente do projeto (capacidade que existe numa porta só) vestido de
/// validação. Por isso quem recusa é <c>FaturamentoService.DarBaixaAsync</c>, no caminho
/// único por onde toda baixa passa; a tela usa a MESMA regra para avisar antes do clique,
/// que é a segunda barreira do projeto — a de cima explica, a de baixo impede.
///
/// O que a regra NÃO faz, por padrão: conferir tamanho, dígito verificador ou prefixo. Cada
/// operadora tem o seu, eles mudam sem aviso, e uma regra apertada demais recusaria guia
/// legítima — que é pior do que aceitar uma errada, porque trava o faturamento do dia.
///
/// A exceção é o formato que a clínica CONFIRMOU com a GRD da própria operadora (dez/2026): a
/// conferência das GRDs da Amil e da SulAmérica com o banco achou dez senhas digitadas errado
/// ("C0…" com zero, dígito faltando, dígito sobrando), e todas tinham passado. Para essas duas
/// o formato é exato (<see cref="FormatoNumeroGuia.SenhaAmil"/> e
/// <see cref="FormatoNumeroGuia.SulAmerica"/>), e a válvula continua sendo o cadastro do
/// convênio: se a operadora mudar a numeração, a clínica troca o formato em Configurações.
/// </summary>
public static class RegraNumeroGuia
{
    /// <summary>
    /// Formato que um convênio EMBUTIDO usa, e que a migration semeia no catálogo.
    ///
    /// Serve de semente, não de verdade permanente: a partir do primeiro salvamento quem
    /// manda é o que está no cadastro do convênio (<c>ConvenioCadastro.FormatoNumeroGuia</c>),
    /// porque a operadora pode mudar a numeração sem pedir licença ao nosso release.
    /// </summary>
    public static FormatoNumeroGuia PadraoDaFamilia(Convenio familia) => familia switch
    {
        // A Unimed numera a guia só com dígitos.
        Convenio.UnimedPadrao => FormatoNumeroGuia.SomenteNumeros,
        Convenio.UnimedIntercambio => FormatoNumeroGuia.SomenteNumeros,

        // Petrobras e Amil misturam letra e número. Na Amil o "letras e números" GRAVADO vira,
        // na conferência, a senha CO/TR + 13 dígitos (FormatoEfetivo, dez/2026) — o banco nunca
        // recebe o valor novo, para não derrubar o app de versão anterior que o leia.
        Convenio.Petrobras => FormatoNumeroGuia.Alfanumerico,
        Convenio.Amil => FormatoNumeroGuia.Alfanumerico,

        // Personalizado é o convênio que a clínica cadastrou (Sul América entrou por
        // aqui). Não se chuta formato para operadora que o sistema não conhece: a clínica
        // marca em Configurações, e até lá aceita o que vier.
        _ => FormatoNumeroGuia.SemValidacao
    };

    /// <summary>
    /// O formato que VALE na baixa, a partir do que está gravado no cadastro (dez/2026).
    ///
    /// Os formatos exatos da Amil e da SulAmérica não são gravados (ver o aviso no enum): são
    /// deduzidos daqui, e SÓ de "Letras e números". A válvula é o cadastro, e é a mesma nas duas:
    /// "Sem validação" desliga a conferência — o rótulo promete isso, e a operadora pode mudar a
    /// numeração sem pedir licença ao nosso release. (A SulAmérica nasceu deduzindo também de
    /// "Sem validação", e aí não havia como desligar: a única saída era "Somente números", que
    /// troca uma recusa por outra.) "Somente números" continua valendo como está escrito.
    /// </summary>
    public static FormatoNumeroGuia FormatoEfetivo(FormatoNumeroGuia gravado, Convenio familia, string? codigo, string? nome)
    {
        if (familia == Convenio.Amil)
            return gravado == FormatoNumeroGuia.Alfanumerico ? FormatoNumeroGuia.SenhaAmil : gravado;
        if (gravado == FormatoNumeroGuia.Alfanumerico && (PareceSulAmerica(nome) || PareceSulAmerica(codigo)))
            return FormatoNumeroGuia.SulAmerica;
        return gravado;
    }

    /// <summary>
    /// O valor que pode ir ao banco: os formatos derivados voltam ao que os produz. É a rede de
    /// quem gravar sem passar pela tela (o conversor do EF a usa) — o seletor de Configurações já
    /// só oferece os <see cref="Gravavel"/>.
    /// </summary>
    public static FormatoNumeroGuia ParaGravar(FormatoNumeroGuia formato) => formato switch
    {
        FormatoNumeroGuia.SenhaAmil or FormatoNumeroGuia.SulAmerica => FormatoNumeroGuia.Alfanumerico,
        _ => formato
    };

    /// <summary>Os formatos que a clínica escolhe no cadastro (os derivados não são opção).</summary>
    public static bool Gravavel(FormatoNumeroGuia formato) => ParaGravar(formato) == formato;

    /// <summary>
    /// A frase do cadastro do convênio quando o formato gravado é LIDO de outro jeito na baixa
    /// (nula = vale o que está escrito). Sem ela, "Letras e números" na Amil esconderia que a
    /// baixa confere a senha inteira.
    /// </summary>
    public static string? DicaDoCadastro(FormatoNumeroGuia gravado, Convenio familia, string? codigo, string? nome)
        => FormatoEfetivo(gravado, familia, codigo, nome) switch
        {
            FormatoNumeroGuia.SenhaAmil =>
                $"Na Amil, \"Letras e números\" confere a senha inteira: CO ou TR e {DigitosDaSenhaAmil} números. Para não conferir, escolha \"Sem validação\".",
            FormatoNumeroGuia.SulAmerica =>
                $"Na SulAmérica a baixa confere a senha da acupuntura ({DigitosDaSenhaSulAmerica} números, começando com 50); na consulta, só a pontuação. Para não conferir, escolha \"Sem validação\".",
            _ => null
        };

    /// <summary>"Sul América", "SulAmérica", "SULAMERICA SAUDE"… — sem acento, sem espaço, sem caixa.</summary>
    private static bool PareceSulAmerica(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return false;
        var semAcento = new string(texto.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => char.IsLetterOrDigit(c) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .ToArray());
        return semAcento.Contains("sulamerica", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly Regex SenhaAmilValida = new(@"^(CO|TR)\d{13}$", RegexOptions.CultureInvariant);
    private static readonly Regex SenhaAmilComZero = new(@"^C0\d{13}$", RegexOptions.CultureInvariant);
    private static readonly Regex SenhaSulAmericaValida = new(@"^50\d{8}$", RegexOptions.CultureInvariant);

    /// <summary>Quantos dígitos a senha da Amil tem depois do CO/TR.</summary>
    public const int DigitosDaSenhaAmil = 13;

    /// <summary>Quantos dígitos a senha da SulAmérica tem, contando o 50 do começo.</summary>
    public const int DigitosDaSenhaSulAmerica = 10;

    /// <summary>
    /// O número como ele deve ser GRAVADO, e o aviso de quando foi corrigido (nulo = não mexeu).
    ///
    /// Só a Amil é corrigida, e só num caso: "C0" + 13 dígitos vira "CO" + 13 dígitos. É o
    /// único erro em que a intenção é inequívoca — não existe senha da Amil começando com C-zero,
    /// e o zero e o O são vizinhos no teclado e iguais na fonte do portal. Dígito a mais ou a
    /// menos NÃO se corrige: não há como saber qual sobrou ou faltou, e chutar grava uma senha
    /// que existe e é de outro atendimento.
    /// </summary>
    public static NumeroDaGuiaNormalizado Normalizar(string? numero, FormatoNumeroGuia formato)
    {
        var valor = (numero ?? string.Empty).Trim();
        if (valor.Length == 0) return new(null, null);
        if (formato != FormatoNumeroGuia.SenhaAmil) return new(valor, null);

        // Espaço no meio e minúscula são cópia do papel, não outra senha.
        var limpo = string.Concat(valor.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        if (SenhaAmilComZero.IsMatch(limpo))
            return new("CO" + limpo[2..],
                $"A senha começava com C-zero (\"{limpo[..2]}\"); foi corrigida para CO, com a letra O, que é como a Amil emite.");
        return new(limpo, null);
    }

    /// <summary>
    /// Critica o número digitado. Devolve a frase a mostrar, ou <c>null</c> quando passa.
    ///
    /// Número EM BRANCO passa em qualquer formato: "ainda não tenho o número" é uma
    /// resposta legítima na baixa em lote e na rodada de pendências, e é a tela de baixa do
    /// faturamento que exige o preenchimento. Quem valida forma não decide obrigatoriedade.
    ///
    /// O <paramref name="tipo"/> só pesa na SulAmérica (a acupuntura tem senha, a consulta não).
    /// A crítica é feita sobre o número JÁ normalizado (<see cref="Normalizar"/>): o "C0" que a
    /// baixa corrige sozinha não é recusado.
    /// </summary>
    public static string? Criticar(string? numero, FormatoNumeroGuia formato, TipoCodigo? tipo = null)
    {
        var valor = Normalizar(numero, formato).Valor ?? string.Empty;
        if (valor.Length == 0) return null;

        return formato switch
        {
            FormatoNumeroGuia.SomenteNumeros when !valor.All(char.IsDigit) =>
                "Este convênio numera a guia só com números. Confira se não trocou um zero "
                + "por \"O\" — o sistema da operadora recusa, e o erro só apareceria no retorno.",

            // Alfanumérico aceita letra e dígito, e recusa o resto: ponto, barra e espaço
            // são separadores que a pessoa copia do papel junto do número, e a operadora
            // não os reconhece. Esta arma cobre também o número que é só pontuação
            // ("----"), que passaria por qualquer checagem de "tem letra ou dígito".
            FormatoNumeroGuia.Alfanumerico when !valor.All(char.IsLetterOrDigit) =>
                SemPontuacao,

            FormatoNumeroGuia.SenhaAmil => CriticaDaSenhaAmil(valor),
            FormatoNumeroGuia.SulAmerica => CriticaDaSulAmerica(valor, tipo),

            _ => null
        };
    }

    private const string SemPontuacao =
        "Este convênio usa letras e números na guia, sem pontuação. Retire espaços, "
        + "pontos e barras que tenham vindo junto.";

    private static string? CriticaDaSenhaAmil(string valor)
    {
        if (SenhaAmilValida.IsMatch(valor)) return null;

        var prefixo = valor.Length >= 2 ? valor[..2] : valor;
        // C-zero com o resto errado: a correção não se aplica (o resto não serve), mas a frase
        // diz as DUAS coisas — senão a pessoa conserta o prefixo e é recusada de novo pelo resto.
        var comZero = prefixo == "C0";
        if (comZero) prefixo = "CO";
        var antes = comZero ? "Começa com C-zero (a Amil usa CO, com a letra O). " : "";
        if (prefixo is not ("CO" or "TR"))
            return $"A senha da Amil começa com CO (consulta) ou TR (terapia), seguida de {DigitosDaSenhaAmil} números. "
                   + $"Esta começa com \"{prefixo}\" — confira as duas letras no portal.";

        var resto = valor[2..];
        if (!resto.All(char.IsDigit))
            return antes + $"Depois de {prefixo} a senha da Amil só tem números. Confira se não digitou a letra O no lugar de um zero.";

        var falta = DigitosDaSenhaAmil - resto.Length;
        return falta > 0
            ? antes + $"A senha da Amil tem {DigitosDaSenhaAmil} números depois de {prefixo}; esta tem {resto.Length}. Falta {Numeros(falta)} — confira no portal."
            : antes + $"A senha da Amil tem {DigitosDaSenhaAmil} números depois de {prefixo}; esta tem {resto.Length}. Sobra {Numeros(-falta)} — confira no portal.";
    }

    private static string? CriticaDaSulAmerica(string valor, TipoCodigo? tipo)
    {
        if (!TemSenhaNaSulAmerica(tipo))
            // Consulta: o número é o da própria guia, que não tem o padrão da senha. Só se
            // recusa a pontuação copiada junto, como no alfanumérico.
            return valor.All(char.IsLetterOrDigit) ? null : SemPontuacao;

        if (SenhaSulAmericaValida.IsMatch(valor)) return null;
        if (!valor.All(char.IsDigit))
            return "A senha da SulAmérica é só com números. Confira se não digitou a letra O no lugar de um zero.";
        if (!valor.StartsWith("50", StringComparison.Ordinal))
            return $"A senha da SulAmérica na acupuntura começa com 50 e tem {DigitosDaSenhaSulAmerica} números. Confira o começo no portal.";
        var falta = DigitosDaSenhaSulAmerica - valor.Length;
        return falta > 0
            ? $"A senha da SulAmérica tem {DigitosDaSenhaSulAmerica} números; esta tem {valor.Length}. Falta {Numeros(falta)} — confira no portal."
            : $"A senha da SulAmérica tem {DigitosDaSenhaSulAmerica} números; esta tem {valor.Length}. Sobra {Numeros(-falta)} — confira no portal.";
    }

    /// <summary>
    /// Na SulAmérica a senha de 10 dígitos é da acupuntura (com ou sem eletro). A consulta usa o
    /// número da guia, e o BSV ainda não teve a numeração conferida com uma GRD — fica no
    /// critério leve até ter.
    /// </summary>
    private static bool TemSenhaNaSulAmerica(TipoCodigo? tipo)
        => tipo is TipoCodigo.Acupuntura or TipoCodigo.Eletroacupuntura;

    private static string Numeros(int n) => n == 1 ? "1 número" : $"{n} números";

    /// <summary>
    /// O aviso que NÃO impede a baixa (nulo = nada a dizer): a correção do "C0" e a senha da Amil
    /// com o prefixo do OUTRO tipo (CO numa terapia, TR numa consulta). O prefixo trocado não é
    /// recusado porque o par "CO = consulta, TR = terapia" é o que as GRDs mostraram, não uma regra
    /// publicada pela operadora — recusar travaria a baixa sem certeza. Mas foi um dos erros reais
    /// da conferência (CO onde cabia TR), e o olho que confere é o da pessoa.
    /// </summary>
    public static string? Avisar(string? numero, FormatoNumeroGuia formato, TipoCodigo? tipo = null)
    {
        if (formato != FormatoNumeroGuia.SenhaAmil) return null;
        var normalizado = Normalizar(numero, formato);
        var valor = normalizado.Valor;
        if (valor is null || Criticar(valor, formato, tipo) is not null) return normalizado.Aviso;

        var esperado = tipo switch
        {
            TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade => "CO",
            TipoCodigo.Acupuntura or TipoCodigo.Eletroacupuntura or TipoCodigo.Bsv => "TR",
            _ => null
        };
        string? trocado = esperado is not null && !valor.StartsWith(esperado, StringComparison.Ordinal)
            ? $"Esta guia é de {(esperado == "CO" ? "consulta" : "terapia")} e a senha começa com {valor[..2]}: "
              + $"a Amil costuma emitir {esperado}. Confira se não copiou a senha de outro atendimento."
            : null;

        return (normalizado.Aviso, trocado) switch
        {
            (null, null) => null,
            ({ } a, null) => a,
            (null, { } t) => t,
            ({ } a, { } t) => a + " " + t
        };
    }

    /// <summary>
    /// Frase curta de ajuda ao lado do campo — o que este convênio espera, ANTES de o
    /// usuário errar. Descobrir o requisito errando é o que faz a pessoa desistir da tela.
    /// </summary>
    public static string? Dica(FormatoNumeroGuia formato, TipoCodigo? tipo = null) => formato switch
    {
        FormatoNumeroGuia.SomenteNumeros => "Este convênio aceita somente números.",
        FormatoNumeroGuia.Alfanumerico => "Este convênio aceita letras e números.",
        FormatoNumeroGuia.SenhaAmil => $"Senha da Amil: CO (consulta) ou TR (terapia) e {DigitosDaSenhaAmil} números.",
        FormatoNumeroGuia.SulAmerica when TemSenhaNaSulAmerica(tipo) =>
            $"Senha da SulAmérica: {DigitosDaSenhaSulAmerica} números, começando com 50.",
        FormatoNumeroGuia.SulAmerica when tipo is null =>
            $"SulAmérica: na acupuntura, a senha de {DigitosDaSenhaSulAmerica} números que começa com 50; na consulta, o número da guia.",
        FormatoNumeroGuia.SulAmerica => "SulAmérica: o número da guia, sem pontuação.",
        _ => null
    };
}

/// <summary>O número como será gravado e, quando foi corrigido, a frase que diz o quê.</summary>
public sealed record NumeroDaGuiaNormalizado(string? Valor, string? Aviso);
