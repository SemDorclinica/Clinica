using Microsoft.JSInterop;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>
/// A pergunta "você está aí?" da tela (D260, homologação de 23/12/2026). Quando um evento passa de 5 s sem
/// resposta, o gestao-web.js chama isto pela mesma conexão, na mesma fila dos cliques: a resposta separa a
/// gravação demorada (o servidor responde) da rede presa, que ganha o aviso "O servidor não está respondendo".
/// </summary>
public static class SinalDeVida
{
    /// <summary>Só responder já basta: não lê nem grava nada.</summary>
    [JSInvokable]
    public static void Aqui() { }
}
