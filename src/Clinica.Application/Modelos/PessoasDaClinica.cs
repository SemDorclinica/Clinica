using Clinica.Application.Formatacao;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>O filtro da lista de pessoas.</summary>
public enum FiltroDePessoas { Ativas, Atendem, SoAcesso, SemAcesso, Desativadas }

/// <summary>
/// UMA pessoa da clínica: o cadastro de quem atende (<see cref="Profissional"/>) e o login (<see cref="Acesso"/>) da mesma
/// gente, juntos pelo vínculo que já existia. Quem só atende não tem login; quem só trabalha no balcão não tem cadastro
/// de atendimento.
/// </summary>
public sealed record PessoaDaClinica(LinhaDeAcesso? Acesso, Profissional? Profissional)
{
    public string Chave => Profissional is { } p ? $"p{p.Id}" : $"u{Acesso!.Id}";
    public string Nome => Acesso?.Nome ?? Profissional!.Nome;
    /// <summary>Ativa enquanto QUALQUER uma das duas metades vale: quem saiu tem as duas desligadas.</summary>
    public bool Ativa => Acesso?.Ativo == true || Profissional?.Ativo == true;
    public bool Atende => Profissional is { Ativo: true };
    public bool Entra => Acesso is { Ativo: true };
}

/// <summary>Os números dos filtros.</summary>
public sealed record ContagemDePessoas(int Ativas, int Atendem, int SoAcesso, int SemAcesso, int Desativadas)
{
    public int De(FiltroDePessoas f) => f switch
    {
        FiltroDePessoas.Atendem => Atendem,
        FiltroDePessoas.SoAcesso => SoAcesso,
        FiltroDePessoas.SemAcesso => SemAcesso,
        FiltroDePessoas.Desativadas => Desativadas,
        _ => Ativas
    };
}

/// <summary>
/// PESSOAS E ACESSOS (21/12/2026): a lista única de gente da clínica. Antes eram duas telas (Acessos e Profissionais e
/// salas) com a mesma pessoa em cada uma. NÃO há cadastro novo: a junção é o vínculo do usuário com o profissional, e cada
/// metade continua gravada pelo serviço dela, com a permissão dela. Pura, com teste.
/// </summary>
public static class PessoasDaClinica
{
    public static readonly IReadOnlyList<(FiltroDePessoas Filtro, string Rotulo)> Filtros =
    [
        (FiltroDePessoas.Ativas, "Ativas"), (FiltroDePessoas.Atendem, "Atendem"),
        (FiltroDePessoas.SoAcesso, "Sem atender"), (FiltroDePessoas.SemAcesso, "Sem login"),
        (FiltroDePessoas.Desativadas, "Desativadas")
    ];

    /// <summary>
    /// Junta as duas listas. O login vinculado ao profissional é a MESMA pessoa; se dois logins apontam para o mesmo
    /// profissional, cada um é uma linha (são dois acessos a conferir). Ordem alfabética.
    /// </summary>
    public static IReadOnlyList<PessoaDaClinica> Juntar(IEnumerable<UsuarioSistema> usuarios, IEnumerable<Profissional> profissionais)
    {
        var porId = profissionais.ToDictionary(p => p.Id);
        var pessoas = new List<PessoaDaClinica>();
        var comLogin = new HashSet<int>();
        foreach (var u in usuarios)
        {
            var profissional = u.ProfissionalId is { } id && porId.TryGetValue(id, out var p) ? p : null;
            if (profissional is not null) comLogin.Add(profissional.Id);
            pessoas.Add(new PessoaDaClinica(AcessosNaTela.Linha(u), profissional));
        }
        pessoas.AddRange(porId.Values.Where(p => !comLogin.Contains(p.Id)).Select(p => new PessoaDaClinica(null, p)));
        return pessoas.OrderBy(p => p.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool Passa(PessoaDaClinica p, FiltroDePessoas f) => f switch
    {
        FiltroDePessoas.Atendem => p.Atende,
        FiltroDePessoas.SoAcesso => p.Entra && !p.Atende,
        FiltroDePessoas.SemAcesso => p.Atende && !p.Entra,
        FiltroDePessoas.Desativadas => !p.Ativa,
        _ => p.Ativa
    };

    public static ContagemDePessoas Contar(IReadOnlyCollection<PessoaDaClinica> pessoas)
    {
        int C(FiltroDePessoas f) => pessoas.Count(p => Passa(p, f));
        return new(C(FiltroDePessoas.Ativas), C(FiltroDePessoas.Atendem), C(FiltroDePessoas.SoAcesso),
            C(FiltroDePessoas.SemAcesso), C(FiltroDePessoas.Desativadas));
    }

    /// <summary>
    /// Com busca, procura em TODA a lista (quem digita o nome de quem saiu quer achar quem saiu); sem busca, o filtro.
    /// </summary>
    public static IReadOnlyList<PessoaDaClinica> Filtrar(IEnumerable<PessoaDaClinica> pessoas, FiltroDePessoas filtro, string? termo)
        => string.IsNullOrWhiteSpace(termo)
            ? pessoas.Where(p => Passa(p, filtro)).ToList()
            : pessoas.Where(p => Busca.Casa(string.Join(' ', p.Nome, p.Profissional?.Nome, p.Acesso?.Login, p.Acesso?.Perfil,
                p.Profissional?.RegistroConselho, Especialidade(p)), termo)).ToList();

    /// <summary>O que ela faz: a especialidade de quem atende, senão o perfil do login.</summary>
    public static string Funcao(PessoaDaClinica p)
        => Especialidade(p) ?? p.Acesso?.Perfil ?? "Atende na clínica";

    /// <summary>"entra como «ana»", "login desativado" ou "sem login".</summary>
    public static string LoginEmFrase(PessoaDaClinica p) => p.Acesso switch
    {
        null => "sem login",
        { Ativo: false } => "login desativado",
        { } a => $"entra como {a.Login}"
    };

    private static string? Especialidade(PessoaDaClinica p)
        => p.Profissional?.EspecialidadeCodigo is { Length: > 0 } e ? CatalogoEspecialidades.Nome(e) : null;
}
