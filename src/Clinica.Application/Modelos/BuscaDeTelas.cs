using System.Globalization;
using System.Text;

namespace Clinica.Application.Modelos;

/// <summary>
/// A régua do "Buscar tela (Ctrl+F)" da moldura (homologação R2, dez/2026 — R2-D1 e R2-D2).
///
/// - SEM ACENTO e sem caixa: "convenio" acha "Consultas de convênio"; "ferias" acha o que fala de férias.
///   Quem digita no balcão não para para pôr acento.
/// - PALAVRAS DO BALCÃO: a recepção procura pelo que tem na mão ("recibo", "declaração", "atestado",
///   "caixa", "férias"), não pelo nome da tela. Cada tela tem as palavras dela aqui, por chave; a
///   busca continua mostrando o NOME DO MENU da tela, para a pessoa aprender onde ela fica.
///   A palavra só leva a telas que o acesso da pessoa já alcança — quem filtra é a moldura.
/// </summary>
public static class BuscaDeTelas
{
    private static readonly Dictionary<string, string[]> Palavras = new(StringComparer.Ordinal)
    {
        ["documentos"] = ["recibo", "declaração", "declaracao", "atestado", "comprovante", "termo", "documento"],
        ["pagamentos-recepcao"] = ["caixa", "receber", "recebimento", "pagamento", "pix", "cartão", "dinheiro", "recibo"],
        ["agenda-recepcao"] = ["férias", "feriado", "folga", "fechar agenda", "fechar a agenda", "bloquear", "bloqueio", "horários e travas", "grade"],
        ["ocupacao-agenda"] = ["férias", "feriado", "fechar agenda", "ocupação", "semana"],
        ["fila"] = ["hoje", "chegada", "chegou", "fila", "recepcionar"],
        ["pacientes-recepcao"] = ["cadastro", "ficha", "paciente", "cadastrar"],
        ["marcar-horario"] = ["agendar", "marcar", "marcação", "encaixe", "horário"],
        ["lancamentos"] = ["lançar", "lançamento", "atendimento"],
        ["consultas"] = ["guia", "convênio", "renovar consulta"],
        ["agenda-confirmacoes"] = ["confirmar", "confirmação", "lembrete"],
        ["retorno-pacientes"] = ["recall", "retorno"],
        ["pedidos-enfermagem"] = ["enfermagem", "pedido"],
        ["whatsapp-crm"] = ["mensagem", "conversa", "zap"],
        ["pacotes"] = ["pacote", "sessões"],
        ["precos-particular"] = ["preço", "valor", "tabela de preço"],
        ["consultorio-semana"] = ["semana", "semana da equipe", "profissional"],
        ["ajuda"] = ["dúvida", "suporte", "como fazer", "férias"],
        // As da direção (G3-D1, homologação de 11/12/2026).
        ["acessos"] = ["usuário", "usuarios", "senha", "login", "permissão", "perfil", "autenticador"],
        ["configuracoes"] = ["backup", "cópia de segurança", "cópia", "dados da clínica", "cnpj", "razão social"],
        ["importar-pacientes"] = ["planilha", "csv", "importação"],
        ["auditoria"] = ["histórico", "log", "quem fez", "trilha"],
        ["metas"] = ["objetivo", "meta"],
        ["caixa"] = ["lançamento", "dinheiro", "pagamento"],
        ["conformidade"] = ["lgpd", "privacidade", "prontuário aberto"],
    };

    /// <summary>O texto sem acento, minúsculo e sem espaço sobrando — a forma em que tudo é comparado.</summary>
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
        var decomposto = texto.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposto.Length);
        foreach (var c in decomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>O termo digitado (já normalizado) aparece no texto, sem olhar acento nem caixa.</summary>
    public static bool Contem(string? texto, string termoNormalizado)
        => termoNormalizado.Length > 0 && Normalizar(texto).Contains(termoNormalizado, StringComparison.Ordinal);

    /// <summary>O termo casa com uma das palavras do balcão da tela da chave.</summary>
    public static bool CasaPalavra(string chave, string termoNormalizado)
        => termoNormalizado.Length > 0 && Palavras.TryGetValue(chave, out var lista)
           && lista.Any(p => Normalizar(p).Contains(termoNormalizado, StringComparison.Ordinal));
}
