using Clinica.Ui.Blazor.Hospedagem;

namespace PreviaBlazor;

// AS PONTES DA AULA (out/2026). No app, algumas telas abrem OUTRAS pelo hospedeiro — "Atender"
// leva à tela do paciente, "Marcar atendimento" à aba de marcação. Na prévia essas pontes
// respondiam "indisponível", e o vídeo da aula mostraria um aviso no lugar do caminho que a
// pessoa vai percorrer. Dentro da página da aula elas navegam pela moldura, como no app; fora
// dela (/tela, testes) continuam indisponíveis, como sempre foram.

/// <summary>Abrir o paciente no posto do Consultório: a tela do paciente, na seção pedida.</summary>
public sealed class PostoDaAula(AulaAtual aula, PedidoDaTelaDoPaciente pedido) : IPostoDoConsultorio
{
    public bool Disponivel => aula.Moldura is not null;

    public Task<bool> AbrirNoPostoAsync(PacienteNoPosto paciente, DestinoNoPosto destino)
    {
        var (chave, secao) = destino switch
        {
            DestinoNoPosto.Historico => ("consultorio-prontuario", "Histórico"),
            DestinoNoPosto.Paciente => ("consultorio-paciente", "Ficha do paciente"),
            _ => ("consultorio-atendimento", "Atendimento"),
        };
        if (aula.Moldura is null || !aula.Moldura.Conhece(chave)) return Task.FromResult(false);
        pedido.Definir(paciente, secao);
        return Task.FromResult(aula.Navegar(chave));
    }

    public IDisposable? EscutarAgenda(Func<Task> reler) => null;
}

/// <summary>"Marcar atendimento" da agenda: a aba de marcação.</summary>
public sealed class JanelasDaAgendaDaAula(AulaAtual aula) : IJanelasDaAgenda
{
    public bool Disponivel => aula.Moldura is not null;
    public Task<bool> MarcarNovoHorarioAsync(DateOnly dia, int? profissionalId) => Task.FromResult(aula.Navegar("marcar-horario"));
}

/// <summary>Marcar um horário para um paciente (retornos, acompanhamento): a aba de marcação.</summary>
public sealed class MarcacaoDaAula(AulaAtual aula) : IMarcacaoDeHorario
{
    public Task<bool> MarcarAsync(int pacienteId, int? profissionalId, string? modalidadeCodigo) => Task.FromResult(aula.Navegar("marcar-horario"));
}

/// <summary>
/// A troca de tela em /tela, DENTRO do circuito (dez/2026). Navegar pela URL não serve para quem passa um pedido à
/// próxima tela: a página nova é PRÉ-RENDERIZADA no servidor, e essa primeira instância consome o pedido antes da
/// interativa nascer. A <c>TelaInterativa</c> escuta isto e troca o componente na hora, como o palco do app.
/// </summary>
public sealed class TrocaDeTelaDaPrevia
{
    public event Action<string>? Pediu;

    public bool Ir(string nome)
    {
        if (Pediu is null) return false;
        Pediu(nome);
        return true;
    }
}

/// <summary>
/// "Ver na Agenda do dia →" da Visão geral (a faixa dos vencidos e a célula da matriz, dez/2026): faz o que o app faz
/// (<c>AgendaDaVisaoGeral</c> da Recepção) — deixa o dia no <see cref="PedidoDaAgendaDoDia"/> e abre a Agenda do dia,
/// que o consome (e, vindo da faixa, já abre em "só vencidos"). Na aula, pela moldura; em /tela, pela
/// <see cref="TrocaDeTelaDaPrevia"/>, para a bateria de uso ver o caminho inteiro. Marcar continua indisponível aqui.
/// </summary>
public sealed class AgendaDaVisaoGeralDaPrevia(AulaAtual aula, PedidoDaAgendaDoDia pedido, TrocaDeTelaDaPrevia troca) : IAgendaDaVisaoGeral
{
    public bool MarcacaoDisponivel => false;
    public Task<bool> MarcarAsync(DateTime dataHora, int? profissionalId) => Task.FromResult(false);
    public PedidoDeDiaDaAgenda? ConsumirPedidoDeDia() => null;

    public Task<bool> AbrirDiaAsync(DateOnly dia, int? profissionalId)
    {
        pedido.Definir(dia, profissionalId);
        if (aula.Moldura is not null ? aula.Navegar("fila") : troca.Ir("AgendaDoDia")) return Task.FromResult(true);
        pedido.Consumir(); // não deixa o pedido pendurado
        return Task.FromResult(false);
    }
}
