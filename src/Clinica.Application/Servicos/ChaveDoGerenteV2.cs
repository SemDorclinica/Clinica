using Clinica.Application.Tablet;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// A chave por clínica (e por usuário) que liga a navegação nova do Gerente v2 (#15, dez/2026).
/// Mora na Application porque quem a lê é o app Gerente (WPF) e a gestão web, e a regra de
/// "vale para esta pessoa?" tem de ser UMA só nos dois.
/// </summary>
public static class ChaveDoGerenteV2
{
    /// <summary>Vazia ou ausente = desligada; <c>todos</c> = todo usuário; ou logins separados por vírgula ou ponto e vírgula.</summary>
    public const string ChaveDaClinica = "GerenteV2Navegacao";

    public static bool ValeParaUsuario(string? valor, string? login)
    {
        if (string.IsNullOrWhiteSpace(valor)) return false;
        var v = valor.Trim();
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
