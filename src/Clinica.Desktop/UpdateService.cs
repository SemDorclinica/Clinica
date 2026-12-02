using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace Clinica.Desktop;

/// <summary>
/// Atualização automática via Velopack: verifica se há versão nova, baixa em segundo plano e
/// agenda a instalação para o FECHAMENTO do app — a próxima abertura já entra atualizada, sem
/// baixar exe manualmente. Desde dez/2026 (pedido do dono) nada reinicia o app na abertura; só o
/// botão "Atualizar", por escolha de quem usa. O fluxo e a trava contra o laço de atualização são
/// os mesmos dos apps da suíte (<see cref="Clinica.Atualizacao.AtualizacaoAoFechar"/>).
/// Só funciona no app INSTALADO pelo Setup.exe das Releases; o exe portátil
/// (publish-exe.bat / artefato do CI) não se atualiza.
/// </summary>
public static class UpdateService
{
    // De onde vem a atualização: Clinica.Atualizacao.FonteAtualizacaoGithub (repositório público só de
    // instaladores desde nov/2026, com o Clinica como reserva na transição — docs/atualizacoes.md).

    private static readonly Clinica.Atualizacao.AtualizacaoAoFechar Fluxo = new(
        new Clinica.Atualizacao.TravaDeAtualizacao(Clinica.Atualizacao.TravaDeAtualizacao.ArquivoPadrao("Clinica.Faturamento")),
        Configuracao.LogErros.Registrar);

    // Atualização já baixada em segundo plano e agendada para o fechamento (WaitExitThenApplyUpdates).
    // Guardadas para que o botão "Atualizar" possa aplicá-la NA HORA (ApplyUpdatesAndRestart).
    private static UpdateManager? _mgrPreparado;
    private static UpdateInfo? _updatePreparado;

    /// <summary>Versão instalada atual (ex.: "1.0.9"), ou nulo no exe portátil/dev.</summary>
    public static string? VersaoInstalada
    {
        get
        {
            try
            {
                var mgr = new UpdateManager(new Clinica.Atualizacao.FonteAtualizacaoGithub());
                return mgr.IsInstalled ? mgr.CurrentVersion?.ToString() : null;
            }
            catch (Exception ex)
            {
                Configuracao.LogErros.Registrar("Atualização — versão instalada não pôde ser lida", ex);
                return null;
            }
        }
    }

    /// <summary>
    /// Verificação em segundo plano (ciclo periódico com o app aberto): baixa a próxima
    /// versão e retorna o número dela (para avisar o usuário), ou nulo se já está
    /// atualizado / portátil / offline. A aplicação acontece ao fechar o app.
    /// </summary>
    public static async Task<string?> VerificarEBaixarAsync()
    {
        if (Fluxo.Agendada is not null)
            return null; // já há uma versão baixada aguardando o próximo fechamento

        try
        {
            var mgr = new UpdateManager(new Clinica.Atualizacao.FonteAtualizacaoGithub());
            var atualizador = new Clinica.Atualizacao.AtualizadorVelopack(mgr);

            // Procura, confere a trava, baixa e agenda para o fechamento (sem reabrir o app).
            var versao = await Fluxo.VerificarAsync(atualizador);
            if (versao is null)
                return null;

            // Guarda o download pronto para o botão "Atualizar" poder aplicar na hora, se o usuário quiser.
            _mgrPreparado = mgr;
            _updatePreparado = atualizador.Achada;
            return versao;
        }
        catch (Exception ex)
        {
            // Falha (offline, GitHub fora etc.) nunca impede o uso, mas fica no log.
            Configuracao.LogErros.Registrar("Atualização — download em segundo plano falhou", ex);
            return null;
        }
    }

    /// <summary>
    /// Aplica NA HORA a atualização já baixada em segundo plano (por <see cref="VerificarEBaixarAsync"/>)
    /// e reinicia o app já atualizado. Usado pelo botão "Atualizar"; se ninguém chamar, o mesmo download
    /// é aplicado ao fechar o app (já agendado). Nunca lança.
    /// </summary>
    public static void AplicarEReiniciar()
    {
        try
        {
            if (_mgrPreparado is { } mgr && _updatePreparado is { } up)
                mgr.ApplyUpdatesAndRestart(up); // encerra este processo e reabre atualizado
        }
        catch (Exception ex)
        {
            // Se a aplicação imediata falhar, a versão segue agendada para o fechamento.
            Configuracao.LogErros.Registrar("Atualização — aplicação imediata falhou", ex);
        }
    }
}
