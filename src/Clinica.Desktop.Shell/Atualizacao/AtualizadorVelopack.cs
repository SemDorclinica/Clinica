using Velopack;

namespace Clinica.Atualizacao;

/// <summary>
/// O <see cref="IAtualizadorDoApp"/> de verdade, sobre o <see cref="UpdateManager"/> do Velopack. Quem cria
/// o <see cref="UpdateManager"/> (e escolhe a fonte) é o chamador: <c>AtualizadorSuite</c> e o
/// <c>UpdateService</c> do faturamento.
/// </summary>
public sealed class AtualizadorVelopack(UpdateManager mgr) : IAtualizadorDoApp
{
    private UpdateInfo? achada;

    public UpdateManager Gerenciador => mgr;

    /// <summary>A versão baixada por <see cref="BaixarAsync"/> (o botão "Atualizar" do faturamento a aplica na hora).</summary>
    public UpdateInfo? Achada => achada;

    public string? VersaoInstalada => mgr.IsInstalled ? mgr.CurrentVersion?.ToString() : null;

    public async Task<string?> ProcurarAsync()
    {
        achada = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
        return achada?.TargetFullRelease.Version.ToString();
    }

    public Task BaixarAsync() => achada is null
        ? throw new InvalidOperationException("Nada a baixar: procure antes.")
        : mgr.DownloadUpdatesAsync(achada);

    /// <summary>
    /// <c>restart: false</c> — quem fechou o app não o vê reabrir sozinho; e uma instalação que falha não
    /// relança a versão antiga (o laço de out/2026). A próxima abertura, pela pessoa, já entra atualizada.
    /// </summary>
    public void InstalarAoFechar()
    {
        if (achada is null) throw new InvalidOperationException("Nada a instalar: procure e baixe antes.");
        mgr.WaitExitThenApplyUpdates(achada.TargetFullRelease, silent: false, restart: false);
    }
}
