using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>Os horários de um profissional que passaram do prazo SEM chegada — uma linha do sino.</summary>
/// <param name="Chave">A chave do visto/lido no sino: muda quando entra horário novo ou sai algum.</param>
/// <param name="DeDiasAnteriores">
/// A linha é do aviso de DIAS ANTERIORES (dez/2026): horários de profissional sem a conclusão automática
/// (ou anteriores à data dela) que passaram do dia ainda em "Agendado", com ou sem chegada.
/// </param>
/// <param name="ComEvolucao">
/// Quantos desses horários já têm EVOLUÇÃO vigente (dez/2026): o profissional escreveu a sessão, então o
/// paciente veio — falta a recepção registrar o "Veio" (chegada) para a guia nascer. Decisão do dono:
/// quem gera a guia é a chegada ou o atendimento concluído, nunca a evolução sozinha.
/// </param>
public sealed record HorariosSemChegada(int ProfissionalId, string Profissional, int Quantos, DateTime MaisAntigo, string Chave,
    bool DeDiasAnteriores = false, int ComEvolucao = 0)
{
    /// <summary>"3 horários sem chegada na agenda de Dra. Ana: confirme falta ou presença."</summary>
    public string Frase => (DeDiasAnteriores
            ? ConclusaoPorProfissional.FraseDeDiasAnteriores(Profissional, Quantos)
            : ConclusaoPorProfissional.FraseSemChegada(Profissional, Quantos))
        + ConclusaoPorProfissional.FraseComEvolucao(ComEvolucao);
}

/// <summary>
/// A CONCLUSÃO AUTOMÁTICA POR PROFISSIONAL (nov/2026 — pedido da gerência: a médica não usa o sistema,
/// ninguém conclui as sessões dela e as guias não nascem). A regra mora aqui, com teste; quem roda é o
/// <c>ConclusaoAutomaticaService</c> (Infrastructure), no mesmo relógio da conclusão por prazo — a API
/// do portal na VPS, 24 h, e os apps abertos.
/// <list type="bullet">
/// <item>Liga por PROFISSIONAL (<see cref="Profissional.ConcluirAutomaticamenteHoras"/>), nunca pelo nome.</item>
/// <item>Só conclui o horário com CHEGADA registrada (decisão do dono): sem chegada, ninguém sabe se a
/// consulta aconteceu, e cobrar o que não aconteceu é pior do que esperar a recepção.</item>
/// <item>Conclui pelo MESMO núcleo do "Concluir" (<c>AgendaService.ConcluirAtendimentoClinicoAsync</c>):
/// atendimento, códigos (as guias pendentes de baixa), particular e pacote como no clique.</item>
/// <item>Não escreve prontuário: sem evolução, e a sessão não entra em "sessões sem evolução".</item>
/// </list>
/// </summary>
public static class ConclusaoPorProfissional
{
    /// <summary>O prazo que vale: 1 a <see cref="Profissional.ConcluirAutomaticamenteHorasMaximo"/> horas; o resto é desligado.</summary>
    public static int? Horas(Profissional? profissional)
        => profissional?.ConcluirAutomaticamenteHoras is { } h and > 0 and <= Profissional.ConcluirAutomaticamenteHorasMaximo ? h : null;

    /// <summary>
    /// O horário está no alcance da regra? Só a partir da data do cadastro (<see cref="Profissional.ConcluirAutomaticamenteDesde"/>);
    /// sem data, nada — a regra nunca anda para trás.
    /// </summary>
    public static bool NoAlcance(Profissional profissional, DateTime horario)
        => profissional.ConcluirAutomaticamenteDesde is { } desde && horario >= desde.Date;

    /// <summary>O prazo venceu? Consulta às 09:00 com 10 horas → às 19:00 (inclusive).</summary>
    public static bool Venceu(DateTime horario, int horas, DateTime agora) => horario.AddHours(horas) <= agora;

    /// <summary>
    /// Quem assina na trilha: o SISTEMA, com a regra que agiu — "Conclusão automática (Dra. Ana, 10h)".
    /// Nunca um usuário humano: ninguém clicou. Cabe nas colunas de operador (a da trilha tem 80).
    /// </summary>
    public static string Operador(Profissional profissional, int horas)
    {
        var nome = string.IsNullOrWhiteSpace(profissional.NomeCurto) ? profissional.Nome : profissional.NomeCurto!;
        nome = nome.Trim();
        if (nome.Length > 40) nome = nome[..40].TrimEnd();
        return $"Conclusão automática ({nome}, {horas}h)";
    }

    /// <summary>O detalhe da trilha: o horário, o prazo e a hora em que o sistema concluiu.</summary>
    public static string Detalhe(Agendamento horario, int horas, DateTime agora)
        => $"Sessão de {horario.DataHora:dd/MM/yyyy HH:mm} concluída às {agora:dd/MM/yyyy HH:mm}: chegada registrada às "
           + $"{horario.ChegadaEm:HH:mm} e ninguém concluiu em {horas} horas (regra do profissional). Ato do sistema; "
           + "não representa evolução, avaliação ou assinatura médica.";

    /// <summary>A frase do sino para os horários sem chegada.</summary>
    public static string FraseSemChegada(string profissional, int quantos)
        => quantos == 1
            ? $"1 horário sem chegada na agenda de {profissional}: confirme falta ou presença."
            : $"{quantos} horários sem chegada na agenda de {profissional}: confirme falta ou presença.";

    /// <summary>
    /// A frase do sino para os horários de DIAS ANTERIORES ainda em "Agendado" (dez/2026). Nasceu do
    /// 14/09/2026: vários horários da Amil ficaram "Agendado" sem atendimento enquanto a sessão era
    /// cobrada da operadora — a guia não nasceu aqui e o faturamento não a viu. Diz onde se resolve.
    /// </summary>
    public static string FraseDeDiasAnteriores(string profissional, int quantos)
        => profissional == SemProfissional
            // A conclusão automática é POR profissional e não alcança horário sem ele (decisão do dono,
            // 02/12): a pendência é da recepção, e a frase diz o que destrava.
            ? (quantos == 1 ? "1 horário SEM PROFISSIONAL de dia anterior ainda como Agendado"
                            : $"{quantos} horários SEM PROFISSIONAL de dias anteriores ainda como Agendado")
              + ": escolha o profissional (com a chegada registrada, a conclusão automática passa a alcançá-los), marque a falta ou lance o atendimento."
            : (quantos == 1
               ? $"1 horário de dia anterior ainda como Agendado na agenda de {profissional}"
               : $"{quantos} horários de dias anteriores ainda como Agendado na agenda de {profissional}")
           + ": lance o atendimento, marque a falta ou confira em \"Conferir atendimentos (horários parados)\".";

    /// <summary>O complemento da frase quando há evolução sem atendimento ("" = nenhuma).</summary>
    public static string FraseComEvolucao(int comEvolucao) => comEvolucao switch
    {
        <= 0 => "",
        1 => " 1 deles já tem evolução: o paciente veio — registre a chegada para a guia nascer.",
        _ => $" {comEvolucao} deles já têm evolução: o paciente veio — registre a chegada para a guia nascer."
    };

    /// <summary>O rótulo de quem não tem profissional no horário (agenda importada, marcação sem médico).</summary>
    public const string SemProfissional = "sem profissional";

    /// <summary>A chave do sino do aviso de dias anteriores — o prefixo a separa da de sem chegada.</summary>
    public static string ChaveDeDiasAnteriores(int profissionalId, int ultimoAgendamentoId, int quantos)
        => $"DA:{profissionalId}:{ultimoAgendamentoId}:{quantos}";

    /// <summary>
    /// Quantos horários o relógio conclui por volta (1 por minuto): cada um é uma transação curta; 50 por
    /// minuto dão conta de um mês retroativo de uma agenda cheia em poucos minutos sem segurar o portal.
    /// </summary>
    public const int MaximoPorVolta = 50;

    /// <summary>
    /// Teto de segurança da conclusão retroativa: mesmo com a data "a partir de" mais antiga, o relógio não
    /// conclui horário com mais de 120 dias — a mesma janela da conferência de horários parados
    /// (<c>ConciliacaoAgendaService.JanelaPadraoDias</c>), onde o que ficou de fora continua visível.
    /// É também a janela do sino (os horários sem desfecho): o corte de 30 dias saiu em dez/2026.
    /// </summary>
    public const int DiasMaximoRetroativo = 120;

    /// <summary>A chave do sino: o profissional, o horário mais novo e a quantidade — notícia nova muda a chave.</summary>
    public static string ChaveSemChegada(int profissionalId, int ultimoAgendamentoId, int quantos)
        => $"SC:{profissionalId}:{ultimoAgendamentoId}:{quantos}";
}
