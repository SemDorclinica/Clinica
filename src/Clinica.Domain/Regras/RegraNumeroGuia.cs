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
/// O que a regra NÃO faz: conferir tamanho, dígito verificador ou prefixo. Cada operadora
/// tem o seu, eles mudam sem aviso, e uma regra apertada demais recusaria guia legítima —
/// que é pior do que aceitar uma errada, porque trava o faturamento do dia. O que se pega
/// aqui é o erro de digitação que o olho não vê: a letra "O" no lugar do zero.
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

        // Petrobras e Amil misturam letra e número.
        Convenio.Petrobras => FormatoNumeroGuia.Alfanumerico,
        Convenio.Amil => FormatoNumeroGuia.Alfanumerico,

        // Personalizado é o convênio que a clínica cadastrou (Sul América entrou por
        // aqui). Não se chuta formato para operadora que o sistema não conhece: a clínica
        // marca em Configurações, e até lá aceita o que vier.
        _ => FormatoNumeroGuia.SemValidacao
    };

    /// <summary>Tamanho máximo do número da guia no padrão TISS 4.01 (st_texto20).</summary>
    public const int TamanhoMaximo = 20;

    /// <summary>
    /// Limpa o que a pessoa copia do papel junto do número (Homologação D36): nas operadoras que
    /// numeram só com dígitos, espaços, pontos, traços e barras saem — "123.456 789" vira
    /// "123456789". Nos outros formatos, só as pontas. Em branco continua em branco.
    /// </summary>
    public static string? Normalizar(string? numero, FormatoNumeroGuia formato)
    {
        if (numero is null) return null;
        var valor = numero.Trim();
        if (formato == FormatoNumeroGuia.SomenteNumeros)
        {
            var semSeparador = new string(valor.Where(c => !(c is ' ' or '.' or '-' or '/' or '\u00A0')).ToArray());
            if (semSeparador.Length > 0 && semSeparador.All(char.IsDigit)) return semSeparador;
        }
        return valor;
    }

    /// <summary>
    /// Critica o número digitado. Devolve a frase a mostrar, ou <c>null</c> quando passa.
    ///
    /// Número EM BRANCO passa em qualquer formato: "ainda não tenho o número" é uma
    /// resposta legítima na baixa em lote e na rodada de pendências, e é a tela de baixa do
    /// faturamento que exige o preenchimento. Quem valida forma não decide obrigatoriedade.
    /// </summary>
    public static string? Criticar(string? numero, FormatoNumeroGuia formato)
    {
        var valor = Normalizar(numero, formato) ?? string.Empty;
        if (valor.Length == 0) return null;

        // Homologação 11/12/2026 (B1): limite do PADRÃO, não da operadora — o XSD TISS 4.01
        // define numeroGuiaPrestador como st_texto20. Um número de 25 dígitos passava na baixa
        // e a operadora recusava o LOTE INTEIRO no XSD. Vale em qualquer formato.
        if (valor.Length > TamanhoMaximo)
            return $"O número da guia tem {valor.Length} caracteres; o padrão TISS aceita no máximo {TamanhoMaximo}. "
                + "Confira se não colou dois números juntos.";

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
                "Este convênio usa letras e números na guia, sem pontuação. Retire espaços, "
                + "pontos e barras que tenham vindo junto.",

            _ => null
        };
    }

    /// <summary>
    /// Frase curta de ajuda ao lado do campo — o que este convênio espera, ANTES de o
    /// usuário errar. Descobrir o requisito errando é o que faz a pessoa desistir da tela.
    /// </summary>
    public static string? Dica(FormatoNumeroGuia formato) => formato switch
    {
        FormatoNumeroGuia.SomenteNumeros => "Este convênio aceita somente números.",
        FormatoNumeroGuia.Alfanumerico => "Este convênio aceita letras e números.",
        _ => null
    };
}
