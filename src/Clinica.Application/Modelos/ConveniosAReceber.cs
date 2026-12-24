using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

// ============================================================================================
// CONVÊNIOS › A RECEBER (21/12/2026, nova Gestão): o que cada convênio deve, de que mês e até quando. Uma linha por
// convênio e mês de atendimento. O produzido é atendimento realizado × tabela, o recebido é o pagamento registrado pelo
// mês (a MESMA fonte dos Demonstrativos). Convênio que pagou menos deixa a diferença em aberto até alguém marcar a
// glosa (a mesma de Contas a pagar/receber); nada disso muda o repasse do profissional. Pura, com teste.
// ============================================================================================

public enum SituacaoDoAReceber { PagouMenos, Atrasado, SemPreco, NoPrazo, SemPrazo, PagouAMais, Encerrado, Pago }

/// <summary>Um convênio num mês de atendimento.</summary>
public sealed record LinhaDoAReceber(string ConvenioCodigo, DateOnly Mes, IReadOnlyList<AtendimentoNoDemonstrativo> Atendimentos,
    IReadOnlyList<PagamentoDoConvenio> Pagamentos, DateOnly? VenceEm, string Prazo, IReadOnlyList<GlosaDoConvenioNoMes> Glosas, SituacaoDoAReceber Situacao)
{
    public string Convenio => CatalogoConvenios.NomeOuCodigo(ConvenioCodigo);
    public string Chave => $"{ConvenioCodigo}|{Mes:yyyy-MM}";
    public decimal Produzido => Atendimentos.Sum(a => a.Previsto);
    public decimal Recebido => Atendimentos.Sum(a => a.RecebidoVinculado) + Pagamentos.Sum(p => p.Valor);
    public int SemPreco => Atendimentos.Count(a => a.SemPreco);
    public int ComPreco => Atendimentos.Count - SemPreco;
    /// <summary>Algum dos sem preço tem o resto do valor na soma: a frase diz "com parte sem preço" (D294).</summary>
    public bool TemParteSemPreco => Atendimentos.Any(a => a.ParteSemPreco);

    /// <summary>O que faltou do produzido, antes da glosa. Pagar a mais não vira falta negativa.</summary>
    public decimal Falta => Math.Max(0m, Produzido - Recebido);
    /// <summary>O que a glosa tirou: nunca mais do que falta, porque o recurso pago depois diminui a glosa.</summary>
    public decimal Baixado => Math.Min(Glosas.Sum(g => g.Valor), Falta);
    /// <summary>O que ainda se espera receber.</summary>
    public decimal Aberto => Falta - Baixado is var a && a > ConveniosAReceberNaTela.Tolerancia ? a : 0m;
    /// <summary>Recebido menos produzido; sem nada recebido não há diferença, há espera.</summary>
    public decimal? Diferenca => Recebido > 0m && Math.Abs(Recebido - Produzido) > ConveniosAReceberNaTela.Tolerancia ? Recebido - Produzido : null;
    /// <summary>O valor médio por atendimento com preço: era a conta da Rentabilidade que interessa a esta tela.</summary>
    public decimal? MediaPorAtendimento => ComPreco > 0 ? Math.Round(Atendimentos.Where(a => !a.SemPreco).Sum(a => a.Previsto) / ComPreco, 2, MidpointRounding.AwayFromZero) : null;

    public bool PedeAcao => SemPreco > 0 || Situacao is SituacaoDoAReceber.PagouMenos or SituacaoDoAReceber.Atrasado;
    /// <summary>Pode marcar a glosa: há o que baixar, e o convênio já pagou parte ou passou do prazo.</summary>
    public bool PodeDecidir => Aberto > 0m && Situacao is SituacaoDoAReceber.PagouMenos or SituacaoDoAReceber.Atrasado;
}

public sealed record CartoesDoAReceber(decimal Produzido, int Atendimentos, int SemPreco, bool TemParteSemPreco, decimal Recebido, string QuemPagou,
    decimal NoPrazo, string NotaDoPrazo, decimal Atrasado, string NotaDoAtraso)
{
    /// <summary>"41 atendimentos pela tabela" ou, com atendimento fora da soma, "264 atendimentos · 4 sem preço, fora da soma" (D292).</summary>
    public string NotaDoProduzido => ConveniosAReceberNaTela.Atendimentos(Atendimentos) + ConveniosAReceberNaTela.PelaTabela(SemPreco)
        + (SemPreco > 0 ? $" · {ConveniosAReceberNaTela.ForaDaSoma(SemPreco, TemParteSemPreco)}" : "");
}

/// <summary>A faixa do topo: atendidos, com preço na tabela e de convênio que já pagou algo do mês. Nenhuma etapa tem mais atendimentos que a anterior.</summary>
public sealed record FaixaDoAReceber(int Atendidos, int ComPreco, int Pagos)
{
    public int SemPreco => Atendidos - ComPreco;
}

/// <summary>A tela inteira: as linhas do mês, as de meses anteriores que ainda têm o que receber, os cartões e a faixa.</summary>
public sealed record PainelDoAReceber(DateOnly Mes, IReadOnlyList<LinhaDoAReceber> DoMes, IReadOnlyList<LinhaDoAReceber> Anteriores,
    CartoesDoAReceber Cartoes, FaixaDoAReceber Faixa);

public static class ConveniosAReceberNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A mesma folga de centavos dos Demonstrativos.</summary>
    public const decimal Tolerancia = DemonstrativosDoMes.Tolerancia;
    /// <summary>Quantos meses para trás a tela procura o que ficou em aberto, contando o escolhido.</summary>
    public const int MesesLidos = 12;

    /// <summary>
    /// Quando o convênio paga o MÊS: o último dia dele mais o prazo. Contado do envio da cobrança, a data não é conhecida, e
    /// sem prazo cadastrado também não: nos dois casos nada fica "atrasado" sozinho.
    /// </summary>
    public static DateOnly? VenceEm(DateOnly mes, PrazoDePagamento? prazo)
        => prazo is null || prazo.Referencia == "EnvioDoLote" ? null : new DateOnly(mes.Year, mes.Month, 1).AddMonths(1).AddDays(-1).AddDays(prazo.Dias);

    /// <summary>
    /// Sem prazo cadastrado e com o mês ainda correndo: o que entrou é uma parte, e não um pagamento a menos. Acabado o
    /// mês, a diferença volta a pedir decisão. O prazo contado do envio da cobrança É um prazo, só sem data conhecida.
    /// </summary>
    public static bool AindaSemPrazo(DateOnly mes, PrazoDePagamento? prazo, DateOnly hoje)
        => prazo is null && Primeiro(mes).AddMonths(1) > hoje;

    public static string TextoDoPrazo(PrazoDePagamento? prazo) => prazo switch
    {
        null => "prazo em aberto",
        { Referencia: "EnvioDoLote" } => $"{Dias(prazo.Dias)} depois do envio da cobrança",
        _ => $"prazo de {Dias(prazo.Dias)}"
    };

    public static PainelDoAReceber Montar(DateOnly mes, DateOnly hoje, IEnumerable<AtendimentoNoDemonstrativo> atendimentos,
        IEnumerable<PagamentoDoConvenio> pagamentos, IReadOnlyDictionary<string, PrazoDePagamento> prazos,
        IEnumerable<GlosaDoConvenioNoMes> glosas)
    {
        var doMes = Primeiro(mes);
        var porAtendimento = atendimentos.ToLookup(a => ChaveDe(a.ConvenioCodigo, a.Data), StringComparer.OrdinalIgnoreCase);
        var porPagamento = pagamentos.ToLookup(p => ChaveDe(p.ConvenioCodigo, p.Competencia), StringComparer.OrdinalIgnoreCase);
        var porGlosa = glosas.ToLookup(g => ChaveDe(g.ConvenioCodigo, g.Mes), StringComparer.OrdinalIgnoreCase);
        var linhas = porAtendimento.Select(g => (g.Key, g.First().ConvenioCodigo, Mes: Primeiro(g.First().Data)))
            .Concat(porPagamento.Select(g => (g.Key, g.First().ConvenioCodigo, Mes: Primeiro(g.First().Competencia))))
            .DistinctBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x =>
            {
                var prazo = prazos.GetValueOrDefault(x.ConvenioCodigo);
                var linha = new LinhaDoAReceber(x.ConvenioCodigo, x.Mes,
                    porAtendimento[x.Key].OrderBy(a => a.Data).ThenBy(a => a.Paciente, StringComparer.Create(PtBr, true)).ToList(),
                    porPagamento[x.Key].OrderBy(p => p.RecebidoEm ?? p.Competencia).ToList(),
                    VenceEm(x.Mes, prazo), TextoDoPrazo(prazo), porGlosa[x.Key].ToList(), SituacaoDoAReceber.Pago);
                return linha with { Situacao = Situacao(linha, prazo, hoje) };
            })
            .ToList();

        var atuais = linhas.Where(l => l.Mes == doMes)
            .OrderBy(l => Ordem(l.Situacao)).ThenByDescending(l => l.Produzido).ThenBy(l => l.Convenio, StringComparer.Create(PtBr, true)).ToList();
        var anteriores = linhas.Where(l => l.Mes < doMes && l.Aberto > 0m)
            .OrderBy(l => l.Mes).ThenBy(l => l.Convenio, StringComparer.Create(PtBr, true)).ToList();
        return new PainelDoAReceber(doMes, atuais, anteriores, Cartoes(atuais, anteriores, hoje), Faixa(atuais));
    }

    private static SituacaoDoAReceber Situacao(LinhaDoAReceber l, PrazoDePagamento? prazo, DateOnly hoje)
    {
        if (l.Recebido > 0m)
        {
            // Com atendimento sem preço, o que entrou a mais pode ser justamente o preço que falta.
            if (l.Recebido - l.Produzido > Tolerancia) return l.SemPreco > 0 ? SituacaoDoAReceber.SemPreco : SituacaoDoAReceber.PagouAMais;
            if (l.Aberto > 0m) return AindaSemPrazo(l.Mes, prazo, hoje) ? SituacaoDoAReceber.SemPrazo : SituacaoDoAReceber.PagouMenos;
            return l.Baixado > 0m ? SituacaoDoAReceber.Encerrado : SituacaoDoAReceber.Pago;
        }
        if (l.Aberto > 0m) return l.VenceEm is { } vence && vence < hoje ? SituacaoDoAReceber.Atrasado : SituacaoDoAReceber.NoPrazo;
        return l.Baixado > 0m ? SituacaoDoAReceber.Encerrado : l.SemPreco > 0 ? SituacaoDoAReceber.SemPreco : SituacaoDoAReceber.Pago;
    }

    private static FaixaDoAReceber Faixa(IReadOnlyList<LinhaDoAReceber> doMes)
        => new(doMes.Sum(l => l.Atendimentos.Count), doMes.Sum(l => l.ComPreco), doMes.Where(l => l.Recebido > 0m).Sum(l => l.ComPreco));

    private static CartoesDoAReceber Cartoes(IReadOnlyList<LinhaDoAReceber> doMes, IReadOnlyList<LinhaDoAReceber> anteriores, DateOnly hoje)
    {
        var abertas = doMes.Where(l => l.Aberto > 0m).Concat(anteriores).ToList();
        var atrasadas = abertas.Where(l => l.VenceEm is { } v && v < hoje).OrderBy(l => l.VenceEm).ToList();
        var noPrazo = abertas.Except(atrasadas).OrderBy(l => l.VenceEm ?? DateOnly.MaxValue).ToList();
        var pagaram = doMes.Where(l => l.Recebido > 0m).Select(l => l.Convenio).ToList();
        return new CartoesDoAReceber(
            doMes.Sum(l => l.Produzido), doMes.Sum(l => l.Atendimentos.Count), doMes.Sum(l => l.SemPreco), doMes.Any(l => l.TemParteSemPreco),
            doMes.Sum(l => l.Recebido), pagaram.Count == 0 ? "nenhum convênio pagou este mês ainda" : Lista(pagaram),
            noPrazo.Sum(l => l.Aberto),
            // O convênio sem data devendo dois meses aparece uma vez só; com data, cada vencimento é um item (D295).
            noPrazo.Count == 0 ? "nada a vencer" : Lista(noPrazo.Select(l => l.VenceEm is { } v ? $"{l.Convenio} vence {v.ToString("dd/MM", PtBr)}" : $"{l.Convenio} sem data").Distinct().ToList()),
            atrasadas.Sum(l => l.Aberto),
            atrasadas.Count == 0 ? "nenhum convênio em atraso" : TextoDoAtraso(atrasadas, hoje));
    }

    private static string TextoDoAtraso(IReadOnlyList<LinhaDoAReceber> atrasadas, DateOnly hoje)
    {
        var pior = atrasadas[0];
        var dias = hoje.DayNumber - pior.VenceEm!.Value.DayNumber;
        var texto = $"{pior.Convenio}, {pior.Mes.ToString("MMMM", PtBr)} · venceu há {Dias(dias)}";
        return atrasadas.Count == 1 ? texto : $"{texto} · +{(atrasadas.Count - 1).ToString(PtBr)}";
    }

    public static string Rotulo(SituacaoDoAReceber s) => s switch
    {
        SituacaoDoAReceber.PagouMenos => "Pagou menos",
        SituacaoDoAReceber.Atrasado => "Atrasado",
        SituacaoDoAReceber.SemPreco => "Sem preço",
        SituacaoDoAReceber.NoPrazo => "No prazo",
        SituacaoDoAReceber.SemPrazo => "Sem prazo cadastrado",
        SituacaoDoAReceber.PagouAMais => "Pagou a mais",
        SituacaoDoAReceber.Encerrado => "Encerrado",
        _ => "Pago"
    };

    public static string Tom(SituacaoDoAReceber s) => s switch
    {
        SituacaoDoAReceber.PagouMenos or SituacaoDoAReceber.Atrasado => "perigo",
        SituacaoDoAReceber.SemPreco => "aviso",
        SituacaoDoAReceber.Pago => "sucesso",
        SituacaoDoAReceber.NoPrazo => "info",
        _ => "neutro"
    };

    /// <summary>
    /// "41 atendimentos de novembro pela tabela: R$ 4.822,60 · entrou R$ 4.610,00 · média de R$ 117,62 por atendimento".
    /// Com atendimento sem preço, "pela tabela" sai e a frase termina em "4 sem preço, fora da soma" (D292).
    /// </summary>
    public static string Conta(LinhaDoAReceber l)
    {
        var partes = new List<string>
        {
            $"{Atendimentos(l.Atendimentos.Count)} de {l.Mes.ToString("MMMM", PtBr)}{PelaTabela(l.SemPreco)}: {l.Produzido.ToString("C2", PtBr)}",
            l.Recebido > 0m ? $"entrou {l.Recebido.ToString("C2", PtBr)}" : "nada recebido ainda"
        };
        if (l.MediaPorAtendimento is { } media) partes.Add($"média de {media.ToString("C2", PtBr)} por atendimento");
        if (l.SemPreco > 0) partes.Add(ForaDaSoma(l.SemPreco, l.TemParteSemPreco));
        return string.Join(" · ", partes);
    }

    /// <summary>"pela tabela" só quando todos os atendimentos têm preço: o cartão e a linha aberta usam a mesma regra (D292).</summary>
    internal static string PelaTabela(int semPreco) => semPreco > 0 ? "" : " pela tabela";

    /// <summary>
    /// "4 sem preço, fora da soma". Quando algum deles tem parte do valor na soma, "4 com parte sem preço, fora da soma",
    /// como nos Demonstrativos: o atendimento está na conta, e só a parte sem preço ficou de fora (D294).
    /// </summary>
    internal static string ForaDaSoma(int semPreco, bool temParte)
        => $"{semPreco.ToString(PtBr)} {(temParte ? "com parte sem preço" : "sem preço")}, fora da soma";

    public static string Atendimentos(int n) => n == 1 ? "1 atendimento" : $"{n.ToString(PtBr)} atendimentos";

    /// <summary>Quanto falta depois do que está sendo digitado; nulo = não falta (ou ainda não dá para ler o valor).</summary>
    public static decimal? FaltaDepoisDe(LinhaDoAReceber l, decimal? entrou)
        => entrou is not > 0m ? null : l.Aberto - entrou.Value is var resta && resta > Tolerancia ? resta : null;

    /// <summary>A planilha da linha aberta: um atendimento por linha.</summary>
    public static (string[] Cabecalho, IReadOnlyList<string[]> Linhas) Planilha(LinhaDoAReceber l, IReadOnlyDictionary<int, string>? quemAtendeu = null)
        => (["Data", "Paciente", "Profissional", "Atendimento", "Pela tabela"],
            l.Atendimentos.Select(a => new[]
            {
                a.Data.ToString("dd/MM/yyyy", PtBr), a.Paciente, quemAtendeu?.GetValueOrDefault(a.AtendimentoId) ?? "", a.Descricao,
                a.SemPreco && a.Previsto <= 0m ? "sem preço" : a.Previsto.ToString("0.00", PtBr)
            }).ToList());

    public static string ChaveDe(string convenio, DateOnly dia) => $"{convenio}|{dia:yyyy-MM}";
    public static DateOnly Primeiro(DateOnly dia) => new(dia.Year, dia.Month, 1);

    private static string Dias(int n) => n == 1 ? "1 dia" : $"{n.ToString(PtBr)} dias";

    private static string Lista(IReadOnlyList<string> itens)
        => itens.Count <= 2 ? string.Join(" e ", itens) : $"{itens[0]}, {itens[1]} e mais {(itens.Count - 2).ToString(PtBr)}";

    /// <summary>O que pede ação vem primeiro; o pago, por último.</summary>
    private static int Ordem(SituacaoDoAReceber s) => (int)s;
}
