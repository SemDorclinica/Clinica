using System.Globalization;
using Clinica.Application.Servicos;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que a tela de RECEBÍVEIS DE CARTÃO afirma (out/2026, na migração para Blazor).
///
/// Estas frases moravam no <c>RecebiveisViewModel</c> do WPF, que o `dotnet test` não
/// alcança. Elas decidem o que a pessoa faz a seguir: "devia ter caído faz 3 dias" é a
/// única linha da tela que pede ação (ligar para a adquirente), e um "cai amanhã" errado
/// sobre um depósito atrasado esconderia justamente o dinheiro que sumiu.
///
/// Dinheiro e data em pt-BR FIXO: a Application também roda na prévia em Linux, onde a
/// cultura do processo é a invariante.
/// </summary>
public static class RecebiveisNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// As janelas que o combo "Horizonte" oferece, em dias — as MESMAS de Contas (homologação 21/12/2026: Contas abria
    /// em "Próximos 30 dias" e Cartão em "60 dias", dois jeitos de dizer a mesma pergunta).
    /// </summary>
    public static IReadOnlyList<int> Horizontes => ContasDaTela.Horizontes;

    /// <summary>A janela de abertura dos previstos — a mesma de Contas.</summary>
    public const int HorizontePadrao = ContasDaTela.HorizontePadrao;

    /// <summary>Janela dos já creditados: quem procura confirmação errada procura recente.</summary>
    public const int DiasConfirmados = 30;

    /// <summary>
    /// O prazo em palavras, como nas contas: ninguém calcula "20/10 menos hoje". Em caixa normal (homologação
    /// 21/12/2026: "DEVIA TER CAÍDO" no meio da frase); o atrasado é a única linha que pede ação, e quem o destaca é a
    /// cor de perigo que a tela dá à linha.
    /// </summary>
    public static string DetalheDoEsperado(DepositoEsperado d, DateOnly hoje)
    {
        var dias = d.Previsao.DayNumber - hoje.DayNumber;
        var creditos = Vendas(d.Quantidade);
        return dias switch
        {
            -1 => $"{creditos} · devia ter caído ontem",
            < 0 => $"{creditos} · devia ter caído faz {Dias(-dias)}",
            0 => $"{creditos} · cai hoje",
            1 => $"{creditos} · cai amanhã",
            _ => $"{creditos} · cai em {Dias(dias)}"
        };
    }

    /// <summary>
    /// "1 venda", "3 vendas" — o singular e o plural de verdade (homologação 21/12/2026: a tela dizia
    /// "1 crédito(s)" e "3 dia(s)", o jeito de quem não quis escrever a regra).
    /// </summary>
    public static string Contar(int n, string um, string varios)
        => n == 1 ? $"1 {um}" : $"{n.ToString(PtBr)} {varios}";

    /// <summary>
    /// "1 venda" / "3 vendas" — a MESMA palavra da Mesa da Direção ("3 vendas sem depósito") e dos avisos (homologação
    /// 21/12/2026: a Mesa dizia "vendas", o Cartão "créditos" e o aviso "recebimentos" para a mesma coisa). Uma parcela
    /// do crédito parcelado conta como uma venda a depositar; a linha aberta diz "parcela 2 de 3".
    /// </summary>
    public static string Vendas(int n) => Contar(n, "venda", "vendas");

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
        return $"{Vendas(d.Quantidade)} · {atraso}";
    }

    /// <summary>
    /// A confirmação cuja data do depósito ficou FORA da janela da aba — na prática, antes da venda (B7: gravada antes da
    /// trava de 11/12/2026). Ela continua na aba para poder ser desfeita, mas num bloco à parte (homologação 21/12/2026:
    /// "15 depósitos confirmados nos últimos 30 dias" listava um "caiu em 01/01/2020 · caiu 2566 dias adiantado").
    /// </summary>
    public static bool ForaDaJanela(DepositoConfirmado d, DateOnly hoje, int dias = DiasConfirmados)
        => d.Creditado < hoje.AddDays(-dias) || d.Creditado > hoje;

    /// <summary>A linha da confirmação com data errada: o que está errado e o que fazer, sem o "2566 dias adiantado".</summary>
    public static string DetalheDaDataErrada(DepositoConfirmado d)
        => $"{Vendas(d.Quantidade)} · a data do depósito ficou antes da venda: desfaça e confirme de novo no dia certo";

    /// <summary>O título do bloco das confirmações com data errada.</summary>
    public static string TituloDasDatasErradas(int n)
        => n == 1 ? "1 confirmação com a data do depósito errada" : $"{n} confirmações com a data do depósito errada";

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
                ? $"{Contar(depositos, "depósito previsto", "depósitos previstos")} · {Vendas(r.QuantidadeAtrasada)} que a adquirente já devia ter depositado."
                : $"{Contar(depositos, "depósito previsto", "depósitos previstos")}, nenhum atrasado.";

    /// <summary>
    /// A frase da aba dos que já caíram — diz a janela, e quantos caíram fora do previsto, para os DOIS lados
    /// (homologação 21/12/2026: dizia só "1 caiu depois do previsto" e calava os adiantados). Conta só o que está na
    /// janela (<see cref="ForaDaJanela"/>): a confirmação com data errada tem bloco e frase próprios.
    /// </summary>
    public static string ResumoDosConfirmados(IReadOnlyList<DepositoConfirmado> confirmados, int dias)
    {
        if (confirmados.Count == 0) return $"Nenhum depósito confirmado nos últimos {dias} dias.";
        var depois = confirmados.Count(Atrasou);
        var antes = confirmados.Count(d => d.DiasDeAtraso < 0);
        var partes = new List<string>(2);
        if (depois > 0) partes.Add(depois == 1 ? "1 caiu depois do previsto" : $"{depois} caíram depois do previsto");
        if (antes > 0) partes.Add(antes == 1 ? "1 caiu antes do previsto" : $"{antes} caíram antes do previsto");
        return $"{Contar(confirmados.Count, "depósito confirmado", "depósitos confirmados")} nos últimos {dias} dias"
               + (partes.Count == 0 ? ", todos no dia previsto." : $" · {string.Join(", ", partes)}.");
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

    /// <summary>A nota do cartão Atrasado: quantas vendas já deviam ter caído — ou que nenhum depósito passou da data.</summary>
    public static string NotaDoAtrasado(ResumoRecebiveis r)
        => r.TemAtraso
            ? $"{Vendas(r.QuantidadeAtrasada)} que já {(r.QuantidadeAtrasada == 1 ? "devia" : "deviam")} ter caído"
            : "Nenhum depósito passou da data";

    /// <summary>O aviso depois do "Caiu" e do "Desfazer": "1 venda confirmada", "3 vendas devolvidas à espera".</summary>
    public static string AvisoDeConfirmados(int n) => $"{Contar(n, "venda confirmada", "vendas confirmadas")}.";

    /// <inheritdoc cref="AvisoDeConfirmados"/>
    public static string AvisoDeDevolvidos(int n) => $"{Contar(n, "venda devolvida", "vendas devolvidas")} à espera.";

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

    /// <summary>A dica do botão que abre o depósito: "Ver as 3 vendas", "Ver a venda".</summary>
    public static string VerCreditos(int n, bool aberto)
        => aberto ? (n == 1 ? "Esconder a venda" : $"Esconder as {n} vendas")
                  : (n == 1 ? "Ver a venda" : $"Ver as {n} vendas");
}
