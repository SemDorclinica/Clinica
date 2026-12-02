using Clinica.Desktop.Shell.Configuracao;
using Velopack;

namespace Clinica.Desktop.Shell;

/// <summary>
/// Auto-update dos apps da suíte (Recepção, Financeiro, Gerente Geral) via
/// Velopack, da mesma fonte do faturamento (<see cref="Clinica.Atualizacao.FonteAtualizacao"/>: o
/// domínio da clínica, com o GitHub de antes como reserva).
///
/// Cada app tem seu próprio <b>canal</b> de release (definido no <c>vpk pack</c>), e é o
/// canal que separa as versões dentro da mesma release do GitHub: o app instalado só
/// enxerga o <c>releases.&lt;canal&gt;.json</c> dele. O faturamento continua no canal
/// padrão (<c>win</c>) — é o que preserva as instalações que já existem.
///
/// Dez/2026 (pedido do dono): a atualização é SÓ em segundo plano e a instalação é SÓ ao
/// fechar — a abertura não espera rede nem reinicia o app. O fluxo e a trava contra o laço de
/// atualização (uma tentativa por versão por dia, nunca versão igual ou menor) moram em
/// <see cref="Clinica.Atualizacao.AtualizacaoAoFechar"/> e <see cref="Clinica.Atualizacao.TravaDeAtualizacao"/>,
/// com teste. A verificação periódica recebe releases publicadas com o sistema já aberto.
///
/// Nunca lança: falha de rede não pode impedir o app de abrir.
/// </summary>
public static class AtualizadorSuite
{
    private static readonly Clinica.Atualizacao.AtualizacaoAoFechar Fluxo = new(
        new Clinica.Atualizacao.TravaDeAtualizacao(Clinica.Atualizacao.TravaDeAtualizacao.ArquivoPadrao(
            System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "app")),
        LogSuite.Registrar);
    private static Task? _ciclo;

    /// <summary>Versão instalada (ex.: "1.0.9"), ou nulo no exe portátil/dev.</summary>
    public static string? VersaoInstalada
    {
        get
        {
            try
            {
                var mgr = new UpdateManager(new Clinica.Atualizacao.FonteAtualizacao());
                return mgr.IsInstalled ? mgr.CurrentVersion?.ToString() : null;
            }
            catch (Exception ex)
            {
                LogSuite.Registrar("Atualização — versão instalada não pôde ser lida", ex);
                return null;
            }
        }
    }

    /// <summary>
    /// Na abertura: procura e baixa em SEGUNDO PLANO e, havendo versão nova, agenda a instalação
    /// para quando o app fechar. Não bloqueia nem reinicia — quem chama não espera a tarefa.
    /// </summary>
    public static Task AtualizarEmSegundoPlano() => Task.Run(VerificarAsync);

    private static async Task VerificarAsync()
    {
        try
        {
            var mgr = new UpdateManager(new Clinica.Atualizacao.FonteAtualizacao());
            await Fluxo.VerificarAsync(new Clinica.Atualizacao.AtualizadorVelopack(mgr));
        }
        catch (Exception ex) { LogSuite.Registrar("Atualização — verificação em segundo plano falhou", ex); }
    }

    public static void IniciarVerificacaoPeriodica()
        => _ciclo ??= VerificarPeriodicamenteAsync();

    private static async Task VerificarPeriodicamenteAsync()
    {
        // Sem reinício automático durante o atendimento. Instalação somente ao sair.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        while (Fluxo.Agendada is null && await timer.WaitForNextTickAsync())
            await VerificarAsync();
    }
}
