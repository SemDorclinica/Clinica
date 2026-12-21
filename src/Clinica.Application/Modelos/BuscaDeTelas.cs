using System.Globalization;
using System.Text;

namespace Clinica.Application.Modelos;

/// <summary>
/// A régua da busca da moldura, "Ir para ou fazer" (Ctrl K; no aplicativo também Ctrl+F) (homologação R2, dez/2026 — R2-D1 e R2-D2).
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
    /// <summary>A frase de quando nada casa (D47) — sem "no seu acesso", que fazia o gerente achar que lhe faltava permissão.</summary>
    public const string NadaEncontrado = "Nenhuma tela com essa palavra.";

    private static readonly Dictionary<string, string[]> Palavras = new(StringComparer.Ordinal)
    {
        ["documentos"] = ["recibo", "declaração", "declaracao", "atestado", "comprovante", "termo", "documento", "nota", "segunda via"],
        ["pagamentos-recepcao"] = ["caixa", "receber", "recebimento", "pagamento", "pix", "cartão", "dinheiro", "recibo", "cobrar"],
        ["agenda-recepcao"] = ["férias", "feriado", "folga", "fechar agenda", "fechar a agenda", "bloquear", "bloqueio", "horários e travas", "grade"],
        ["ocupacao-agenda"] = ["férias", "feriado", "fechar agenda", "ocupação", "semana", "tipo de atendimento", "por especialidade"],
        ["fila"] = ["hoje", "chegada", "chegou", "fila", "recepcionar"],
        ["pacientes-recepcao"] = ["cadastro", "ficha", "paciente", "cadastrar"],
        ["marcar-horario"] = ["agendar", "marcar", "marcação", "encaixe", "horário"],
        ["lancamentos"] = ["lançar", "lançamento", "atendimento"],
        ["consultas"] = ["convênio", "renovar consulta"],
        ["agenda-confirmacoes"] = ["confirmar", "confirmação", "lembrete"],
        ["retorno-pacientes"] = ["recall", "retorno"],
        ["pedidos-enfermagem"] = ["enfermagem", "pedido"],
        ["whatsapp-crm"] = ["mensagem", "conversa", "zap"],
        ["pacotes"] = ["pacote", "sessões", "sessoes compradas"],
        ["precos-particular"] = ["preço", "valor", "tabela de preço", "valor da sessao"],
        ["consultorio-semana"] = ["semana", "minha semana", "profissional"],
        // A porta da equipe da mesma tela (D69): "semana da equipe" acha a que mostra a clínica inteira.
        ["agenda-semana-equipe"] = ["semana", "semana da equipe", "equipe", "ferias", "folga", "ausencia", "afastamento", "escala", "quem esta fora"],
        ["agenda-pendencias"] = ["sem evolução", "evolução pendente", "faltas", "faltou", "cancelamento", "confirmação", "sem confirmação", "equipe"],
        ["agenda-sem-evolucao"] = ["sem evolução", "evolução pendente", "equipe"],
        ["ajuda"] = ["dúvida", "suporte", "como fazer", "férias"],
        // As da direção (G3-D1, homologação de 11/12/2026).
        ["acessos"] = ["usuário", "usuarios", "senha", "login", "permissão", "perfil", "autenticador"],
        ["configuracoes"] = ["backup", "cópia de segurança", "cópia", "dados da clínica", "cnpj", "razão social", "tiss", "tuss", "códigos", "regras do convênio", "integrações"],
        // A Administração da Gestão nova (21/12/2026): as palavras das telas que viraram uma só.
        ["pessoas-acessos"] = ["usuário", "usuarios", "senha", "login", "permissão", "perfil", "autenticador", "acessos", "profissional", "funcionário", "equipe"],
        ["registros"] = ["auditoria", "histórico", "histórico de alterações", "log", "quem fez", "trilha", "documentos emitidos", "recibo", "segunda via", "guarda do prontuário", "prontuário"],
        ["estoque-saldos"] = ["insumo", "material", "validade", "vencido", "lote", "mínimo"],
        ["estoque-movimentos"] = ["inventário", "contagem", "contar estoque", "entrada", "saida", "perda", "estornar"],
        ["estoque-compras"] = ["compra", "repor", "nota de compra", "fornecedor", "receber compra"],
        ["importar-pacientes"] = ["planilha", "csv", "importação"],
        ["auditoria"] = ["histórico", "log", "quem fez", "trilha"],
        ["metas"] = ["objetivo", "meta"],
        ["caixa"] = ["lançamento", "dinheiro", "pagamento", "pix", "despesa", "receita", "entrada", "saida", "sangria", "suprimento", "recebimento"],
        ["conformidade"] = ["lgpd", "privacidade", "prontuário aberto"],
        // As do financeiro (D47, homologação de 11/12/2026): "pix", "maquininha", "ofx"…
        ["fechamento-caixa"] = ["fechar o caixa", "conferir caixa"],
        ["fluxo-caixa"] = ["receita", "despesa", "entrada", "saida"],
        ["contas"] = ["despesa", "receita", "boleto", "fornecedor", "conta a pagar", "conta a receber", "vencimento",
            // Os nomes das telas que viraram Contas (21/12/2026).
            "quem me deve", "em atraso", "caixa do dia", "fechamento de caixa", "custo de receber", "taxas e impostos"],
        ["inadimplencia"] = ["inadimplencia", "inadimplente", "devedor", "devendo", "em atraso", "cobranca", "quem deve"],
        ["plano-contas"] = ["categoria", "categorias", "classificacao"],
        ["recebiveis"] = ["maquininha", "cartao", "credito", "debito", "antecipacao"],
        ["taxas"] = ["maquininha", "taxa do cartao", "imposto", "mdr"],
        ["custo-transacao"] = ["maquininha", "taxa do cartao"],
        ["extrato-banco"] = ["ofx", "banco", "extrato", "importar extrato"],
        ["documentos-emitidos"] = ["recibo", "segunda via"],
        // D180 (F10.23): quem atende procura o papel pelo nome dele — "atestado" não achava nada para a Psicologia.
        ["consultorio-prescricoes"] = ["atestado", "declaração", "declaracao", "comparecimento", "relatório", "receita", "documento"],
        ["comissao-recuperacao"] = ["comissao"],
        ["repasse-medico"] = ["comissao", "repasse"],
        ["resultado"] = ["receita", "despesa", "lucro", "dre", "produção pela tabela", "rentabilidade por convênio"],
        // As telas da Gestão nova (21/12/2026): as palavras do dia a dia e os nomes das telas que viraram parte delas.
        ["painel-direcao"] = ["mesa da direção", "painel", "pauta"],
        ["contas-hoje"] = ["vence hoje", "pagar hoje", "receber hoje"],
        ["contas-conferir"] = ["conferir pagamento", "recebíveis de cartão", "maquininha", "cartão", "crédito", "débito", "extrato do banco", "ofx"],
        ["convenios-a-receber"] = ["demonstrativos", "conferência do circuito", "apuração", "previsão por convênio", "lote", "glosa", "valor pago"],
        ["precos-e-prazos"] = ["tabela de preço por convênio", "prazo de pagamento por operadora", "operadora"],
        ["valores-do-repasse"] = ["regras de repasse", "percentual", "comissão"],
        ["profissionais"] = ["profissionais e salas", "médico", "psicólogo", "equipe", "conselho"],
        ["previsao-recebimento"] = ["próximos 90 dias", "caixa dos próximos 90 dias", "projeção", "fluxo de caixa"],
        ["indicadores-metas"] = ["tendências", "metas", "saúde dos pacientes", "margem por sessão", "objetivo", "desempenho"],
        // As telas da etapa B do Gerente v2 (#108).
        ["repasse-do-mes"] = ["repasse", "apurar repasse", "pagamento do médico", "pagar medico", "produção do profissional", "comissão"],
        ["demonstrativos-convenio"] = ["demonstrativo", "pago a menor", "valor pago", "lote pago", "retorno do convênio"],
        ["fornecedores"] = ["fornecedor", "credor", "compra", "quem eu devo", "pagar fornecedor"],
        ["folgas-ferias"] = ["ferias", "folga", "ausencia", "afastamento", "escala", "quem esta fora"],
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
