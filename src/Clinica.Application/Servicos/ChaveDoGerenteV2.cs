using Clinica.Application.Tablet;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A chave por clínica (e por usuário) da navegação do Gerente v2 (#15, dez/2026). Mora na
/// Application porque quem a lê é o app Gerente (WPF) e a gestão web, e a regra de "vale para
/// esta pessoa?" tem de ser UMA só nos dois.
/// <para>
/// Desde 21/12/2026 a v2 é o PADRÃO (Lucas: "Ainda está aparecendo a questão do financeiro"; a
/// produção não tinha a chave e mostrava o menu de antes, com o grupo Financeiro): chave ausente ou
/// vazia LIGA para todos. Só um valor explícito de desligar (<see cref="Desligada"/>) volta ao menu
/// de antes, e a lista de logins continua valendo para ligar só para algumas pessoas.
/// </para>
/// </summary>
public static class ChaveDoGerenteV2
{
    /// <summary>Vazia ou ausente = ligada para todos; <c>todos</c> = todos; <c>desligado</c>, <c>v1</c> ou <c>nao</c> = desligada; ou logins separados por vírgula ou ponto e vírgula.</summary>
    public const string ChaveDaClinica = "GerenteV2Navegacao";

    /// <summary>Os valores que desligam a v2 para todos (sem diferença de maiúscula, com ou sem acento).</summary>
    public static readonly IReadOnlySet<string> Desligada = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "desligado", "desligada", "v1", "nao", "não"
    };

    public static bool ValeParaUsuario(string? valor, string? login)
    {
        if (string.IsNullOrWhiteSpace(valor)) return true;
        var v = valor.Trim();
        if (Desligada.Contains(v)) return false;
        if (v.Equals("todos", StringComparison.OrdinalIgnoreCase)) return true;
        return !string.IsNullOrWhiteSpace(login) && v
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(login.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A v2 na gestão web: a chave alcança o login E o perfil é o que vê a gestão inteira, o Gerente
    /// (<see cref="AcessoAoPortal.NaGestao"/> sem área). É a regra do app, que só liga a v2 no Gerente
    /// Geral (o app com o módulo Direção). Homologação do PR 108 (D21): com a chave em "todos", a web
    /// dava a v2 também à Recepção e a quem atende, e o menu do Gerente abria para eles telas que o
    /// menu do perfil recusa (Preços, Pacientes da direção, Conformidade).
    /// </summary>
    public static bool ValeNaGestaoWeb(string? valor, string? login, PerfilAcesso perfil)
        => AcessoAoPortal.NaGestao(perfil) is { Area: null } && ValeParaUsuario(valor, login);
}
