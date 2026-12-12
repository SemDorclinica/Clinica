using Clinica.Domain.Entities;

namespace Clinica.Tests;

/// <summary>
/// Zera a sessão do PROCESSO antes do teste: sem login, que libera tudo.
///
/// Por que existe (dez/2026, PR #94): o catálogo de pacotes, o preço do particular e o
/// cancelar de papel passaram a olhar a sessão (R7-D1, R16-A3). As classes da
/// <see cref="ColecaoDiagnostico"/> trocam a sessão do processo — e nem todas a devolvem
/// (a medição da abertura dos apps termina logada) —, então a classe que passa por esses
/// caminhos "sem login" herdava o login de quem rodou antes. Ela entra na coleção (para não
/// correr junto de quem troca a sessão) e zera a sessão ao nascer, num campo:
/// <c>private readonly bool _semLogin = SessaoSemLogin.Zerar();</c>
/// </summary>
internal static class SessaoSemLogin
{
    public static bool Zerar()
    {
        new SessaoUsuario().Entrar(new UsuarioSistema());
        return true;
    }
}
