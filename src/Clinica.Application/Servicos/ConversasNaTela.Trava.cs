using System.Globalization;
using Clinica.Crm.Contracts;

namespace Clinica.Application.Servicos;

/// <summary>
/// A TRAVA DA CONVERSA na tela dos apps (dez/2026, decisão do dono: "duas pessoas diferentes não podem responder a mesma
/// conversa"). Quem decide é o CRM, na MESMA escrita do envio (<c>semdor-crm/src/Clinica.Crm/TravaDaConversa.cs</c>): a
/// conversa fica com quem digitou ou enviou por último, por 15 minutos depois da última atividade, e ninguém fura — nem o
/// Gerente. Aqui mora só o que a tela MOSTRA dela: a faixa no lugar do campo, o selo da lista e a frase do 409.
/// <para>O CRM só manda a trava quando ela é de OUTRA pessoa (<see cref="AppConversationLock"/>); a tela não compara agente.
/// Uma trava vencida (o <see cref="AppConversationLock.Until"/> passou) vale como nenhuma: a faixa some na próxima batida,
/// sem esperar o CRM.</para>
/// </summary>
public static class TravaDaConversaNoApp
{
    /// <summary>O código estável do 409 da trava (<c>AppLockedError.Code</c>), igual nas duas pontas.</summary>
    public const string Codigo = "conversa-travada";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A trava que ainda vale agora, ou nula (sem trava, ou vencida).</summary>
    public static AppConversationLock? Vigente(AppConversationLock? trava, DateTimeOffset agora)
        => trava is { } t && t.Until > agora ? t : null;

    /// <summary>"Patrycia está respondendo esta conversa" — o título da faixa.</summary>
    public static string Titulo(AppConversationLock trava) => $"{Quem(trava)} está respondendo esta conversa";

    /// <summary>
    /// "Libera às 14:32 se parar de responder" — a segunda linha da faixa, na hora da clínica, arredondada PARA CIMA ao minuto
    /// (a mesma conta do CRM): 14:31:20 vira 14:32, para a faixa nunca prometer uma hora em que a trava ainda vale.
    /// Sem pronome: o nome não diz como a pessoa se trata.
    /// </summary>
    public static string Libera(AppConversationLock trava) => $"Libera às {Hora(trava.Until)} se parar de responder";

    /// <summary>"Patrycia respondendo" — o selo curto da linha da lista.</summary>
    public static string Selo(AppConversationLock trava) => $"{Quem(trava)} respondendo";

    /// <summary>
    /// A dica do Resolver de quem NÃO tem a trava (QA da Design, rodada 3): resolver tira a conversa da lista, mas a trava é
    /// de quem responde e só o Resolver DELA a solta.
    /// </summary>
    public static string ResolverSemSoltar(AppConversationLock trava) => $"Tira a conversa da lista, mas não solta a trava: {Quem(trava)} continua respondendo";

    /// <summary>A frase do 409 quando a recusa não trouxe a própria (app novo, CRM antigo não manda trava; aqui é só a reserva).</summary>
    public static string Frase(AppConversationLock trava) => $"{Titulo(trava)}. {Libera(trava)}. Use a nota interna para falar com a equipe.";

    /// <summary>A hora em que a trava solta, no relógio da clínica, arredondada para cima ao minuto.</summary>
    public static string Hora(DateTimeOffset ate)
    {
        var naClinica = ConversasNaTela.NaClinica(ate);
        var cheio = new DateTimeOffset(naClinica.Year, naClinica.Month, naClinica.Day, naClinica.Hour, naClinica.Minute, 0, naClinica.Offset);
        if (cheio < naClinica) cheio = cheio.AddMinutes(1);
        return cheio.ToString("HH:mm", PtBr);
    }

    private static string Quem(AppConversationLock trava) => ConversasNaTela.PrimeiroNomeOu(trava.Name, "Outra pessoa da equipe");
}

/// <summary>
/// A ÚLTIMA NOTÍCIA da trava de cada conversa, como a tela a soube: a lista (a batida de 7 s e a leitura inteira), a conversa
/// aberta, o pulso de "digitando" e o 409 de um envio. Cada fonte sobrescreve a anterior — a mais nova vale. Na batida, só
/// as linhas que o <c>?desde=</c> TROUXE contam (o <see cref="WhatsAppDaRecepcaoService.Juntar"/> mantém a mesma referência
/// das que não mudaram): uma linha velha não desfaz o 409 que chegou depois dela.
/// </summary>
public sealed class TravasNaTela
{
    private readonly Dictionary<string, AppConversationLock?> _ultima = new(StringComparer.Ordinal);

    /// <summary>A conversa aberta, o pulso, o 409 ou a resposta de um envio disseram a trava (nula: não há trava de outra).</summary>
    public void Souber(string? conversaId, AppConversationLock? trava)
    {
        if (!string.IsNullOrEmpty(conversaId)) _ultima[conversaId] = trava;
    }

    /// <summary>A lista foi relida: <paramref name="antes"/> nulo é a leitura inteira (todas contam); senão, só as linhas novas.</summary>
    public void DaLista(IReadOnlyList<AppConversationSummary>? antes, IReadOnlyList<AppConversationSummary> depois)
    {
        var velhas = antes is null ? null : new HashSet<AppConversationSummary>(antes, ReferenceEqualityComparer.Instance);
        foreach (var linha in depois)
            if (velhas is null || !velhas.Contains(linha)) _ultima[linha.Id] = linha.Lock;
    }

    /// <summary>A trava de outra pessoa que vale AGORA nesta conversa, ou nula.</summary>
    public AppConversationLock? De(string? conversaId, DateTimeOffset agora)
        => conversaId is { Length: > 0 } && _ultima.TryGetValue(conversaId, out var t) ? TravaDaConversaNoApp.Vigente(t, agora) : null;
}
