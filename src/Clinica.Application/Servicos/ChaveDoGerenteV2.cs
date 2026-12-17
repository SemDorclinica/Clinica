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
}
