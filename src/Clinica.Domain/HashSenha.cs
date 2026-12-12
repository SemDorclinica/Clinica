using System.Security.Cryptography;

namespace Clinica.Domain;

/// <summary>
/// Guarda de senha da suíte: PBKDF2-HMAC-SHA256 com sal por usuário.
///
/// Está no domínio, e não no serviço, porque é REGRA — o formato do hash tem que ser o
/// mesmo em quem grava e em quem confere, e uma cópia divergente transformaria "senha
/// errada" num mistério. Nada aqui depende de banco, tela ou DI.
///
/// A comparação é em tempo fixo: comparar string com <c>==</c> sai mais cedo no
/// primeiro byte diferente, e esse tempo é informação sobre o hash.
/// </summary>
public static class HashSenha
{
    /// <summary>O custo novo acompanha o hash; os hashes antigos continuam verificáveis.</summary>
    public const int Iteracoes = 600_000;
    private const int IteracoesLegadas = 210_000;
    private const string PrefixoAtual = "pbkdf2-sha256:600000:";

    private const int TamanhoSal = 16;   // 128 bits
    private const int TamanhoHash = 32;  // 256 bits

    /// <summary>Tamanho mínimo aceito — abaixo disso, iteração nenhuma salva a senha.</summary>
    public const int TamanhoMinimoSenha = 6;

    /// <summary>
    /// Mínimo de quem ABRE prontuário (R5-D1, homologação 11/12/2026): 8, o piso do NIST para senha
    /// escolhida pela pessoa. Vale para a senha NOVA (cadastro, redefinição, troca); quem já entra com
    /// 6 ou 7 continua entrando até trocar.
    /// </summary>
    public const int TamanhoMinimoSenhaProntuario = 8;

    /// <summary>O mínimo para quem vê (ou não) o prontuário.</summary>
    public static int Minimo(bool veProntuario) => veProntuario ? TamanhoMinimoSenhaProntuario : TamanhoMinimoSenha;

    /// <summary>Gera hash versionado e sal em Base64 para uma senha nova.</summary>
    public static (string Hash, string Sal) Gerar(string senha)
    {
        ArgumentNullException.ThrowIfNull(senha);

        var sal = RandomNumberGenerator.GetBytes(TamanhoSal);
        var hash = Derivar(senha, sal);
        return (PrefixoAtual + Convert.ToBase64String(hash), Convert.ToBase64String(sal));
    }

    /// <summary>
    /// A senha corresponde ao hash gravado? Devolve false (nunca lança) quando o par
    /// gravado está corrompido — usuário com hash ilegível não entra, mas também não
    /// derruba a tela de login.
    /// </summary>
    public static bool Confere(string? senha, string? hash, string? sal)
    {
        if (string.IsNullOrEmpty(senha) || string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(sal))
            return false;

        var atual = hash.StartsWith(PrefixoAtual, StringComparison.Ordinal);
        if (!atual && hash.Contains(':')) return false;
        var valorHash = atual ? hash[PrefixoAtual.Length..] : hash;
        byte[] esperado;
        byte[] bytesSal;
        try
        {
            esperado = Convert.FromBase64String(valorHash);
            bytesSal = Convert.FromBase64String(sal);
        }
        catch (FormatException)
        {
            return false;
        }

        if (esperado.Length != TamanhoHash || bytesSal.Length != TamanhoSal) return false;

        var calculado = Derivar(senha, bytesSal, atual ? Iteracoes : IteracoesLegadas);
        return CryptographicOperations.FixedTimeEquals(calculado, esperado);
    }

    public static bool PrecisaRehash(string? hash)
        => hash is not null && !hash.StartsWith(PrefixoAtual, StringComparison.Ordinal);

    /// <summary>
    /// Critica a senha escolhida. Devolve null quando serve, ou a explicação para a
    /// tela — o mesmo texto no cadastro e na troca de senha.
    /// </summary>
    /// <remarks>
    /// Homologação 11/12/2026 (G13-A1): a tela aceitava "123456" e a senha igual ao login. Agora
    /// recusa as senhas que estão no topo de toda lista de vazamento, a sequência e a repetição
    /// de um caractere só, e a senha que é o próprio login (com ou sem maiúsculas, acentos e
    /// pontuação). O tamanho mínimo continua 6: a regra é contra a senha ADIVINHÁVEL, não contra
    /// a curta — quem atende digita a senha várias vezes ao dia. Exceção (R5-D1): quem abre o prontuário
    /// (dado de saúde, art. 11 da LGPD) precisa de 8.
    /// </remarks>
    public static string? Criticar(string? senha, string? login = null, bool veProntuario = false)
    {
        if (string.IsNullOrWhiteSpace(senha))
            return "Informe a senha.";
        if (senha.Length < Minimo(veProntuario))
            return veProntuario
                ? $"Quem abre o prontuário precisa de senha com pelo menos {TamanhoMinimoSenhaProntuario} caracteres."
                : $"A senha precisa de pelo menos {TamanhoMinimoSenha} caracteres.";
        if (senha.Trim().Length != senha.Length)
            return "A senha não pode começar nem terminar com espaço.";
        var simples = Simplificar(senha);
        if (!string.IsNullOrWhiteSpace(login) && Simplificar(login) is { Length: > 0 } l
            && (simples == l || simples == new string(l.Reverse().ToArray())))
            return "A senha não pode ser igual ao login. Escolha outra.";
        if (SenhasComuns.Contains(simples) || simples.Distinct().Count() == 1 || EhSequencia(simples))
            return "Essa senha é fácil de adivinhar (está entre as mais usadas). Escolha outra.";
        return null;
    }

    /// <summary>As mais vazadas, já simplificadas (minúsculas, sem acento nem pontuação).</summary>
    private static readonly HashSet<string> SenhasComuns = new(StringComparer.Ordinal)
    {
        "123123", "123321", "102030", "112233", "121212", "123abc", "abc123", "abcabc", "qwerty",
        "qwerty123", "asdfgh", "password", "password1", "senha", "senha1", "senha12", "senha123",
        "senha1234", "mudar123", "mudarsenha", "trocar123", "admin", "admin123", "administrador",
        "clinica", "clinica1", "clinica123", "semdor", "semdor1", "semdor123", "iloveyou",
        "brasil", "brasil123", "deusefiel", "teste", "teste1", "teste123", "acesso", "acesso123",
        "recepcao", "recepcao123", "gerente", "gerente123", "medico", "medico123", "amor123",
    };

    /// <summary>Minúsculas, sem acento e só letras e dígitos: "Clínica@123" e "clinica123" são a mesma senha.</summary>
    private static string Simplificar(string texto)
    {
        var sb = new System.Text.StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(System.Text.NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>"123456", "654321", "abcdef", "987654": cada caractere é o anterior ±1.</summary>
    private static bool EhSequencia(string s)
    {
        if (s.Length < 4) return false;
        var passo = s[1] - s[0];
        if (passo is not (1 or -1)) return false;
        for (var i = 2; i < s.Length; i++)
            if (s[i] - s[i - 1] != passo) return false;
        return true;
    }

    private static byte[] Derivar(string senha, byte[] sal, int iteracoes = Iteracoes)
        => Rfc2898DeriveBytes.Pbkdf2(senha, sal, iteracoes, HashAlgorithmName.SHA256, TamanhoHash);
}
