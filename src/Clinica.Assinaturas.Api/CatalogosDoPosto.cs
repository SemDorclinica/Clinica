using Clinica.Infrastructure;
namespace Clinica.Assinaturas.Api;

/// <summary>
/// OS CATÁLOGOS EM MEMÓRIA DO POSTO (homologação 11/12/2026, R8-B1 e R34-A1 da Recepção).
///
/// O posto conclui atendimentos e gera as guias pelo MESMO <c>AtendimentoService</c> dos apps, e
/// o motor pergunta ao <c>CatalogoConvenios</c> (cache estático) se o convênio da ficha gera guia.
/// Nos apps quem enche o cache é a abertura; na gestão, <c>CatalogosDaGestao</c>. Este processo não
/// tinha carga nenhuma: a ficha "Particular" caía no palpite do cache vazio, a conferência da
/// médica dizia "Unimed Costa do Sol (Padrão)" e a guia nascia "A faturar". Mesmo desenho da
/// gestão: primeira carga antes de aceitar conexões e releitura periódica (o processo vive semanas).
/// </summary>
public sealed class CatalogosDoPosto(IServiceProvider servicos, ILogger<CatalogosDoPosto> log) : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan IntervaloNaFalha = TimeSpan.FromSeconds(5);
    private bool _carregado;

    /// <summary>Relê convênios, modalidades e especialidades. Falso quando o banco não respondeu.</summary>
    public async Task<bool> RecarregarAsync(CancellationToken ct = default)
    {
        try
        {
            await AberturaDoBanco.RecarregarCatalogosAsync(servicos, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Só o TIPO: a mensagem de uma exceção de banco pode carregar dado.
            log.LogWarning("Catálogos do posto não puderam ser lidos ({Tipo}); nova tentativa em instantes.", ex.GetType().Name);
            return false;
        }
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _carregado = await RecarregarAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(_carregado ? Intervalo : IntervaloNaFalha, stoppingToken);
                _carregado = await RecarregarAsync(stoppingToken) || _carregado;
            }
        }
        catch (OperationCanceledException) { }
    }
}
