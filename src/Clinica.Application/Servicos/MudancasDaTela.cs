using System.Text.Json;

namespace Clinica.Application.Servicos;

/// <summary>
/// O Salvar de um formulário que ficou aberto enquanto outra pessoa mexia no mesmo assunto (21/12/2026). A regra é a dos
/// dados da clínica (<see cref="ConfiguracoesFaturamentoNaTela.SoOQueEstaAbaMudou"/>), para qualquer campo ou lista: o que
/// ESTA tela não mudou fica com o valor do banco, e o que mudou aqui E lá, com valores diferentes, é recusado inteiro.
/// Uma instância por Salvar: pergunte cada valor, chame <see cref="Conferir"/> e só então grave.
/// </summary>
public sealed class MudancasDaTela
{
    public const string Recusa =
        "Outra pessoa (ou outra aba) mudou {0} depois que você abriu esta tela. Nada foi gravado. "
        + "Clique em Atualizar para ver o valor atual e refaça a sua mudança.";

    private readonly List<string> _conflitos = [];

    /// <summary>O valor a gravar: o da tela quando ela mudou, senão o do banco.</summary>
    public T Valor<T>(T tela, T comoAbriu, T banco, string rotulo)
    {
        if (Igual(tela, comoAbriu)) return banco;
        if (!Igual(banco, comoAbriu) && !Igual(banco, tela)) _conflitos.Add(rotulo);
        return tela;
    }

    /// <summary>
    /// As linhas de uma lista que ESTA tela criou ou mudou, e só elas. Linha que outra pessoa mudou ou excluiu, e que
    /// também foi mudada aqui, é conflito; a que não foi tocada aqui nem entra (gravá-la desfaria o que a outra fez).
    /// </summary>
    public IReadOnlyList<T> Linhas<T>(IEnumerable<T> tela, IEnumerable<T> comoAbriu, IEnumerable<T> banco,
        Func<T, string> chave, Func<T, string?> nome)
    {
        var abertas = PorChave(comoAbriu, chave);
        var gravadas = PorChave(banco, chave);
        var mudadas = new List<T>();
        foreach (var linha in tela)
        {
            var agora = Texto(linha);
            var antes = abertas.GetValueOrDefault(chave(linha));
            if (agora == antes) continue;
            var la = gravadas.GetValueOrDefault(chave(linha));
            if (la != antes && la != agora) _conflitos.Add($"\"{nome(linha)}\"");
            mudadas.Add(linha);
        }
        return mudadas;
    }

    /// <summary>Recusa tudo quando houve conflito, dizendo em quê.</summary>
    public void Conferir()
    {
        if (_conflitos.Count > 0)
            throw new InvalidOperationException(string.Format(Recusa, string.Join(", ", _conflitos)));
    }

    /// <summary>Texto em branco e texto nulo são o mesmo valor, e espaço nas pontas não é mudança.</summary>
    public static bool Igual<T>(T a, T b)
        => typeof(T) == typeof(string)
            ? string.Equals(Limpo(a as string), Limpo(b as string), StringComparison.Ordinal)
            : EqualityComparer<T>.Default.Equals(a, b);

    private static string Limpo(string? texto) => texto?.Trim() ?? string.Empty;

    private static string Texto<T>(T linha) => JsonSerializer.Serialize(linha);

    private static Dictionary<string, string> PorChave<T>(IEnumerable<T> linhas, Func<T, string> chave)
    {
        var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in linhas) mapa[chave(l)] = Texto(l);
        return mapa;
    }
}
