namespace Clinica.Ui.Blazor.Hospedagem;

/// <summary>
/// "Abra a Agenda do dia neste dia, com este profissional" — o clique na célula da matriz da
/// Visão geral (out/2026). Um pedido só; ler LIMPA (pedido órfão abriria o dia de ontem na
/// próxima vez que alguém entrasse na aba Dia). Quem consome é a <c>AgendaDoDia</c>, na
/// abertura e na volta à aba.
/// </summary>
public sealed class PedidoDaAgendaDoDia
{
    private readonly object _trava = new();
    private (DateOnly Dia, int? ProfissionalId)? _pedido;

    public void Definir(DateOnly dia, int? profissionalId)
    {
        lock (_trava) _pedido = (dia, profissionalId);
    }

    private bool _soVencidos;

    /// <summary>
    /// O atalho da faixa de vencidos da Visão geral (dez/2026): o dia abre já recortado em "só
    /// vencidos". Fica FORA do par dia/profissional para não mudar o contrato do hospedeiro WPF —
    /// quem marca chama isto ANTES do <c>AbrirDiaAsync</c> e, se a navegação falhar, o consome.
    /// </summary>
    public void PedirSoVencidos()
    {
        lock (_trava) _soVencidos = true;
    }

    /// <summary>Lê e LIMPA o "só vencidos".</summary>
    public bool ConsumirSoVencidos()
    {
        lock (_trava)
        {
            var v = _soVencidos;
            _soVencidos = false;
            return v;
        }
    }

    public (DateOnly Dia, int? ProfissionalId)? Consumir()
    {
        lock (_trava)
        {
            var p = _pedido;
            _pedido = null;
            return p;
        }
    }
}
