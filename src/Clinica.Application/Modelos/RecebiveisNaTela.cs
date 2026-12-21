using System.Globalization;
using Clinica.Application.Servicos;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que a tela de RECEBÍVEIS DE CARTÃO afirma (out/2026, na migração para Blazor).
///
/// Estas frases moravam no <c>RecebiveisViewModel</c> do WPF, que o `dotnet test` não
/// alcança. Elas decidem o que a pessoa faz a seguir: "DEVIA TER CAÍDO faz 3 dias" é a
/// única linha da tela que pede ação (ligar para a adquirente), e um "cai amanhã" errado
/// sobre um depósito atrasado esconderia justamente o dinheiro que sumiu.
///
/// Dinheiro e data em pt-BR FIXO: a Application também roda na prévia em Linux, onde a
/// cultura do processo é a invariante.
/// </summary>
public static class RecebiveisNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>As janelas que o combo "Horizonte" oferece, em dias.</summary>
    public static readonly IReadOnlyList<int> Horizontes = [15, 30, 60, 90];

    /// <summary>A janela de abertura dos previstos.</summary>
    public const int HorizontePadrao = 60;

    /// <summary>Janela dos já creditados: quem procura confirmação errada procura recente.</summary>
    public const int DiasConfirmados = 30;

    /// <summary>
    /// O prazo em palavras, como nas contas: ninguém calcula "20/10 menos hoje". O
    /// atrasado sai em maiúsculas porque é a única linha que pede ação.
    /// </summary>
    public static string DetalheDoEsperado(DepositoEsperado d, DateOnly hoje)
    {
        var dias = d.Previsao.DayNumber - hoje.DayNumber;
        var creditos = Creditos(d.Quantidade);
        return dias switch
        {
            -1 => $"{creditos} · DEVIA TER CAÍDO ontem",
            < 0 => $"{creditos} · DEVIA TER CAÍDO faz {Dias(-dias)}",
            0 => $"{creditos} · cai hoje",
            1 => $"{creditos} · cai amanhã",
            _ => $"{creditos} · cai em {Dias(dias)}"
        };
    }

    /// <summary>
    /// "1 crédito", "3 créditos" — o singular e o plural de verdade (homologação 21/12/2026: a tela dizia
    /// "1 crédito(s)" e "3 dia(s)", o jeito de quem não quis escrever a regra).
    /// </summary>
    public static string Contar(int n, string um, string varios)
        => n == 1 ? $"1 {um}" : $"{n.ToString(PtBr)} {varios}";

    /// <summary>"1 crédito" / "3 créditos".</summary>
    public static string Creditos(int n) => Contar(n, "crédito", "créditos");

    /// <summary>"1 dia" / "3 dias".</summary>
    public static string Dias(int n) => Contar(n, "dia", "dias");

    /// <summary>
    /// O atraso de um depósito que já caiu. As duas datas ficam gravadas separadas
    /// justamente para ele continuar visível depois de o dinheiro entrar.
    /// </summary>
    public static string DetalheDoConfirmado(DepositoConfirmado d)
    {
        var atraso = d.DiasDeAtraso switch
        {
            null => "sem previsão registrada",
            0 => "caiu no dia previsto",
            int a when a < 0 => $"caiu {Dias(-a)} adiantado",
            int a => $"caiu {Dias(a)} depois do previsto"
        };
        return $"{Creditos(d.Quantidade)} · {atraso}";
    }

    /// <summary>Caiu depois do previsto — a linha ganha o tom de aviso.</summary>
    public static bool Atrasou(DepositoConfirmado d) => d.DiasDeAtraso > 0;

    /// <summary>"—" quando não há próximo: não haver depósito e ele ser zero são coisas diferentes.</summary>
    public static string Proximo(ResumoRecebiveis r)
        => r.ProximoDeposito is { } p ? p.ToString("dd/MM/yyyy", PtBr) : "—";

    /// <summary>A frase da aba dos previstos.</summary>
    public static string ResumoDosPrevistos(int depositos, ResumoRecebiveis r)
        => depositos == 0
            ? "Nenhum recebimento de cartão pendente no período."
            : r.TemAtraso
                ? $"{Contar(depositos, "depósito previsto", "depósitos previstos")} · {Creditos(r.QuantidadeAtrasada)} que a adquirente JÁ DEVIA TER DEPOSITADO."
                : $"{Contar(depositos, "depósito previsto", "depósitos previstos")}, nenhum atrasado.";

    /// <summary>A frase da aba dos que já caíram — diz a janela, e quantos atrasaram.</summary>
    public static string ResumoDosConfirmados(IReadOnlyList<DepositoConfirmado> confirmados, int dias)
    {
        if (confirmados.Count == 0) return $"Nenhum depósito confirmado nos últimos {dias} dias.";
        var atrasaram = confirmados.Count(Atrasou);
        return $"{Contar(confirmados.Count, "depósito confirmado", "depósitos confirmados")} nos últimos {dias} dias"
               + (atrasaram switch { 0 => ".", 1 => " · 1 caiu depois do previsto.", _ => $" · {atrasaram} caíram depois do previsto." });
    }

    /// <summary>
    /// A data do crédito é INFORMADA, nunca assumida: a clínica confere o extrato na
    /// segunda e o depósito caiu na sexta. Nula = a pessoa apagou o campo.
    /// </summary>
    public static string? ConferirDataDoCredito(DateOnly? dia)
        => dia is null ? "Informe em que dia o dinheiro caiu na conta." : null;

    /// <summary>A pergunta do "Caiu" — diz quem, quanto e quando, antes do clique final.</summary>
    public static string PerguntaDeConfirmar(DepositoEsperado d, DateOnly dia, DateOnly hoje)
        => $"Confirmar que {d.Adquirente} depositou {d.Liquido.ToString("C", PtBr)} "
           + $"em {dia.ToString("dd/MM/yyyy", PtBr)}? ({DetalheDoEsperado(d, hoje)})";

    /// <summary>A pergunta do "Desfazer" — e o que ele NÃO faz (o lançamento fica no caixa).</summary>
    public static string PerguntaDeDesfazer(DepositoConfirmado d)
        => $"Devolver {d.Liquido.ToString("C", PtBr)} de {d.Adquirente} (creditado em {d.Creditado.ToString("dd/MM/yyyy", PtBr)}) "
           + "para a lista do que a adquirente ainda deve depositar? "
           + "O lançamento continua no caixa — só a data do crédito é apagada.";

    /// <summary>A nota do cartão Atrasado: quantos créditos já deviam ter caído — ou que nenhum passou da data.</summary>
    public static string NotaDoAtrasado(ResumoRecebiveis r)
        => r.TemAtraso
            ? $"{Creditos(r.QuantidadeAtrasada)} que já {(r.QuantidadeAtrasada == 1 ? "devia" : "deviam")} ter caído"
            : "Nenhum depósito passou da data";

    /// <summary>O aviso depois do "Caiu" e do "Desfazer": "1 recebimento confirmado", "3 recebimentos devolvidos à espera".</summary>
    public static string AvisoDeConfirmados(int n) => $"{Contar(n, "recebimento confirmado", "recebimentos confirmados")}.";

    /// <inheritdoc cref="AvisoDeConfirmados"/>
    public static string AvisoDeDevolvidos(int n) => $"{Contar(n, "recebimento devolvido", "recebimentos devolvidos")} à espera.";

    /// <summary>
    /// De quem é o crédito, numa linha: a descrição da venda e, quando ela não diz, o paciente ("Acupuntura — Ana" já
    /// diz; "Venda no cartão" ganha " · Ana"). Sem os dois, "Venda sem descrição" — a linha nunca fica em branco.
    /// </summary>
    public static string QuemDoCredito(CreditoDoDeposito c)
    {
        var descricao = string.IsNullOrWhiteSpace(c.Descricao) ? null : c.Descricao.Trim();
        var paciente = string.IsNullOrWhiteSpace(c.Paciente) ? null : c.Paciente.Trim();
        if (descricao is null) return paciente ?? "Venda sem descrição";
        return paciente is null || descricao.Contains(paciente, StringComparison.OrdinalIgnoreCase)
            ? descricao
            : $"{descricao} · {paciente}";
    }

    /// <summary>
    /// "parcela 2 de 3" no crédito parcelado que cai mês a mês; "em 3x" na venda parcelada que a adquirente deposita de
    /// uma vez; "à vista" no débito e no crédito à vista.
    /// </summary>
    public static string ParcelaDoCredito(CreditoDoDeposito c)
        => c.Parcela is { } n
            ? (c.DeParcelas is int de and > 0 ? $"parcela {n} de {de}" : $"parcela {n}")
            : (c.DeParcelas is int vezes and > 1 ? $"em {vezes}x" : "à vista");

    /// <summary>A pergunta do botão que abre o depósito: "Ver os 3 créditos", "Ver o crédito".</summary>
    public static string VerCreditos(int n, bool aberto)
        => aberto ? (n == 1 ? "Esconder o crédito" : $"Esconder os {n} créditos")
                  : (n == 1 ? "Ver o crédito" : $"Ver os {n} créditos");
}
