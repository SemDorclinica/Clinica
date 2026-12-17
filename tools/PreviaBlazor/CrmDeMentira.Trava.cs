// Dados FICTÍCIOS da prévia — nenhuma pessoa real, nenhum telefone real.
using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;

namespace PreviaBlazor;

/// <summary>
/// A TRAVA DA CONVERSA na prévia (dez/2026), a mesma regra do CRM (<c>semdor-crm/src/Clinica.Crm/TravaDaConversa.cs</c>):
/// a conversa fica com quem digitou ou enviou por último, por 15 minutos depois da última atividade; ninguém fura; o
/// Resolver de quem a tem solta; automática e mensagem do paciente não mexem nela. O 409 leva a frase e a trava
/// (<see cref="RecusaDoCrm.Trava"/>), como o <c>AppLockedError</c> que o cliente HTTP lê.
/// <para><b>Duas pessoas na prévia</b>: cada aba age como quem o endereço diz (<c>/tela/…?como=bruna</c>, ver
/// <see cref="AbaComPessoa"/>); sem <c>como</c>, é a <see cref="Eu"/> (Ana). Na semente, a Bruna está respondendo a
/// Alzira (a que espera desde ontem) — a faixa e o selo aparecem já. <see cref="PassarTempo"/> é o "15 minutos depois"
/// da bateria (<c>POST /previa/passar-tempo</c>), sem esperar o relógio.</para>
/// </summary>
public sealed partial class CrmDeMentira
{
    /// <summary>15 minutos depois da última atividade de quem tem a trava (o mesmo número do CRM).</summary>
    public static readonly TimeSpan DuracaoDaTrava = TimeSpan.FromMinutes(15);

    private static readonly AsyncLocal<Func<string?>?> _quemNaAba = new();

    /// <summary>
    /// Quem age nesta chamada: a pessoa da aba (<c>?como=</c>), se for uma das agentes da prévia; senão a <see cref="Eu"/>.
    /// </summary>
    public static string QuemAge => _quemNaAba.Value?.Invoke() is { Length: > 0 } q && Agentes.Any(a => a.Id == q) ? q : Eu;

    /// <summary>Faz <paramref name="quem"/> responder por <see cref="QuemAge"/> neste fluxo (a atividade da aba) até o descarte.</summary>
    public static IDisposable ComoNaAba(Func<string?> quem)
    {
        var anterior = _quemNaAba.Value;
        _quemNaAba.Value = quem;
        return new Devolver(() => _quemNaAba.Value = anterior);
    }

    private sealed class Devolver(Action acao) : IDisposable { public void Dispose() => acao(); }

    private sealed record TravaGuardada(string Agente, DateTimeOffset Ate, DateTimeOffset Mudou);

    private readonly Dictionary<string, TravaGuardada> travas = new(StringComparer.Ordinal);

    /// <summary>
    /// A Bruna respondendo a Alzira desde que este CRM de mentira nasceu: solta 15 min depois (ou no Resolver dela). A conta é
    /// do NASCIMENTO, não do <see cref="RelogioDaPrevia.Inicio"/>: na suíte o início é o do processo, e a tela aberta 16 min
    /// depois achava a trava vencida (dez/2026, a primeira rodada das famílias). Na prévia os dois são o mesmo minuto.
    /// </summary>
    private void SemearTrava()
    {
        var agora = DateTimeOffset.UtcNow;
        var cheio = new DateTimeOffset(agora.Year, agora.Month, agora.Day, agora.Hour, agora.Minute, 0, TimeSpan.Zero);
        travas[Ids.Alzira] = new("bruna", cheio + DuracaoDaTrava, DateTimeOffset.MinValue); // já estava lá: o ?desde= não a traz como novidade
    }

    /// <summary>Põe a trava de <paramref name="agente"/> na conversa, como se ela tivesse acabado de digitar (testes e bateria).</summary>
    public void Travar(string conversaId, string agente)
    {
        lock (trava) { var agora = DateTimeOffset.UtcNow; travas[Achar(conversaId).Id] = new(agente, agora + DuracaoDaTrava, agora); }
    }

    /// <summary>"15 minutos depois" sem esperar: cada trava vence <paramref name="tempo"/> antes, e a linha volta no ?desde=.</summary>
    public void PassarTempo(TimeSpan tempo)
    {
        lock (trava)
        {
            var agora = DateTimeOffset.UtcNow;
            foreach (var (id, t) in travas.ToList()) travas[id] = t with { Ate = t.Ate - tempo, Mudou = agora };
        }
    }

    /// <summary>A trava de OUTRA pessoa que vale agora, como o CRM a devolve (nula: sem trava, vencida ou de quem pergunta).</summary>
    private AppConversationLock? TravaDeOutra(Conversa c)
        => travas.TryGetValue(c.Id, out var t) && t.Ate > DateTimeOffset.UtcNow && t.Agente != QuemAge
            ? new AppConversationLock(t.Agente, Nome(t.Agente), t.Ate) : null;

    private bool TravaMudouDesde(Conversa c, DateTimeOffset desde) => travas.TryGetValue(c.Id, out var t) && t.Mudou > desde;

    /// <summary>A recusa do CRM: 409 com a frase do <c>TravaDaConversa.Frase</c> e a trava junto.</summary>
    private void ConferirTrava(Conversa c)
    {
        if (TravaDeOutra(c) is { } outra)
            throw new RecusaDoCrm($"{TravaDaConversaNoApp.Titulo(outra)}. Libera às {TravaDaConversaNoApp.Hora(outra.Until)} se parar de responder.", 409)
                { Trava = outra };
    }

    /// <summary>Envio de quem age: confere e toma (ou renova) a trava por 15 minutos.</summary>
    private void TravarParaResponder(Conversa c)
    {
        ConferirTrava(c);
        var agora = DateTimeOffset.UtcNow;
        travas[c.Id] = new(QuemAge, agora + DuracaoDaTrava, agora);
    }

    /// <summary>O pulso de "escrevendo": devolve a trava de outra pessoa; sem ela, toma ou renova.</summary>
    private AppConversationLock? PulsarTrava(Conversa c)
    {
        if (TravaDeOutra(c) is { } outra) return outra;
        var agora = DateTimeOffset.UtcNow;
        travas[c.Id] = new(QuemAge, agora + DuracaoDaTrava, agora);
        return null;
    }

    /// <summary>Resolver de quem tem a trava (ainda valendo) a solta já.</summary>
    private void LiberarTrava(Conversa c)
    {
        var agora = DateTimeOffset.UtcNow;
        if (travas.TryGetValue(c.Id, out var t) && t.Agente == QuemAge && t.Ate > agora) travas[c.Id] = t with { Ate = agora, Mudou = agora };
    }
}
