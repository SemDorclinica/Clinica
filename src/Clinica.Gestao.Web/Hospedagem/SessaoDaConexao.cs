using Clinica.Domain.Entities;
using Clinica.Infrastructure.Tablet;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Clinica.Gestao.Web.Hospedagem;

/// <summary>
/// Quem está NESTA conexão (Scoped = circuito do Blazor Server). A fotografia é feita uma vez,
/// na abertura; o servidor a põe como `SessaoUsuario.Atual` em cada atividade da conexão
/// (<see cref="AtividadeComSessao"/>) e a reconfere no banco ANTES de cada atividade.
///
/// Homologação 11/12/2026 (R1-B2, R5-B1, G2-A2, G2-A3, G4-A2, G11-A1, A19, D45): a reconferência
/// era de minuto em minuto, e nesse minuto a aba que ficou aberta continuava gravando depois do
/// Sair, da desativação do usuário ou de outra pessoa entrar no mesmo navegador. Agora toda
/// atividade (clique, digitação, retorno de JS) passa pela conferência, e a atividade de uma
/// sessão que deixou de valer NÃO chega à tela: a aba volta ao login.
/// </summary>
public sealed class SessaoDaConexao
{
    /// <summary>Intervalo mínimo entre duas conferências: zero, toda atividade confere (uma leitura por chave primária).</summary>
    public static readonly TimeSpan IntervaloDeConferencia = TimeSpan.Zero;

    public string? SessaoId { get; private set; }

    /// <summary>A sessão que responde por `SessaoUsuario.Atual` nesta conexão; antes do login, a que nega tudo.</summary>
    public SessaoUsuario Sessao { get; private set; } = SessaoUsuario.SemLoginNoServidor;

    public DateTimeOffset UltimaConferencia { get; private set; }

    public bool Encerrada { get; private set; }

    /// <summary>A sessão do portal deixou de valer (saiu, venceu, senha trocada, perfil retirado).</summary>
    public event Action? Encerrou;

    public void Iniciar(SessaoDoPortalNaGestao.Valida valida, DateTimeOffset agora)
    {
        SessaoId = valida.SessaoId;
        Sessao = SessaoUsuario.Fotografar(valida.Usuario);
        UltimaConferencia = agora;
    }

    public void Conferida(DateTimeOffset agora) => UltimaConferencia = agora;

    /// <summary>
    /// Confere a sessão no banco. Falso (e a conexão encerrada) quando ela deixou de valer — saiu,
    /// venceu, senha trocada, usuário desativado, outra pessoa entrou no mesmo navegador — ou quando
    /// o ACESSO do usuário mudou desde a abertura (perfil, permissões, login): a tela e o menu foram
    /// montados com a fotografia antiga, então a aba recomeça e monta de novo com a nova.
    /// </summary>
    public async Task<bool> ReconferirAsync(SessaoDoPortalNaGestao portal, DateTimeOffset agora, CancellationToken ct = default)
    {
        if (Encerrada) return false;
        if (SessaoId is not { } id) return true;
        var valida = await portal.ReconferirAsync(id, ct);
        if (valida is null || !MesmoAcesso(Sessao, SessaoUsuario.Fotografar(valida.Usuario)))
        {
            Encerrar();
            return false;
        }
        Conferida(agora);
        return true;
    }

    private static bool MesmoAcesso(SessaoUsuario a, SessaoUsuario b)
        => a.UsuarioId == b.UsuarioId && a.Login == b.Login && a.Perfil == b.Perfil
           && a.Efetivas == b.Efetivas && a.ProfissionalId == b.ProfissionalId;

    public void Encerrar()
    {
        if (Encerrada) return;
        Encerrada = true;
        Sessao = SessaoUsuario.SemLoginNoServidor;
        Encerrou?.Invoke();
    }
}

/// <summary>
/// Cada atividade da conexão (um clique, uma renderização, um retorno de JS) roda com a sessão
/// DESTA conexão em `SessaoUsuario.Atual` — é o que impede duas pessoas no mesmo servidor de
/// verem a permissão uma da outra. E reconfere a sessão do portal antes de cada atividade: se ela
/// deixou de valer, a atividade é descartada (o clique de quem já saiu não grava nada) e a raiz
/// leva a aba de volta ao login.
/// </summary>
public sealed class AtividadeComSessao(SessaoDaConexao conexao, IServiceScopeFactory escopos, TimeProvider relogio)
    : CircuitHandler
{
    private readonly FilaDaConexao _fila = new();

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next)
        => contexto => _fila.ExecutarAsync(AindaValeAsync, async () =>
        {
            // Revogada enquanto esta esperava a vez (o Sair estava logo à frente): não chega à tela.
            if (conexao.Encerrada) return;
            using (SessaoUsuario.UsarNesteFluxo(() => conexao.Sessao))
                await next(contexto);
        });

    private async Task<bool> AindaValeAsync()
    {
        if (conexao.Encerrada) return false;
        if (conexao.SessaoId is null) return true;   // a abertura: a raiz confere e inicia a conexão
        var agora = relogio.GetUtcNow();
        if (agora - conexao.UltimaConferencia < SessaoDaConexao.IntervaloDeConferencia) return true;
        using var escopo = escopos.CreateScope();
        return await conexao.ReconferirAsync(escopo.ServiceProvider.GetRequiredService<SessaoDoPortalNaGestao>(), agora);
    }
}

/// <summary>
/// As atividades da conexão COMEÇAM na ordem em que chegaram (homologação de 22/12/2026). A conferência da sessão
/// é uma ida ao banco, e cada atividade fazia a sua por conta própria: a que voltasse primeiro passava na frente.
/// Quem digitava depressa "Carga 35" podia ter o "35" tratado ANTES do "3" — o campo mostrava o texto inteiro e o
/// servidor ficava com o de antes, na busca e no que se grava. As conferências continuam em paralelo; só o começo
/// espera a vez. O fim não: uma atividade demorada não segura a tecla seguinte.
/// </summary>
public sealed class FilaDaConexao
{
    private readonly object _trava = new();
    private Task _anteriorComecou = Task.CompletedTask;

    public async Task ExecutarAsync(Func<Task<bool>> conferir, Func<Task> atividade)
    {
        var comecou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task anterior;
        lock (_trava)
        {
            anterior = _anteriorComecou;
            _anteriorComecou = comecou.Task;
        }

        Task execucao;
        try
        {
            var conferencia = conferir();
            await anterior;
            if (!await conferencia) return;
            execucao = atividade();
        }
        finally
        {
            // Recusada ou com falha na conferência, a vez passa do mesmo jeito: a conexão nunca trava.
            comecou.SetResult();
        }
        await execucao;
    }
}
