using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que o "Marcar horário" do balcão AFIRMA sobre a hora, a ficha e o resumo — homologação da Recepção,
/// 2ª rodada, lote MARCAR (dez/2026). Mora ao lado de <see cref="AtendimentoDoBalcaoNaTela"/> (as regras do
/// Lançar/Marcar que já existiam) e pela mesma regra da casa: a tela desenha, a frase mora aqui, com teste.
///
/// Nada aqui RECUSA: hora fora do expediente, enfermagem numa consulta, ficha sem carteirinha são AVISOS. A
/// recusa continua sendo do <c>AgendaService</c> (duração, ano a mais de 2 anos) — a agenda avisa, não impede.
/// </summary>
public static class MarcacaoDoBalcaoNaTela
{
    private static readonly CultureInfo Brasil = new("pt-BR");

    // ==================== a hora (R1-D2, R8-D3, R2-D5, Clínico R8-A8) ====================

    /// <summary>
    /// O erro NO CAMPO da hora (R8-D3): "25:99" e "abc" ficavam em silêncio, e o botão só dizia "Falta: escolha o
    /// horário" — como se nada tivesse sido escrito. Em branco não é erro (as pílulas são o caminho normal).
    /// </summary>
    public static string? ErroDaHora(string? hora)
        => string.IsNullOrWhiteSpace(hora) || AtendimentoDoBalcaoNaTela.NormalizarHora(hora) is not null
            ? null
            : HoraInvalida;

    public const string HoraInvalida = "Hora inválida — use o formato 14:00 (de 00:00 a 23:59).";

    /// <summary>O botão de quem escreveu uma hora que não existe: "hora inválida", não "escolha o horário".</summary>
    public const string FaltaHoraInvalida = "Falta: hora inválida";

    /// <summary>
    /// A pendência do botão, corrigida para a hora ESCRITA e inválida: o rótulo e a frase do clique dizem que a
    /// hora é inválida. As outras pendências (e a hora em branco) passam como vieram.
    /// </summary>
    public static PendenciaDoBalcao? ComAHoraDigitada(PendenciaDoBalcao? falta, string? hora)
    {
        if (falta is not { Onde: OndeFalta.Hora } || ErroDaHora(hora) is not { } erro) return falta;
        var botao = falta.Botao.StartsWith("Falta: escolha o horário", StringComparison.Ordinal)
            ? FaltaHoraInvalida + falta.Botao["Falta: escolha o horário".Length..]
            : falta.Botao;
        return falta with { Botao = botao, Mensagem = erro };
    }

    /// <summary>
    /// A hora fora do expediente (R2-D5, R1-D2 "madrugada aceita"): AVISO, nunca recusa — a agenda aceita
    /// qualquer hora, e há encaixe fora da jornada. Com a jornada DECLARADA no cadastro do profissional, o aviso
    /// compara com ela (dia que ele não atende, hora fora das faixas); sem jornada declarada, compara com a
    /// grade da agenda (07:00–20:00), que é onde a madrugada ("03:00", "04:30") aparece.
    /// </summary>
    public static string? AvisoForaDoExpediente(Profissional? profissional, DateOnly dia, TimeOnly hora)
    {
        var rotulo = hora.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (profissional?.FaixasEm(dia.DayOfWeek) is { } declaradas)
        {
            var nome = profissional.Rotulo;
            var diaDaSemana = dia.ToString("dddd", Brasil);
            if (declaradas.Count == 0)
                return $"{nome} não atende {Artigo(diaDaSemana)} {diaDaSemana} pelo horário cadastrado. A agenda aceita — confira o dia antes de marcar.";
            if (!declaradas.Any(f => hora >= f.Inicio && hora < f.Fim))
                return $"{rotulo} fica fora do horário de atendimento de {nome} {Artigo(diaDaSemana)} {diaDaSemana} "
                       + $"({string.Join(" e ", declaradas)}). A agenda aceita — confira a hora antes de marcar.";
            return null;
        }
        return hora < Agendamento.AberturaPadraoGrade || hora >= Agendamento.FechamentoPadraoGrade
            ? $"{rotulo} fica fora do horário da agenda ({Agendamento.AberturaPadraoGrade:HH\\:mm}–"
              + $"{Agendamento.FechamentoPadraoGrade:HH\\:mm}). A agenda aceita — confira a hora antes de marcar."
            : null;
    }

    /// <summary>"no sábado", "na segunda-feira".</summary>
    private static string Artigo(string diaDaSemana)
        => diaDaSemana.StartsWith("sábado", StringComparison.Ordinal) || diaDaSemana.StartsWith("domingo", StringComparison.Ordinal)
            ? "no" : "na";

    // ==================== a ficha (R1-D11, Clínico R8-D2, R8-A3) ====================

    /// <summary>
    /// A linha "Carteirinha · vence" e o "Qual código libera primeiro?" são linguagem de GUIA (R1-D11, Clínico
    /// R8-D2): no particular não há guia, e "Carteirinha — · vence —" sobre quem paga do bolso confunde.
    /// </summary>
    public static bool MostraDadosDoPlano(bool particular) => !particular;

    /// <summary>"o de sempre dela" para a paciente, "dele" para o paciente (Clínico R8-D2).</summary>
    public static string ODeSempre(Sexo? sexo) => sexo == Sexo.Feminino ? "o de sempre dela" : "o de sempre dele";

    /// <summary>
    /// A ficha de CONVÊNIO sem número de carteirinha (Clínico R8-A3): só a médica via "Carteirinha não informada",
    /// e a guia nascia e ia para "A faturar". O aviso aparece já no "Antes de marcar". Particular, convênio a
    /// definir e carteirinha preenchida não têm o que avisar.
    /// </summary>
    public static string? AvisoSemCarteirinha(Paciente p, bool particular)
        => particular || p.ConvenioADefinir || SessaoParticular.PelaFicha(p) || !string.IsNullOrWhiteSpace(p.Carteirinha)
            ? null
            : $"{p.Nome} está sem número de carteirinha na ficha; o convênio recusa o atendimento sem ele. "
              + "Peça a carteirinha e complete o cadastro antes da sessão.";

    /// <summary>
    /// A caixa da coleta de preventivo (R1-D17): só na consulta individual de quem não é homem, fora do casal e da
    /// infertilidade — no casal ela aparecia para os dois. O horário que JÁ tem a coleta continua mostrando-a (a
    /// pessoa precisa poder desmarcar). Sexo não informado continua vendo a caixa: a ficha antiga não tem sexo.
    /// </summary>
    public static bool OferecePreventivo(bool ehConsulta, bool horarioJaTemColeta, bool emCasal, bool ehInfertilidade, Sexo? sexo)
        => ehConsulta && (horarioJaTemColeta || (!emCasal && !ehInfertilidade && sexo != Sexo.Masculino));

    // ==================== quem atende (Clínico R6-A6) ====================

    /// <summary>
    /// CONSULTA marcada com profissional de ENFERMAGEM (Clínico R6-A6): a enfermeira aparecia para "Consulta ·
    /// Psiquiatria" porque o cadastro a habilitava em tudo (R5-D6). Quem decide quem atende o quê é o cadastro
    /// (Profissionais e salas › habilitações); aqui é só o aviso, pelo conselho do TISS (02 = COREN) ou pelo
    /// registro que começa com "COREN". Aviso que erra num texto livre não trava nada; recusa erraria calada.
    /// </summary>
    public static string? AvisoEnfermagemNaConsulta(Profissional? profissional, bool ehConsulta)
        => ehConsulta && profissional is { } p && EhEnfermagem(p)
            ? $"{p.Rotulo} tem registro no COREN (enfermagem) — consulta médica é com quem tem CRM. "
              + "Confira quem atende; as modalidades de cada um ficam em Profissionais e salas."
            : null;

    private static bool EhEnfermagem(Profissional p)
        => p.ConselhoProfissional == "02"
           || (string.IsNullOrWhiteSpace(p.ConselhoProfissional)
               && (p.RegistroConselho?.TrimStart().StartsWith("COREN", StringComparison.OrdinalIgnoreCase) ?? false));

    // ==================== a cobrança (R8-D5, Clínico R8-A6) ====================

    /// <summary>
    /// A nota sob o botão quando a sessão vai DEBITAR do pacote (Clínico R8-A6): "A cobrança é registrada no caixa"
    /// logo abaixo de "DEBITA do pacote, sem cobrança no caixa" era contradição. E a escolha que o R8-D5 pediu
    /// ("usar o pacote ou cobrar avulso") JÁ EXISTE, no Finalizar — a marcação não debita nada.
    /// </summary>
    public const string NotaDoPacote =
        // D141: não há botão "Finalizar"; depois da sessão, o passo da Agenda se chama "Debitar pacote".
        "Atendimento particular com pacote: nada é debitado agora. Depois da sessão, no “Debitar pacote” da Agenda, "
        + "“Debitar 1 sessão do pacote” vem marcado — desmarque para cobrar avulso.";

    /// <summary>A nota sob o botão do Marcar: pacote, particular ou convênio, uma frase só, coerente com "O pagamento".</summary>
    public static string NotaSobOBotao(bool particular, bool debitaDoPacote, bool guiaNaMarcacao)
        => particular
            ? debitaDoPacote ? NotaDoPacote : AtendimentoDoBalcaoNaTela.NotaDoParticular
            : AtendimentoDoBalcaoNaTela.NotaDoRegistroNaMarcacao(guiaNaMarcacao);

    // ==================== o comprovante (R15-D2, Clínico R8-D3) ====================

    /// <summary>Os botões da pergunta do comprovante: "Cancelar" se lia como cancelar o horário (Clínico R8-D3).</summary>
    public const string BotaoBaixarComprovante = "Baixar";
    public const string BotaoFecharComprovante = "Fechar";

    /// <summary>A confirmação na tela depois de gerar (R15-D2: "a janela some sem dizer baixado").</summary>
    public static string ComprovanteGerado(string nomeDoArquivo) => $"Comprovante gerado: {nomeDoArquivo}.";

    // ==================== o resumo depois de gravar (R14-D1) ====================

    /// <summary>
    /// "O que foi marcado" CONGELADO no clique (R14-D1): calculado ao vivo, ele passava a dizer o dia que a pessoa
    /// mexeu DEPOIS de marcar, com a faixa verde dizendo o outro. Antes de gravar, o resumo acompanha o formulário.
    /// </summary>
    public static ResumoDoBalcao Mostrado(ResumoDoBalcao aoVivo, ResumoDoBalcao? gravado) => gravado ?? aoVivo;

    // ==================== sair sem marcar (R2-D4, R10-D1) ====================

    /// <summary>
    /// Há o que se perde num F5 (R10-D1)? Paciente escolhido ou observação escrita, e nada gravado ainda. A tela
    /// marca a página com <c>data-perde-no-f5="sim"</c> e o navegador da gestão pergunta antes de recarregar.
    /// </summary>
    public static bool TemRascunho(bool temPaciente, string? observacoes, bool gravado)
        => !gravado && (temPaciente || !string.IsNullOrWhiteSpace(observacoes));

    // ==================== a reabertura (R19-D1) ====================

    /// <summary>
    /// A data que ficou da marcação anterior (R19-D1): o "Marcar outro" mantém o dia e quem atende de propósito
    /// (marca-se em sequência), mas quem não olha cada campo marcava no dia errado. Dia diferente de hoje vira dica.
    /// </summary>
    public static string? DicaDaDataMantida(bool mantida, DateOnly data, DateOnly hoje)
        => mantida && data != hoje ? $"Mantida da marcação anterior ({AtendimentoDoBalcaoNaTela.QuandoPorExtenso(data, null)}) — confira o dia." : null;
}

/// <summary>As cinco linhas do quadro "O que vai ser marcado" / "O que foi marcado".</summary>
public sealed record ResumoDoBalcao(string Paciente, string Atendimento, string Quando, string Com);
