using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain;

namespace Clinica.Application.Modelos;

/// <summary>Um pagador no repasse de um profissional: quantas sessões, o produzido e o que ele recebe por elas.</summary>
public sealed record PagadorNoRepasse(string Pagador, int Sessoes, decimal Produzido, decimal Repasse);

/// <summary>Um valor de repasse que falta: o convênio e o tipo, com quantas sessões ficaram de fora.</summary>
public sealed record ValorQueFalta(TipoCodigo Tipo, string Descricao, int Sessoes);

/// <summary>Um preço que falta na tabela do convênio, visto pelo repasse do mês.</summary>
public sealed record PrecoQueFaltaNoRepasse(string ConvenioCodigo, string Convenio, TipoCodigo Tipo, int Sessoes, DateOnly Ultima);

/// <summary>Os cartões do repasse do mês: o que está fechado, pronto ou parado por uma pendência.</summary>
public sealed record CartoesDoRepasse(decimal Total, decimal Fechado, int Fechados, decimal Pronto, int Prontos, int ComPendencia);

/// <summary>
/// O FECHAMENTO do repasse na nova Gestão (21/12/2026): quem está pronto, quem tem pendência e o que fica de fora.
/// Só lê a <see cref="LinhaDoRepasseDoMes"/>: a conta e as recusas continuam em <c>RepasseService.ApurarDoMesAsync</c>.
/// </summary>
public static class FechamentoDoRepasse
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// Há algo a resolver antes de fechar: sessão sem valor definido, preço que falta numa regra de percentual, sessão sem
    /// profissional no horário, ou o fechado cuja conta a pagar sumiu do caixa.
    /// </summary>
    public static bool TemPendencia(LinhaDoRepasseDoMes l)
        => l.SemProfissional ? l.Sessoes > 0
            : l.Apuracao is not null ? l.ApuradoSemConta
            : l.SessoesSemRegra > 0 || l.SessoesSemPrecoNoPercentual > 0;

    /// <summary>
    /// O serviço aceita fechar: há valor a pagar e nenhum preço faltando no percentual. Com sessão sem valor definido ainda
    /// fecha, um de cada vez, e a prévia diz o que fica de fora.
    /// </summary>
    public static bool PodeFechar(LinhaDoRepasseDoMes l) => l.PodeApurar && l.SessoesSemPrecoNoPercentual == 0;

    /// <summary>Pronto: fecha sem deixar pendência. É quem o "Fechar os prontos" leva.</summary>
    public static bool Pronto(LinhaDoRepasseDoMes l) => PodeFechar(l) && !TemPendencia(l);

    public static CartoesDoRepasse Cartoes(IReadOnlyList<LinhaDoRepasseDoMes> linhas)
    {
        var fechados = linhas.Where(l => l.Apuracao is not null).ToList();
        var prontos = linhas.Where(Pronto).ToList();
        return new CartoesDoRepasse(ContaDoRepasseDoMes.Resumir(linhas).Total, fechados.Sum(l => l.Valor), fechados.Count,
            prontos.Sum(l => l.Valor), prontos.Count, linhas.Count(TemPendencia));
    }

    /// <summary>A palavra da coluna Situação.</summary>
    public static string Situacao(LinhaDoRepasseDoMes l)
        => l.SemProfissional ? "Sem profissional"
            : l.ContaPagaEm is not null ? "Pago"
            : l.Apuracao is not null ? l.ApuradoSemConta ? "Fechado sem conta" : "Fechado"
            : TemPendencia(l) ? "Com pendência"
            : l.PodeApurar ? "Pronto" : "Nada a pagar";

    public static string Tom(LinhaDoRepasseDoMes l) => Situacao(l) switch
    {
        "Pago" or "Fechado" => "sucesso",
        "Pronto" => "info",
        "Nada a pagar" => "neutro",
        "Com pendência" => "aviso",
        _ => "perigo"
    };

    /// <summary>"vence 10/12/2026", "paga em 09/12/2026" ou "—": a coluna Conta a pagar.</summary>
    public static string TextoDaConta(LinhaDoRepasseDoMes l)
        => l.ContaPagaEm is { } paga ? $"paga em {paga.ToString("dd/MM/yyyy", PtBr)}"
            : l.Conta == ContaDaApuracao.EmAberto && l.ContaVenceEm is { } vence ? $"vence {vence.ToString("dd/MM/yyyy", PtBr)}" : "—";

    /// <summary>O resumo por pagador das sessões que o repasse paga, do maior valor para o menor. A soma é o repasse da linha.</summary>
    public static IReadOnlyList<PagadorNoRepasse> PorPagador(LinhaDoRepasseDoMes l)
        => l.Itens.Where(i => i.Motivo is null && i.Regra is not null)
            .GroupBy(i => i.Convenio, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PagadorNoRepasse(g.Key, g.Select(i => i.AtendimentoId).Distinct().Count(), g.Sum(i => i.Base), g.Sum(i => i.Valor)))
            .OrderByDescending(p => p.Repasse).ThenBy(p => p.Pagador, StringComparer.Create(PtBr, true))
            .ToList();

    /// <summary>"Unimed 960,00 · Particular 700,00 · +2": os pagadores numa linha da prévia.</summary>
    public static string TextoDosPagadores(LinhaDoRepasseDoMes l, int quantos = 3)
    {
        var todos = PorPagador(l);
        var texto = string.Join(" · ", todos.Take(quantos).Select(p => $"{p.Pagador} {ValoresDoRepasseNaTela.Numero(p.Repasse)}"));
        return todos.Count > quantos ? $"{texto} · +{(todos.Count - quantos).ToString(PtBr)}" : texto;
    }

    /// <summary>O que o fechamento desta linha deixa de fora, uma frase por motivo. Vazio = nada.</summary>
    public static IReadOnlyList<string> FicaDeFora(LinhaDoRepasseDoMes l)
    {
        var frases = new List<string>();
        if (l.SessoesSemRegra > 0) frases.Add(ContaDoRepasseDoMes.SessoesSemValorNoApurar(l.SessoesSemRegra));
        if (l.SessoesAguardandoPagamento > 0) frases.Add(ContaDoRepasseDoMes.AguardandoPagamentoNoApurar(l.SessoesAguardandoPagamento));
        if (l.SessoesDePacoteSemValor > 0) frases.Add(ContaDoRepasseDoMes.SessoesDePacoteSemValor(l.SessoesDePacoteSemValor) + ".");
        return frases;
    }

    /// <summary>Os valores que faltam, por tipo: a pendência "Definir valor" abre o do primeiro.</summary>
    public static IReadOnlyList<ValorQueFalta> ValoresQueFaltam(LinhaDoRepasseDoMes l)
        => l.SemProfissional || l.Apuracao is not null ? []
            : l.Itens.Where(i => i.Motivo is null && i.Regra is null)
                .GroupBy(TipoDoItem)
                .Select(g => new ValorQueFalta(g.Key, ValoresDoRepasseNaTela.Rotulo(g.Key), g.Select(i => i.AtendimentoId).Distinct().Count()))
                .OrderByDescending(v => v.Sessoes).ThenBy(v => v.Tipo)
                .ToList();

    /// <summary>Os preços que faltam nas sessões da linha, por convênio e tipo.</summary>
    public static IReadOnlyList<PrecoQueFaltaNoRepasse> PrecosQueFaltam(LinhaDoRepasseDoMes l)
        => l.Apuracao is not null ? []
            : l.Itens.Where(i => i.SemPreco)
                .GroupBy(i => (Codigo: i.ConvenioCodigo.ToUpperInvariant(), Tipo: i.TipoCodigo!.Value))
                .Select(g => new PrecoQueFaltaNoRepasse(g.First().ConvenioCodigo, g.First().Convenio, g.Key.Tipo,
                    g.Select(i => i.AtendimentoId).Distinct().Count(), g.Max(i => i.Data)))
                .OrderByDescending(p => p.Sessoes).ThenBy(p => p.Convenio, StringComparer.Create(PtBr, true))
                .ToList();

    /// <summary>
    /// O tipo do item. O particular não tem código: o nome do atendimento diz se é consulta ou BSV; o resto é acupuntura, a mesma
    /// divisão de <see cref="RegraDoRepasse.TipoDaModalidade"/>.
    /// </summary>
    public static TipoCodigo TipoDoItem(ItemDoRepasseDoMes i)
        => i.TipoCodigo is { } t ? t
            : i.Tipo.StartsWith("Consulta", StringComparison.OrdinalIgnoreCase) ? TipoCodigo.Consulta
            : i.Tipo.StartsWith("BSV", StringComparison.OrdinalIgnoreCase) || i.Tipo.StartsWith("Bloqueio", StringComparison.OrdinalIgnoreCase) ? TipoCodigo.Bsv
            : TipoCodigo.Acupuntura;

    /// <summary>
    /// O mês em que a tela abre: nos <see cref="DiasNoMesAnterior"/> primeiros dias, o que acabou, que é o que se está fechando;
    /// depois, o atual.
    /// </summary>
    public static DateOnly MesDeAbertura(DateOnly hoje)
    {
        var atual = new DateOnly(hoje.Year, hoje.Month, 1);
        return hoje.Day <= DiasNoMesAnterior ? atual.AddMonths(-1) : atual;
    }

    public const int DiasNoMesAnterior = 10;
}
