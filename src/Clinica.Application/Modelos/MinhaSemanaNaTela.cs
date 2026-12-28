using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>O cabeçalho de uma coluna da grade da semana: o dia, com a contagem dele.</summary>
public sealed record CabecalhoDiaDaSemana(string Titulo, string Subtitulo, bool EhHoje, string Resumo);

/// <summary>
/// A "MINHA SEMANA" — o que a tela afirma (out/2026; era o <c>MinhaSemanaViewModel</c> WPF).
/// A GRADE em si continua sendo <see cref="GradeSemana"/> (já pura); aqui moram os cabeçalhos
/// dos sete dias, o período, o resumo da semana e os itens do filtro.
/// </summary>
/// <summary>O que o clique num cartão da semana faz (R9-D3).</summary>
public enum AcaoDoCartaoDaSemana { Nenhuma, AbrirPaciente, AbrirHorario }

public static class MinhaSemanaNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string FraseSemPermissao =
        "Abrir o paciente mostra o prontuário, e o seu acesso não tem essa permissão. A direção libera em Acessos.";

    public const string TituloDaEquipe = "Semana da equipe";
    /// <summary>A aba da Gestão que abre esta mesma tela: ali o título é o nome da aba.</summary>
    public const string TituloDaEquipeNaGestao = "Equipe na semana";
    public static string TituloDaEquipeNa(string? aba) => aba == TituloDaEquipeNaGestao ? TituloDaEquipeNaGestao : TituloDaEquipe;
    public const string SobretituloDaEquipe = "Recepção · Agenda";

    /// <summary>
    /// A tela é a SEMANA DA EQUIPE, e não "a minha" (R1-D24/R9-D1, homologação R2): quem abre
    /// não atende (recepção, financeiro, direção ou gerência sem vínculo) — a lista da clínica
    /// inteira é o que essa pessoa veio ver, e não um cadastro a corrigir. Por isso o aviso "Seu
    /// acesso não está vinculado a um profissional" não aparece para ela; continua aparecendo para
    /// o perfil que ATENDE (profissional, enfermagem, psicologia) sem vínculo — esse sim é cadastro
    /// faltando. Decisão da direção de 18/12/2026: a direção vê a equipe mesmo podendo escrever
    /// prontuário (antes, ter <c>EditarProntuario</c> bastava para cair na "Minha semana" com o aviso).
    /// A LISTA é a mesma nos dois casos (sem vínculo é sempre a da clínica); muda o título e o aviso.
    /// </summary>
    public static bool DaEquipe(PerfilAcesso perfil, int? profissionalId)
        => profissionalId is null
        && perfil is not (PerfilAcesso.Profissional or PerfilAcesso.Enfermagem or PerfilAcesso.Psicologia);

    public static bool DaEquipe(SessaoUsuario s) => DaEquipe(s.Perfil, s.ProfissionalId);

    /// <summary>O sobretítulo da lista "Sem evolução" aberta pela agenda da equipe (D69).</summary>
    public const string SobretituloSemEvolucaoDaEquipe = "Agenda da equipe";

    /// <summary>
    /// Quem ATENDE com agenda própria (ou é da enfermagem): a entrada "da equipe" não muda a lista
    /// dessas pessoas — o Prof. Teste continua vendo só as dele (D69/D166).
    /// </summary>
    public static bool AtendeOPaciente(PerfilAcesso perfil)
        => perfil is PerfilAcesso.Profissional or PerfilAcesso.Enfermagem or PerfilAcesso.Psicologia;

    /// <summary>
    /// A tela foi aberta pela porta DA EQUIPE (Gestão/Recepção › Agenda › Semana da equipe e Sem
    /// evolução, e o "Ver sessões" da Mesa) e quem abriu não é quem atende (D69, homologação de
    /// 19/12/2026): a lista é a da clínica inteira, MESMO com médico ligado ao acesso. O Gerente geral
    /// com médico ligado via só as dele (33 sessões contra 117), e o cartão da Mesa dizia 177 sessões
    /// sem evolução enquanto o "Ver sessões" abria 53. Pelo Clínico (Minha agenda, Meu dia) a lista
    /// continua a dele — é a mesma tela, por outra chave.
    /// </summary>
    public static bool ListaDaEquipe(PerfilAcesso perfil, bool entradaDaEquipe)
        => entradaDaEquipe && !AtendeOPaciente(perfil);

    /// <summary>O título "Semana da equipe": sem vínculo (a regra de sempre) ou pela porta da equipe.</summary>
    public static bool DaEquipe(SessaoUsuario s, bool entradaDaEquipe)
        => DaEquipe(s) || ListaDaEquipe(s.Perfil, entradaDaEquipe);

    /// <summary>De quem é a lista: <c>null</c> (a clínica) pela porta da equipe; senão, a regra do posto.</summary>
    public static int? ProfissionalDaLista(SessaoUsuario s, bool entradaDaEquipe)
        => ListaDaEquipe(s.Perfil, entradaDaEquipe) ? null : PostoDoConsultorioNaTela.ProfissionalDaLista(s);

    /// <summary>
    /// O aviso "seu acesso não está vinculado" só aparece a quem tem cadastro a corrigir: pela porta da
    /// equipe, a direção veio ver a clínica inteira e não há nada a corrigir (D69, o mesmo da R1-D24).
    /// </summary>
    public static string? MotivoDaLista(SessaoUsuario s, bool entradaDaEquipe)
        => ListaDaEquipe(s.Perfil, entradaDaEquipe) ? null : PostoDoConsultorioNaTela.MotivoDaLista(s);

    /// <summary>
    /// O que o clique no cartão faz (R9-D3): com prontuário, abre o paciente; sem ele e com a
    /// agenda, abre o HORÁRIO (o mesmo formulário da Grade); sem nenhum dos dois, o cartão não
    /// tem cara de botão.
    /// </summary>
    public static AcaoDoCartaoDaSemana AcaoDoCartao(Permissao efetivas)
        => (efetivas & Permissao.VerProntuario) != 0 ? AcaoDoCartaoDaSemana.AbrirPaciente
         : (efetivas & (Permissao.VerAgenda | Permissao.EditarAgenda)) != 0 ? AcaoDoCartaoDaSemana.AbrirHorario
         : AcaoDoCartaoDaSemana.Nenhuma;

    public static string NomeDoDia(DayOfWeek dia) => dia switch
    {
        DayOfWeek.Monday => "Segunda",
        DayOfWeek.Tuesday => "Terça",
        DayOfWeek.Wednesday => "Quarta",
        DayOfWeek.Thursday => "Quinta",
        DayOfWeek.Friday => "Sexta",
        DayOfWeek.Saturday => "Sábado",
        _ => "Domingo"
    };

    /// <summary>"13/10 a 19/10/2026"; a semana que atravessa o ano leva o ano nas duas pontas
    /// ("29/12/2025 a 04/01/2026") — sem ele, o início parecia ser do ano do fim.</summary>
    public static string Periodo(SemanaDoProfissional semana)
        => $"{semana.Inicio.ToString(semana.Inicio.Year == semana.Fim.Year ? "dd/MM" : "dd/MM/yyyy", PtBr)} a {semana.Fim.ToString("dd/MM/yyyy", PtBr)}";

    private static string Sessoes(int n) => n == 1 ? "1 sessão" : $"{n} sessões";

    /// <summary>Os sete cabeçalhos — o dia vazio continua tendo coluna (com "—").</summary>
    public static IReadOnlyList<CabecalhoDiaDaSemana> Cabecalhos(SemanaDoProfissional semana, DateOnly hoje)
        => semana.Dias.Select(d => new CabecalhoDiaDaSemana(
            NomeDoDia(d.Dia.DayOfWeek),
            d.Dia.ToString("dd/MM", PtBr),
            d.Dia == hoje,
            d.Sessoes.Count == 0 ? "—" : Sessoes(d.Sessoes.Count))).ToList();

    /// <summary>
    /// O resumo diz o que as colunas não dizem: quantas PESSOAS são e qual o dia mais cheio. A
    /// dívida é a "NESTA semana" — o botão do Meu dia conta a fila de trabalho, e dois números
    /// com a mesma frase se leem como o mesmo número errado.
    /// </summary>
    public static string Resumo(SemanaDoProfissional semana)
    {
        if (semana.Sessoes == 0) return "Nenhum horário marcado nesta semana.";

        var partes = new List<string>
        {
            Sessoes(semana.Sessoes),
            semana.PacientesDistintos == 1 ? "1 paciente" : $"{semana.PacientesDistintos} pacientes"
        };

        if (semana.DiaMaisCheio is { } cheio && cheio.Sessoes.Count > 0)
            partes.Add($"dia mais cheio: {NomeDoDia(cheio.Dia.DayOfWeek).ToLowerInvariant()} ({cheio.Sessoes.Count})");

        if (semana.RegistrosPendentes > 0)
            partes.Add($"{semana.RegistrosPendentes} sem evolução nesta semana");

        return string.Join(" · ", partes);
    }

    /// <summary>
    /// Os horários da semana como o filtro os enxerga. A sessão de uma hora aparece em duas
    /// faixas da grade: conta-se UMA vez.
    /// </summary>
    public static IReadOnlyList<ItemDaAgendaDoPosto> ItensDoFiltro(SemanaDoProfissional semana)
        => semana.Dias.SelectMany(d => d.Sessoes)
            .DistinctBy(s => s.AgendamentoId)
            .Select(s => new ItemDaAgendaDoPosto(s.PacienteNome, s.Modalidade, s.GrupoVisual))
            .ToList();

    // ---------------------------------------------------------------------------------------
    // O INTERVALO DA SEMANA (Homologação 11/12/2026, R9-A1): 31/12/9999 no campo da data
    // estourava o "fim da semana" (AddDays além de 9999) e a tela mostrava "Value to add was
    // out of range", em inglês. A agenda anda entre 01/01/2000 e cinco anos à frente — as
    // mesmas pontas de toda data digitada (DatasDigitadas) — e o que passar disso é TRAZIDO
    // para a ponta, com uma frase na tela dizendo o que aconteceu.
    // ---------------------------------------------------------------------------------------

    /// <summary>O primeiro dia que a semana mostra: 01/01/2000.</summary>
    public static DateOnly PrimeiroDia => new(Domain.Regras.DatasDigitadas.AnoMinimo, 1, 1);

    /// <summary>O último dia que a semana mostra: hoje + 5 anos.</summary>
    public static DateOnly UltimoDia(DateOnly hoje) => hoje.AddYears(Domain.Regras.DatasDigitadas.AnosFuturosMaximo);

    /// <summary>O dia escolhido, trazido para dentro do intervalo, e a frase para a tela quando precisou trazer.</summary>
    public sealed record DiaDaSemanaEscolhido(DateOnly Dia, string? Aviso);

    /// <summary>
    /// Confere o dia que a pessoa escolheu no campo. Dentro do intervalo, volta ele mesmo e
    /// nenhum aviso; fora, volta a ponta mais próxima e a frase ("está com o ano errado",
    /// "a mais de 5 anos daqui") seguida de qual semana a tela passou a mostrar.
    /// </summary>
    public static DiaDaSemanaEscolhido Limitar(DateOnly escolhido, DateOnly hoje)
    {
        var ultimo = UltimoDia(hoje);
        var dentro = escolhido < PrimeiroDia ? PrimeiroDia : escolhido > ultimo ? ultimo : escolhido;
        if (dentro == escolhido) return new(escolhido, null);
        // 01/01/0001 é o "vazio" do DateOnly: o Conferir diria "Informe a data escolhida", e a
        // pessoa informou — só com o ano errado.
        var motivo = (escolhido == default
                         ? $"A data escolhida ({escolhido:dd/MM/yyyy}) está com o ano errado: confira o ano digitado."
                         : Domain.Regras.DatasDigitadas.Conferir(escolhido, "a data escolhida", hoje, aceitaFuturo: true))
                     ?? $"A data escolhida ({escolhido:dd/MM/yyyy}) está fora da agenda.";
        return new(dentro, $"{motivo} A agenda vai de {PrimeiroDia:dd/MM/yyyy} a {ultimo:dd/MM/yyyy}; mostrando a semana de {dentro:dd/MM/yyyy}.");
    }

    /// <summary>A segunda-feira da semana do dia (a mesma conta do <c>ConsultorioService</c>).</summary>
    public static DateOnly SegundaDaSemana(DateOnly dia) => dia.AddDays(-(((int)dia.DayOfWeek + 6) % 7));

    /// <summary>
    /// O dia da seta "Semana anterior" (passo -7) ou "Próxima semana" (+7), ou null quando a
    /// semana atual já é a da ponta — a seta apaga em vez de levar a uma data que a tela recusa.
    /// </summary>
    public static DateOnly? Andar(DateOnly referencia, int semanas, DateOnly hoje)
    {
        var atual = Limitar(referencia, hoje).Dia;
        var ultimo = UltimoDia(hoje);
        // Sem AddDays nas pontas do calendário: a conta é feita em número de dia.
        var alvo = (long)atual.DayNumber + 7L * semanas;
        var destino = alvo < PrimeiroDia.DayNumber ? PrimeiroDia
                    : alvo > ultimo.DayNumber ? ultimo
                    : DateOnly.FromDayNumber((int)alvo);
        return SegundaDaSemana(destino) == SegundaDaSemana(atual) ? null : destino;
    }
}
