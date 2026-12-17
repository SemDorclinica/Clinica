using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Crm.Contracts;

namespace Clinica.Ui.Blazor.Telas;

/// <summary>
/// A TRAVA DA CONVERSA NA TELA (dez/2026, decisão do dono: "duas pessoas diferentes não podem responder a mesma conversa").
/// O CRM decide (na mesma escrita do envio) e devolve a trava de OUTRA pessoa na lista, na conversa, no pulso de "digitando"
/// e no 409; aqui a tela guarda a última notícia (<see cref="TravasNaTela"/>) e, com ela, troca o campo pela faixa
/// "Bruna está respondendo esta conversa", põe o selo na linha e barra na entrada TODO caminho que iria ao paciente — texto,
/// áudio, anexo, modelo, endereço/contato/serviço, reação, "enviar mais tarde", reenviar e "Enviar estes horários". A nota
/// interna continua. Nenhum botão fura a trava: ela solta sozinha (15 min sem atividade de quem a tem) ou no Resolver dela.
/// Vale igual na aba, na gaveta da Agenda do dia e na Fila 360 — as três são esta tela.
/// </summary>
public partial class ConversasDoWhatsApp
{
    private readonly TravasNaTela _travas = new();

    /// <summary>A trava de outra pessoa que vale agora nesta conversa (nula: pode responder).</summary>
    private AppConversationLock? TravaDe(ConversaDoWhatsApp c) => _travas.De(c.Conversa?.Id, WhatsAppDaRecepcaoService.Agora);

    private AppConversationLock? TravaDaLinha(string conversaId) => _travas.De(conversaId, WhatsAppDaRecepcaoService.Agora);

    /// <summary>
    /// A segunda barreira de todo envio ao paciente: com a trava de outra pessoa, não chama o CRM e diz por quê, inline.
    /// (A primeira é a tela — o campo vira a faixa, os botões ficam desligados; a terceira é o 409 do CRM, na corrida.)
    /// </summary>
    private bool Travada(ConversaDoWhatsApp c)
    {
        if (TravaDe(c) is not { } trava) return false;
        Recado(TravaDaConversaNoApp.Frase(trava), "atencao");
        _popover = Popover.Nenhum;
        return true;
    }

    /// <summary>O 409 da trava chegou (corrida: a outra pessoa enviou antes): a faixa aparece já, com a frase do CRM.</summary>
    private void SoubeDaTrava(string conversaId, RecusaDoCrm recusa)
    {
        _travas.Souber(conversaId, recusa.Trava);
        _popover = Popover.Nenhum;
        Recado(recusa.Message, "atencao");
    }

    /// <summary>Tira o balão local de um envio que o CRM recusou pela trava: ele não saiu, e o texto volta ao rascunho.</summary>
    private void TirarEnvio(string conversaId, string envioId)
    {
        if (!_envios.TryGetValue(conversaId, out var p)) return;
        p.RemoveAll(x => x.Id == envioId);
        if (p.Count == 0) _envios.Remove(conversaId);
        if (_aberta is not { Conversa: { } c } a || c.Id != conversaId) return;
        _aberta = WhatsAppDaRecepcaoService.Compor(a.Dados with { Conversa = EnvioNaHora.Juntar(c with { Messages = c.Messages.Where(x => x.Id != envioId).ToArray() }, p) },
            WhatsAppDaRecepcaoService.Agora);
    }
}
