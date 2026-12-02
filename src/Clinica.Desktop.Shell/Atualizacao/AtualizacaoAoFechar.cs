namespace Clinica.Atualizacao;

/// <summary>
/// O que o fluxo de atualização pede ao Velopack. De propósito NÃO há "instalar agora e reiniciar":
/// na abertura e no ciclo periódico, o único jeito de instalar é ao fechar (<see cref="InstalarAoFechar"/>).
/// A implementação real é <c>AtualizadorVelopack</c>; os testes usam uma de mentira.
/// </summary>
public interface IAtualizadorDoApp
{
    /// <summary>Versão instalada, ou <c>null</c> no exe portátil/dev (que não se atualiza).</summary>
    string? VersaoInstalada { get; }

    /// <summary>A versão que o feed oferece acima da instalada, ou <c>null</c>.</summary>
    Task<string?> ProcurarAsync();

    /// <summary>Baixa a versão achada pelo último <see cref="ProcurarAsync"/>.</summary>
    Task BaixarAsync();

    /// <summary>Entrega ao Velopack a instalação para quando o app fechar, SEM reabri-lo depois.</summary>
    void InstalarAoFechar();
}

/// <summary>
/// ATUALIZAÇÃO SÓ EM SEGUNDO PLANO E INSTALAÇÃO AO FECHAR (dez/2026, pedido do dono). Um fluxo para a
/// abertura e para o ciclo periódico: procura, confere a <see cref="TravaDeAtualizacao"/>, baixa e agenda
/// a instalação para o fechamento. Nada aqui reinicia o app nem segura a abertura: quem chama não espera
/// (<c>_ = ...</c>) e a próxima abertura já entra na versão nova.
///
/// Nunca lança: falha de rede vai para o log e a próxima volta tenta de novo.
/// </summary>
public sealed class AtualizacaoAoFechar(TravaDeAtualizacao trava, Action<string, Exception> registrar, Func<DateTime>? agoraUtc = null)
{
    private readonly SemaphoreSlim exclusao = new(1, 1);
    private readonly Func<DateTime> agora = agoraUtc ?? (() => DateTime.UtcNow);
    private int conferiuAbertura;
    private string? ultimoMotivo;

    /// <summary>A versão já entregue ao Velopack nesta sessão (instala ao fechar), ou <c>null</c>.</summary>
    public string? Agendada { get; private set; }

    /// <summary>
    /// Procura, baixa e agenda para o fechamento. Devolve a versão agendada AGORA (para o aviso na tela),
    /// ou <c>null</c>. A primeira chamada da sessão confere se a instalação da sessão anterior falhou.
    /// </summary>
    public async Task<string?> VerificarAsync(IAtualizadorDoApp app)
    {
        if (Agendada is not null) return null;
        await exclusao.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Agendada is not null) return null;
            if (app.VersaoInstalada is not { } instalada) return null; // portátil: não se atualiza

            if (Interlocked.Exchange(ref conferiuAbertura, 1) == 0
                && trava.ConferirAbertura(instalada, agora()) is { } falhou)
                registrar("Atualização — a instalação ao fechar não aconteceu", new InvalidOperationException(falhou));

            if (await app.ProcurarAsync().ConfigureAwait(false) is not { } alvo) return null;

            if (trava.MotivoParaNaoAgendar(instalada, alvo, agora()) is { } motivo)
            {
                // O ciclo volta a cada 30 min: o mesmo motivo vai ao log uma vez só.
                if (motivo != ultimoMotivo)
                    registrar("Atualização — não agendada", new InvalidOperationException(motivo));
                ultimoMotivo = motivo;
                return null;
            }

            await app.BaixarAsync().ConfigureAwait(false);
            trava.Registrar(instalada, alvo, agora());
            app.InstalarAoFechar();
            Agendada = alvo;
            return alvo;
        }
        catch (Exception ex)
        {
            registrar("Atualização — verificação em segundo plano falhou", ex);
            return null;
        }
        finally { exclusao.Release(); }
    }
}
