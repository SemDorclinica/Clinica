namespace Clinica.Ui.Blazor.Hospedagem;

/// <summary>
/// "Abra esta tela já em Receber compra": a ação escolhida no Ctrl K (21/12/2026). Um pedido só, e ler LIMPA — pedido
/// órfão abriria o formulário na próxima visita à tela. Cada tela consome só as ações DELA (o pedido de outra fica). A
/// tela que já estava à vista não recebe o sinal de volta do palco: por isso o pedido também avisa
/// (<see cref="Mudou"/>). Quem abre o formulário é a tela, com a permissão dela conferida como no botão.
/// </summary>
public sealed class PedidoDeAcao
{
    private readonly object _trava = new();
    private string? _acao;

    /// <summary>Chegou um pedido novo.</summary>
    public event Action? Mudou;

    public void Definir(string acao)
    {
        lock (_trava) _acao = acao;
        Mudou?.Invoke();
    }

    /// <summary>Lê e LIMPA o pedido, se for uma das ações da tela que pergunta; nulo quando não há ou não é dela.</summary>
    public string? Consumir(params string[] daTela)
    {
        lock (_trava)
        {
            if (_acao is not { } acao || !daTela.Contains(acao)) return null;
            _acao = null;
            return acao;
        }
    }
}
