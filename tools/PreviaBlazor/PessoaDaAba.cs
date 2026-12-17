// Dados FICTÍCIOS da prévia — nenhuma pessoa real.
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace PreviaBlazor;

/// <summary>
/// DUAS PESSOAS NA PRÉVIA (dez/2026, a bateria da trava da conversa): a aba aberta com <c>/tela/…?como=bruna</c> age no CRM
/// de mentira como a Bruna; sem <c>como</c>, como a Ana (<see cref="CrmDeMentira.Eu"/>). Por aba (Scoped = circuito), lida
/// pela <c>TelaInterativa</c> na abertura. Só a prévia: o app tem um login por máquina, e o CRM, um AgentId por login.
/// </summary>
public sealed class PessoaDaAba
{
    public string? Como { get; set; }
}

/// <summary>Cada atividade da aba (clique, digitação, batida) roda com a pessoa dela em <see cref="CrmDeMentira.QuemAge"/>.</summary>
public sealed class AbaComPessoa(PessoaDaAba pessoa) : CircuitHandler
{
    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
        => async contexto =>
        {
            using var _ = CrmDeMentira.ComoNaAba(() => pessoa.Como);
            await next(contexto);
        };
}
