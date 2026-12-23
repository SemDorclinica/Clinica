using System.Collections.Concurrent;
using Clinica.Application.Abstracoes;

namespace Clinica.Infrastructure;

/// <summary>
/// QUEM ESCREVEU POR ÚLTIMO em cada sessão (D155, dez/2026). O navegador que volta ou cai deixa a página
/// velha viva no servidor por alguns minutos, e o relógio do rascunho dela continua: ela guardava o texto
/// pela metade por cima do inteiro que a página nova já tinha recuperado e guardado.
/// </summary>
/// <remarks>
/// Fica na memória, sem coluna nem migração: dura o mesmo que as páginas velhas, que somem junto com o
/// processo. Sem anotação (outro processo, ou depois de reiniciar) a guarda vale como sempre valeu.
/// </remarks>
public sealed class OrdemDosRascunhos
{
    private sealed record Ultima(EscritaDaFolha Escrita, DateTime Em);

    private static readonly TimeSpan Validade = TimeSpan.FromDays(1);

    private readonly ConcurrentDictionary<ChaveDoRascunho, Ultima> _sessoes = new();
    // Conferir e gravar são um passo só por sessão; poucas travas divididas entre todas elas.
    private readonly SemaphoreSlim[] _travas = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    // A mesma sessão que o banco enxerga: com horário, só paciente + horário contam.
    private static ChaveDoRascunho Sessao(ChaveDoRascunho c)
        => c.AgendamentoId is null ? c : c with { ProfissionalId = null, Dia = default };

    /// <summary>Entra na vez desta sessão; descartar o retorno a libera.</summary>
    public async Task<IDisposable> EntrarAsync(ChaveDoRascunho chave, CancellationToken ct = default)
    {
        var trava = _travas[(Sessao(chave).GetHashCode() & int.MaxValue) % _travas.Length];
        await trava.WaitAsync(ct);
        return new Saida(trava);
    }

    /// <summary>Outra folha já gravou, nesta sessão, algo escrito DEPOIS disto.</summary>
    public bool Superada(ChaveDoRascunho chave, EscritaDaFolha escrita)
        => _sessoes.TryGetValue(Sessao(chave), out var u) && u.Escrita.Folha != escrita.Folha && u.Escrita.Vez > escrita.Vez;

    /// <summary>Anota o que acabou de ser gravado. Só depois de o banco confirmar.</summary>
    public void Anotar(ChaveDoRascunho chave, EscritaDaFolha escrita)
    {
        if (Superada(chave, escrita)) return;
        var agora = DateTime.UtcNow;
        var sessao = Sessao(chave);
        if (!_sessoes.ContainsKey(sessao))
            foreach (var velha in _sessoes.Where(s => agora - s.Value.Em > Validade).ToList())
                _sessoes.TryRemove(velha);
        _sessoes[sessao] = new(escrita, agora);
    }

    private sealed class Saida(SemaphoreSlim trava) : IDisposable
    {
        public void Dispose() => trava.Release();
    }
}
