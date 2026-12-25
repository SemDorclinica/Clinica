namespace Clinica.Application.Abstracoes;

/// <summary>De quem é o rascunho: o paciente, quem escreve e a sessão (o horário, ou o dia sem horário).</summary>
public sealed record ChaveDoRascunho(int PacienteId, int? ProfissionalId, int? AgendamentoId, DateOnly Dia);

/// <summary>O rascunho aberto, como a folha o recupera.</summary>
public sealed record RascunhoAberto(string Conteudo, DateTime AtualizadoEm, int? EvolucaoId);

/// <summary>
/// Qual folha escreveu e em que VEZ (D155). A vez só cresce e é tomada quando o texto muda, não quando é
/// guardado: é ela, e não a hora da gravação, que diz qual de duas páginas da mesma sessão tem o texto novo.
/// </summary>
public readonly record struct EscritaDaFolha(Guid Folha, long Vez)
{
    private static long _ultima;
    public static long ProximaVez() => Interlocked.Increment(ref _ultima);
}

/// <summary>
/// O RASCUNHO AUTOMÁTICO da evolução (out/2026) — a porta da folha. Uma linha por sessão,
/// atualizada no lugar (<c>RascunhoEvolucao</c>). Quem grava no prontuário continua sendo o
/// Salvar ou, no prazo, a conclusão automática; aqui só se guarda e se encerra o rascunho.
/// </summary>
public interface IRascunhosDaSessao
{
    /// <summary>
    /// Guarda o que está na tela; devolve a hora da guarda. Com <paramref name="escrita"/>, devolve NULO e não
    /// grava quando outra folha desta sessão já gravou algo escrito depois (a página velha que o navegador largou).
    /// </summary>
    Task<DateTime?> GuardarAsync(ChaveDoRascunho chave, string conteudo, int? evolucaoId, string? operador,
        EscritaDaFolha? escrita = null, CancellationToken ct = default);

    /// <summary>O rascunho ainda aberto desta sessão, ou nulo.</summary>
    Task<RascunhoAberto?> AbertoAsync(ChaveDoRascunho chave, CancellationToken ct = default);

    /// <summary>O médico salvou: o rascunho encerra apontando para a evolução gravada.</summary>
    Task EncerrarAsync(ChaveDoRascunho chave, int evolucaoId, EscritaDaFolha? escrita = null, CancellationToken ct = default);
}
