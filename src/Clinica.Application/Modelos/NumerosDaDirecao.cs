namespace Clinica.Application.Modelos;

/// <summary>
/// O catálogo dos números da Direção (dez/2026): a frase da regra de cada um, dita no "?" ao lado do número. Uma
/// frase por número, escrita aqui e usada em toda tela que o mostra: a Visão geral, o Resultado do mês, a Previsão de
/// recebimento e Indicadores e metas dizem a mesma coisa do mesmo jeito.
/// </summary>
public static class NumerosDaDirecao
{
    public const string Sessoes =
        "Atendimentos com presença confirmada no mês, com ou sem horário na agenda. É o mesmo número da Visão geral, do "
        + "Resultado do mês, das metas, dos indicadores e do Repasse.";

    public const string Producao =
        "O valor de cada sessão realizada no mês: convênio pelo preço da tabela, particular pelo que entrou no balcão. "
        + "Atendimento sem preço fica fora da soma e é contado à parte.";

    public const string Previsao =
        "O que já entrou no mês mais o que ainda deve entrar até o último dia: contas de pacientes e outras que vencem, "
        + "depósitos de cartão e convênios pelo prazo de pagamento. O que está atrasado fica fora e aparece à parte. "
        + "Cartão conta como entrou só quando o depósito foi confirmado.";

    public const string ConvenioSemPrazo =
        "Convênio sem prazo de pagamento cadastrado não tem data para receber: o valor conta no mês do atendimento, "
        + "por suposição. Informe o prazo para a previsão usar o mês certo.";

    public const string Resultado =
        "Receita dos atendimentos do mês menos taxas, impostos, repasse e despesas do mês, já pagas ou não. "
        + "Não é o caixa: conta o que pertence ao mês, mesmo que ainda não tenha entrado.";

    public const string Margem =
        "De cada real de receita dos atendimentos, quanto sobrou no resultado do mês.";

    public const string PontoDeEquilibrio =
        "Quantas sessões o mês precisa para a margem média de cada uma pagar as despesas do mês.";

    public const string CaixaDoMes =
        "O dinheiro que entrou menos o que saiu no mês, pela data do pagamento. O cartão conta no dia da venda; na "
        + "Previsão de recebimento, conta no dia do depósito. Serve de conferência: não é o resultado.";

    public const string Ocupacao =
        "Minutos com paciente marcado sobre os minutos da jornada cadastrada, de 1º até hoje. Sem agenda no período, fica sem número.";

    public const string Faltas =
        "Faltas sobre os horários que aconteceram ou deveriam ter acontecido (atendidos mais faltas). Cancelamento avisado não conta.";

    public const string Variacao =
        "Comparado com o mesmo trecho do mês anterior: 1 a 21 deste mês contra 1 a 21 do anterior.";

    public const string Meta =
        "Realizado sobre a meta, arredondado para baixo: 100% só quando chegou. O ritmo é o que falta dividido pelos dias "
        + "úteis que restam, contando hoje.";

    public const string MargemPorSessao =
        "Receita menos taxa, imposto, insumo e repasse, dividida pelas sessões com receita. Sessão sem preço fica fora.";

    public const string ValorMedio = "Produção dividida pelas sessões com preço.";
}
