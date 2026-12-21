using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Clinica.Application.Servicos;

namespace Clinica.Application.Modelos;

/// <summary>Um item da pauta: o alerta do painel, já com a porta que o resolve.</summary>
public sealed record ItemDaPauta(
    AssuntoDirecao Assunto,
    string Titulo,
    string Detalhe,
    GravidadeDirecao Gravidade,
    string Modulo,
    string ChaveDestino,
    string Acao)
{
    /// <summary>De qual meta ou categoria o item fala, quando o assunto tem um item por meta ou categoria.</summary>
    public string? Referencia { get; init; }

    /// <summary>O nome estável do problema: o mesmo amanhã, com outro número. É por ele que se adia.</summary>
    public string Chave => Referencia is { Length: > 0 } r ? $"{Assunto}:{r}" : Assunto.ToString();
}

/// <summary>
/// O que a direção decidiu sobre um item da pauta. Adiado: some até o dia. Dispensado: some enquanto o problema for o
/// MESMO (<see cref="Retrato"/>), por no máximo <see cref="RegraDaPauta.DiasDaDispensa"/> dias.
/// </summary>
public sealed record DecisaoDaPauta(
    string Chave,
    string Titulo,
    string Retrato,
    GravidadeDirecao Gravidade,
    DateOnly Quando,
    string Quem,
    DateOnly? AdiadoAte = null,
    string? Motivo = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Dispensado => AdiadoAte is null;
}

/// <summary>Um item fora da vista, com a decisão que o tirou.</summary>
public sealed record ItemForaDaPauta(ItemDaPauta Item, DecisaoDaPauta Decisao);

/// <summary>A pauta depois das decisões: o que pede ação agora e o que foi adiado ou dispensado.</summary>
public sealed record PautaDecidida(IReadOnlyList<ItemDaPauta> AVista, IReadOnlyList<ItemForaDaPauta> Fora);

/// <summary>
/// A regra de adiar e dispensar (dez/2026), pura. Nada some para sempre:
/// <list type="bullet">
/// <item>o adiado volta no dia escolhido (no máximo <see cref="MaximoDeDias"/> dias);</item>
/// <item>o dispensado volta quando o problema muda (outra quantidade, outro valor) ou depois de
/// <see cref="DiasDaDispensa"/> dias;</item>
/// <item>os dois voltam na hora se a gravidade SUBIU: adiar "3 pacientes devendo" não pode esconder a dívida que passou
/// de 90 dias.</item>
/// </list>
/// A decisão vale para a clínica, não para a pessoa: quem abre a Visão geral vê o que foi tirado, por quem e por quê.
/// </summary>
public static class RegraDaPauta
{
    public const int DiasDaDispensa = 30, MaximoDeDias = 60, MotivoMinimo = 3, MotivoMaximo = 200;

    /// <summary>
    /// A assinatura do problema. A meta em risco e o teto do mês mudam a projeção todo dia sem deixar de ser o mesmo
    /// problema: neles vale o mês e a frase do título. Nos outros, o título e o detalhe já trazem a quantidade e o valor.
    /// </summary>
    public static string Retrato(ItemDaPauta item, DateOnly hoje)
    {
        var texto = item.Assunto is AssuntoDirecao.MetaEmRisco or AssuntoDirecao.OrcamentoEstourado
            ? $"{hoje.Year}-{hoje.Month}|{item.Titulo}"
            : $"{item.Titulo}|{item.Detalhe}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto)))[..16];
    }

    /// <summary>A decisão ainda tira este item da vista hoje?</summary>
    public static bool Vale(DecisaoDaPauta d, ItemDaPauta item, DateOnly hoje)
        => d.Chave == item.Chave && item.Gravidade <= d.Gravidade && !Venceu(d, hoje)
           && (!d.Dispensado || d.Retrato == Retrato(item, hoje));

    /// <summary>A decisão passou do prazo e pode sair do registro.</summary>
    public static bool Venceu(DecisaoDaPauta d, DateOnly hoje)
        => d.AdiadoAte is { } ate ? ate <= hoje : d.Quando.AddDays(DiasDaDispensa) <= hoje;

    public static PautaDecidida Separar(IReadOnlyList<ItemDaPauta> itens, IReadOnlyList<DecisaoDaPauta> decisoes, DateOnly hoje)
    {
        var aVista = new List<ItemDaPauta>();
        var fora = new List<ItemForaDaPauta>();
        foreach (var item in itens)
        {
            if (decisoes.LastOrDefault(d => Vale(d, item, hoje)) is { } decisao) fora.Add(new(item, decisao));
            else aVista.Add(item);
        }
        return new PautaDecidida(aVista, fora);
    }

    /// <summary>O registro novo: sem as decisões vencidas e sem a anterior do mesmo item.</summary>
    public static IReadOnlyList<DecisaoDaPauta> Com(IEnumerable<DecisaoDaPauta> atuais, DecisaoDaPauta nova, DateOnly hoje)
        => Sem(atuais, nova.Chave, hoje).Append(nova).ToList();

    public static IReadOnlyList<DecisaoDaPauta> Sem(IEnumerable<DecisaoDaPauta> atuais, string chave, DateOnly hoje)
        => atuais.Where(d => d.Chave != chave && !Venceu(d, hoje)).ToList();

    /// <summary>Por que a data não serve, ou nulo quando serve.</summary>
    public static string? ErroDaData(DateOnly? ate, DateOnly hoje) => ate switch
    {
        null => "Escolha o dia em que o item volta.",
        { } d when d <= hoje => "Escolha um dia depois de hoje.",
        { } d when d > hoje.AddDays(MaximoDeDias) => $"Adie por no máximo {MaximoDeDias} dias.",
        _ => null
    };

    public static string? ErroDoMotivo(string? motivo) => (motivo?.Trim().Length ?? 0) switch
    {
        < MotivoMinimo => "Escreva o motivo, em poucas palavras.",
        > MotivoMaximo => $"O motivo passa de {MotivoMaximo} letras.",
        _ => null
    };

    /// <summary>"adiado até 28/12/2026 por ana", "dispensado em 21/12/2026 por ana: já negociado".</summary>
    public static string Frase(DecisaoDaPauta d)
    {
        static string Dia(DateOnly x) => x.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        return d.AdiadoAte is { } ate
            ? $"adiado até {Dia(ate)} por {d.Quem}"
            : $"dispensado em {Dia(d.Quando)} por {d.Quem}: {d.Motivo}";
    }
}
