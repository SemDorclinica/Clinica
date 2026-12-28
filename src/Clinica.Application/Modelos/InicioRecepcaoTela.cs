using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// Um contador de "O que resolver no balcão". <see cref="Chave"/> é o identificador estável
/// (consultas · confirmar · pedidos); quem traduz a chave em DESTINO de navegação é a
/// tela, porque as chaves do menu moram no módulo (WPF) e a Application não as enxerga.
/// </summary>
/// <summary>
/// Os pedidos da enfermagem que o Início mostra (R6-D10). Só existe para quem pode tratá-los;
/// <see cref="Resumo"/> nulo = a leitura falhou.
/// </summary>
public sealed record PedidosNoInicio(ResumoPedidosEnfermagem? Resumo);

public sealed record ItemDoBalcao(string Chave, string Titulo, string Valor, string Detalhe, string Tom)
{
    /// <summary>O contador não pôde ser lido: "—" e a frase dizem isso, nunca zero.</summary>
    public bool NaoVerificado => Valor == "—";
}

/// <summary>Um aniversariante da semana, com a frase do detalhe.</summary>
public sealed record AniversarianteDoBalcao(int PacienteId, string Paciente, string Detalhe, string? Telefone, bool VemHoje)
{
    public bool TemTelefone => !string.IsNullOrWhiteSpace(Telefone);
}

/// <summary>
/// O que a tela "Início" da Recepção AFIRMA além do <see cref="InicioDoBalcao"/> (out/2026,
/// migração para Blazor). Estas frases moravam no <c>PainelViewModel</c> WPF, onde o
/// <c>dotnet test</c> não alcança; subiram para cá INTEIRAS, com as mesmas palavras, para a
/// tela nova não ganhar uma segunda redação.
///
/// Regras que não são só texto:
/// - <b>Contador que não pôde ser lido mostra "—" e diz "não foi possível conferir"</b> —
///   zero por falha seria indistinguível de "nada a resolver".
/// - <b>A pílula ganha o tom do que ela pede</b>: confirmou (sucesso), não confirmou
///   (aviso), NÃO VEM (perigo — ligar e liberar o horário), no local (info). "Marcado" não
///   tem pílula (sem contato não se acusa ninguém).
/// </summary>
public static class InicioRecepcaoTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Os dias que a lista de aniversariantes cobre além de hoje (a semana).</summary>
    public const int JanelaAniversarioDias = 6;

    /// <summary>
    /// "62% da agenda ocupada · 2 encaixes". Sem os horários de trabalho dos profissionais cadastrados, a
    /// ocupação não é medida — e a frase diz isso sem jargão (homologação R2, R1-D9).
    /// </summary>
    /// <summary>
    /// O que os cartões do Início contam, dito na dica (homologação 21/12/2026: os números não batiam com as pílulas
    /// da Agenda do dia, que contam outra coisa). Só os horários de HOJE que seguem de pé.
    /// </summary>
    public const string DicaAgendados =
        "Os horários de hoje que seguem de pé: a atender, em atendimento e atendidos. Cancelados e faltas ficam de fora — "
        + "o “Todos” da Agenda do dia os soma, junto com as sessões de dias anteriores que ainda esperam a conclusão.";

    public const string DicaAAtender = "Marcados para hoje que ainda não chegaram — os “Pendentes” da Agenda do dia.";

    public const string DicaEmAtendimento = "Sessões de hoje em andamento. As de dias anteriores que ficaram sem conclusão aparecem na Agenda do dia, com a data na frente.";

    public static string DetalheAgendados(decimal? percentualOcupado, int encaixes)
    {
        var e = $"{encaixes} {(encaixes == 1 ? "encaixe" : "encaixes")}";
        return percentualOcupado is { } p
            ? $"{PercentualOcupado(p)} da agenda ocupada · {e}"
            : $"{e} · ocupação não medida (faltam os horários de trabalho dos profissionais)";
    }

    /// <summary>
    /// "62%" — a ocupação num arredondamento SÓ (22/12/2026: com 0,5% o cartão dizia "0% da agenda ocupada", porque
    /// Math.Round arredonda a metade para o par, e a barra logo abaixo dizia "1%"). A metade sobe, como no "P0".
    /// </summary>
    public static string PercentualOcupado(decimal percentual)
        => $"{Math.Round(percentual, MidpointRounding.AwayFromZero).ToString("0", PtBr)}%";

    /// <summary>O mesmo texto, da fração que a barra desenha (0 a 1).</summary>
    public static string PercentualOcupado(double fracao) => PercentualOcupado(Math.Round((decimal)fracao * 100m, 4));

    /// <summary>A fração da barra de ocupação (0 a 1); nula quando não há horário de atendimento.</summary>
    public static double? FracaoOcupada(decimal? percentualOcupado)
        => percentualOcupado is { } p ? Math.Clamp((double)p / 100.0, 0, 1) : null;

    /// <summary>Quem já fez check-in (no local ou chamado) e ainda não entrou na sala.</summary>
    public static int NoLocal(IEnumerable<Agendamento> doDia)
        => doDia.Count(a => a.Etapa is EtapaFila.Chegou or EtapaFila.Chamado);

    /// <summary>"ninguém no local ainda" · "1 já está no local" · "3 já estão no local".</summary>
    public static string DetalheAAtender(int noLocal) => noLocal switch
    {
        0 => "ninguém no local ainda",
        1 => "1 já está no local",
        var n => $"{n} já estão no local"
    };

    /// <summary>"1 pessoa" · "4 pessoas" — o selo do cabeçalho de "Próximos a chegar".</summary>
    public static string ResumoProximos(int quantos) => $"{quantos} {(quantos == 1 ? "pessoa" : "pessoas")}";

    /// <summary>O tom da pílula da linha (as classes <c>tom-*</c> do design system).</summary>
    public static string TomDaPilula(SituacaoChegada situacao) => situacao switch
    {
        SituacaoChegada.Confirmou => "sucesso",
        SituacaoChegada.NaoConfirmou => "aviso",
        SituacaoChegada.NaoVem => "perigo",
        SituacaoChegada.NoLocal => "info",
        _ => "neutro"
    };

    /// <summary>
    /// Os contadores, na ordem do mockup aprovado (com os pedidos da enfermagem à frente quando
    /// <paramref name="pedidos"/> vem — R6-D10). Valor nulo = a leitura falhou
    /// (ou, no "Confirmar amanhã", não há rodada gerada — e a frase do contador diz qual).
    /// </summary>
    public static IReadOnlyList<ItemDoBalcao> ItensDoBalcao(
        ContadorDoBalcao? confirmarAmanha, int? consultas = null,
        PedidosNoInicio? pedidos = null)
    {
        var confirmar = confirmarAmanha ?? new ContadorDoBalcao("Confirmar amanhã", null, "não foi possível conferir");
        List<ItemDoBalcao> itens = [];
        // R6-D10 (homologação R2): o pedido da enfermagem chegava só ao sino do app e à aba de
        // Relacionamento — na web não há sino, e o Início não dizia nada. Ele vem PRIMEIRO
        // porque é alguém da equipe esperando a resposta. Só aparece para quem pode tratá-lo.
        if (pedidos is { } p) itens.Add(PedidosDaEnfermagem(p));
        itens.AddRange(
        [
            // nov/2026 — a consulta do convênio vencida ou a vencer de quem vem hoje: renovar
            // com a pessoa presente custa uma frase; depois, a sessão não fatura.
            Item("consultas", "Consultas a renovar", consultas, "de pacientes que vêm hoje pelo convênio", "aviso"),
            new ItemDoBalcao("confirmar", confirmar.Titulo, confirmar.ValorTexto, confirmar.Detalhe, "info")
        ]);
        return itens;
    }

    public const string TituloPedidosDaEnfermagem = "Pedidos da enfermagem";

    /// <summary>
    /// O contador dos pedidos da enfermagem no Início (R6-D10): o valor é o que está EM ABERTO
    /// (novo ou visto, ainda válido); a frase separa o que ninguém abriu ainda. Nulo = a leitura
    /// falhou — "—", nunca zero.
    /// </summary>
    public static ItemDoBalcao PedidosDaEnfermagem(PedidosNoInicio pedidos)
    {
        if (pedidos.Resumo is not { } r)
            return new("pedidos", TituloPedidosDaEnfermagem, "—", "não foi possível conferir", "neutro");
        var detalhe = (r.Novos, r.Abertos) switch
        {
            (0, 0) => "nenhum pedido em aberto",
            (0, _) => "em aberto, já vistos pela recepção",
            (1, _) => "1 novo, ainda não aberto pela recepção",
            var (n, _) => $"{n} novos, ainda não abertos pela recepção"
        };
        var tom = r.Novos > 0 ? "perigo" : r.Abertos > 0 ? "aviso" : "neutro";
        return new("pedidos", TituloPedidosDaEnfermagem, r.Abertos.ToString(PtBr), detalhe, tom);
    }

    /// <summary>
    /// Quantos PACIENTES de hoje têm consulta vencida ou a renovar — pacientes, e não
    /// horários: quem vem duas vezes no dia renova uma consulta só. Nulo = a leitura falhou.
    /// </summary>
    public static int? ConsultasARenovarHoje(IReadOnlyDictionary<int, StatusConsultaPaciente>? aRenovar)
        => aRenovar?.Values.Select(s => s.PacienteId).Distinct().Count();

    private static ItemDoBalcao Item(string chave, string titulo, int? valor, string detalhe, string tom)
        => new(chave, titulo, valor?.ToString(PtBr) ?? "—", valor is null ? "não foi possível conferir" : detalhe, tom);

    /// <summary>"52 anos · 14/10 · vem hoje" — sem idade quando a data não serve.</summary>
    public static AniversarianteDoBalcao Aniversariante(Aniversariante a)
        => new(a.PacienteId, a.Nome,
            (a.Idade is { } idade ? $"{idade} anos · " : string.Empty) + a.DiaEMes + (a.VemHoje ? " · vem hoje" : string.Empty),
            a.Telefone, a.VemHoje);

    /// <summary>A frase do rodapé; nulo = a leitura falhou.</summary>
    public static string RodapeAniversarios(int? quantos) => quantos switch
    {
        null => "Aniversariantes: não foi possível conferir",
        0 => "Nenhum aniversariante nesta semana",
        1 => "1 aniversariante nesta semana",
        var n => $"{n} aniversariantes nesta semana"
    };

    /// <summary>O parabéns que o balcão manda pelo WhatsApp (o mesmo texto da tela WPF).</summary>
    public static string Parabens(string nomePaciente)
        => $"Feliz aniversário, {PrimeiroNome(nomePaciente)}! Toda a equipe da clínica deseja um ótimo dia.";

    private static string PrimeiroNome(string nome)
        => nome.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? nome;
}
