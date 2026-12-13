namespace Clinica.Application.CentroDeComando;

/// <summary>
/// Um recurso que o Gerente Geral tem HOJE: a chave da tela na suíte, o rótulo do menu, a área da
/// barra e o item-pai (quando é aba). <see cref="Requer"/> é só texto para a tela dizer de que
/// permissão o recurso depende — quem decide se abre é o próprio shell (<c>Host.TemTela</c>).
/// </summary>
/// <param name="PeloPaciente">Abre de dentro da ficha de um paciente (precisa de um paciente escolhido).</param>
/// <param name="Agrupa">É um item da barra que só agrupa abas (Dinheiro, Desempenho…).</param>
public sealed record RecursoDoGerente(
    string Chave, string Rotulo, string Area, string? Pai, string? Requer, bool PeloPaciente, bool Agrupa);

/// <summary>Uma área do centro de comando e os recursos de hoje que a resolvem.</summary>
public sealed record AreaDoCentro(string Chave, string Rotulo, string Pergunta, IReadOnlyList<string> Recursos);

/// <summary>
/// "Todos os recursos" (dez/2026): a lista COMPLETA das funções do Gerente Geral, na ordem da barra.
/// O centro de comando é uma porta a mais — nada sai do menu de hoje —, e esta lista é a prova
/// de que nenhuma função ficou sem caminho a partir dele. O teste
/// <c>CentroDeComando.RecursosCobremOCatalogoTests</c> reprova quando uma chave do
/// <c>catalogo-gestao.json</c> (gerado a partir dos módulos) não estiver aqui.
/// </summary>
public static class CatalogoDeRecursosDoGerente
{
    /// <summary>A chave do próprio centro (fica fora da lista: ele não abre a si mesmo).</summary>
    public const string ChaveDoCentro = "centro-de-comando";

    /// <summary>A visão anterior: a Mesa da direção, que continua sendo a tela de abertura.</summary>
    public const string ChaveDaMesa = "painel-direcao";

    public static IReadOnlyList<RecursoDoGerente> Todos { get; } =
    [
        new("painel-direcao", "Mesa da direção", "Gestão", null, "VerIndicadores", PeloPaciente: false, Agrupa: false),
        // Novas neste PR (Guia TISS e Radar), abertas de dentro do centro: não estavam no inventário de hoje.
        new("repasse-pelo-produzido", "Repasse pelo produzido", "Centro de comando", null, "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("recebimentos-convenio", "Recebimentos por convênio", "Centro de comando", null, "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("recuperacao-competencia", "Recuperação por competência", "Centro de comando", null, "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("direcao-dinheiro", "Dinheiro", "Gestão", null, null, PeloPaciente: false, Agrupa: true),
        new("resultado", "Resultado do mês", "Gestão", "Dinheiro", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("projecao-caixa", "Caixa dos próximos 90 dias", "Gestão", "Dinheiro", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("margem-por-sessao", "Margem por sessão", "Gestão", "Dinheiro", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("rentabilidade-convenio", "Rentabilidade por convênio", "Gestão", "Dinheiro", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("custo-transacao", "Custo de taxas e impostos", "Gestão", "Dinheiro", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("direcao-producao", "Desempenho", "Gestão", null, null, PeloPaciente: false, Agrupa: true),
        new("indicadores", "Relatórios / BI", "Gestão", "Desempenho", "VerIndicadores", PeloPaciente: false, Agrupa: false),
        new("tendencias", "Tendências", "Gestão", "Desempenho", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("producao", "Produção", "Gestão", "Desempenho", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("metas", "Metas", "Gestão", "Desempenho", "VerIndicadores", PeloPaciente: false, Agrupa: false),
        new("auditoria-atendimento", "Auditoria do atendimento", "Gestão", "Desempenho", "VerAuditoria", PeloPaciente: false, Agrupa: false),
        new("direcao-pacientes", "Pacientes e campanhas", "Gestão", null, null, PeloPaciente: false, Agrupa: true),
        new("origens-pacientes", "De onde vêm os pacientes", "Gestão", "Pacientes e campanhas", "GerenciarCampanhas", PeloPaciente: false, Agrupa: false),
        new("campanhas", "Campanhas", "Gestão", "Pacientes e campanhas", "GerenciarCampanhas", PeloPaciente: false, Agrupa: false),
        new("comissao-recuperacao", "Comissão de recuperação", "Gestão", "Pacientes e campanhas", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("precos", "Tabela de preços", "Gestão", null, null, PeloPaciente: false, Agrupa: true),
        new("precos-convenio", "Tabela de preço por convênio", "Gestão", "Tabela de preços", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("precos-particular", "Preços do particular", "Gestão", "Tabela de preços", "VenderPacote", PeloPaciente: false, Agrupa: false),
        new("repasse-medico", "Repasse médico", "Gestão", "Tabela de preços", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("conformidade", "Conformidade", "Gestão", null, null, PeloPaciente: false, Agrupa: true),
        new("auditoria", "Auditoria", "Gestão", "Conformidade", "VerAuditoria", PeloPaciente: false, Agrupa: false),
        new("documentos-emitidos", "Documentos emitidos", "Gestão", "Conformidade", "VerDocumentos", PeloPaciente: false, Agrupa: false),
        new("guarda-prontuario", "Guarda do prontuário", "Gestão", "Conformidade", "VerAuditoria", PeloPaciente: false, Agrupa: false),
        new("direcao-administracao", "Administração", "Gestão", null, null, PeloPaciente: false, Agrupa: true),
        new("configuracoes", "Configurações da clínica", "Gestão", "Administração", "GerenciarUsuarios", PeloPaciente: false, Agrupa: false),
        new("acessos", "Acessos", "Gestão", "Administração", "GerenciarUsuarios", PeloPaciente: false, Agrupa: false),
        new("importar-pacientes", "Importar pacientes", "Gestão", "Administração", "EditarPaciente", PeloPaciente: false, Agrupa: false),
        new("financeiro-caixa", "Caixa", "Financeiro", null, "VerFinanceiro", PeloPaciente: false, Agrupa: true),
        new("caixa", "Caixa", "Financeiro", "Caixa", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("fechamento-caixa", "Fechamento de caixa", "Financeiro", "Caixa", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("fluxo-caixa", "Fluxo de caixa", "Financeiro", "Caixa", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("financeiro-contas", "Contas", "Financeiro", null, "VerFinanceiro", PeloPaciente: false, Agrupa: true),
        new("contas", "Contas a pagar/receber", "Financeiro", "Contas", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("inadimplencia", "Quem me deve", "Financeiro", "Contas", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("plano-contas", "Plano de contas", "Financeiro", "Contas", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("financeiro-recebimentos", "Recebimentos", "Financeiro", null, "VerFinanceiro", PeloPaciente: false, Agrupa: true),
        new("recebiveis", "Recebíveis de cartão", "Financeiro", "Recebimentos", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("conciliacao", "Conciliação", "Financeiro", "Recebimentos", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("extrato-banco", "Extrato do banco", "Financeiro", "Recebimentos", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("taxas", "Taxas e impostos", "Financeiro", "Recebimentos", "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("estoque", "Estoque", "Financeiro", null, "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("repasses", "Repasses", "Financeiro", null, "VerFinanceiro", PeloPaciente: false, Agrupa: false),
        new("faturamento-gerencial", "Faturamento de guias", "Financeiro", null, "VerFaturamento", PeloPaciente: false, Agrupa: true),
        new("faturamento-resumo", "Resumo de faturamento", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-pendencias", "Pendências e baixas", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-guias", "Consultar guias", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-faturados", "Faturados", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-glosas", "Glosas e recursos", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-nc", "Não conformidades", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-tiss", "Lotes e XML TISS", "Financeiro", "Faturamento de guias", "VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("faturamento-relatorios", "Relatórios de guias", "Financeiro", null, "VerIndicadores", PeloPaciente: false, Agrupa: false),
        new("faturamento-parametros", "Regras e catálogos TISS", "Financeiro", null, "ConfigurarFaturamento", PeloPaciente: false, Agrupa: false),
        new("painel-recepcao", "Início", "Recepção", null, "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("pagamentos-recepcao", "Pagamentos", "Recepção", null, "VenderPacote", PeloPaciente: false, Agrupa: false),
        new("agenda", "Agenda", "Recepção", null, "VerAgenda", PeloPaciente: false, Agrupa: true),
        new("fila", "Agenda do dia", "Recepção", "Agenda", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("ocupacao-agenda", "Ocupação da agenda", "Recepção", "Agenda", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("ocupacao-especialidade", "Ocupação por tipo de atendimento", "Recepção", "Agenda", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("agenda-recepcao", "Agenda", "Recepção", "Agenda", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("consultorio-semana", "Minha semana", "Recepção", "Agenda", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("equipe", "Profissionais e salas", "Recepção", null, "GerenciarEquipe", PeloPaciente: false, Agrupa: false),
        new("pacientes", "Pacientes", "Recepção", null, "VerFichaPaciente", PeloPaciente: false, Agrupa: true),
        new("pacientes-recepcao", "Pacientes / CRM", "Recepção", "Pacientes", "VerFichaPaciente", PeloPaciente: false, Agrupa: false),
        new("consultorio-pacientes", "Pacientes", "Recepção", "Pacientes", "VerProntuario", PeloPaciente: false, Agrupa: false),
        new("atendimento", "Marcar", "Recepção", null, "EditarAgenda", PeloPaciente: false, Agrupa: true),
        new("marcar-horario", "Marcar horário", "Recepção", "Marcar", "EditarAgenda", PeloPaciente: false, Agrupa: false),
        new("lancamentos", "Lançamentos", "Recepção", "Marcar", "LancarAtendimento", PeloPaciente: false, Agrupa: false),
        new("consultas", "Consultas (convênio)", "Recepção", "Marcar", "LancarAtendimento", PeloPaciente: false, Agrupa: false),
        new("relacionamento", "Relacionamento", "Recepção", null, "VerAgenda", PeloPaciente: false, Agrupa: true),
        new("agenda-confirmacoes", "Confirmações de agenda", "Recepção", "Relacionamento", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("retorno-pacientes", "Fila 360", "Recepção", "Relacionamento", "VerFichaPaciente, GerenciarCampanhas, VerFaturamento", PeloPaciente: false, Agrupa: false),
        new("pedidos-enfermagem", "Pedidos da enfermagem", "Recepção", "Relacionamento", "EditarAgenda, VerAgenda, VerFichaPaciente", PeloPaciente: false, Agrupa: false),
        new("whatsapp-crm", "WhatsApp", "Recepção", null, "EditarAgenda", PeloPaciente: false, Agrupa: false),
        new("prontuario-geral", "Prontuário", "Recepção", null, "VerProntuario", PeloPaciente: false, Agrupa: true),
        new("prontuario", "Prontuário", "Recepção", "Prontuário", "VerProntuario", PeloPaciente: false, Agrupa: false),
        new("consultorio-prontuarios", "Prontuários", "Recepção", "Prontuário", "VerProntuario", PeloPaciente: false, Agrupa: false),
        new("consultorio-exames", "Exames", "Recepção", "Prontuário", "VerProntuario", PeloPaciente: false, Agrupa: false),
        new("documentos", "Documentos", "Recepção", null, "VerDocumentos", PeloPaciente: false, Agrupa: false),
        new("particular", "Particular e pacotes", "Recepção", null, "VenderPacote", PeloPaciente: false, Agrupa: true),
        new("pacotes", "Pacotes", "Recepção", "Particular e pacotes", "VenderPacote", PeloPaciente: false, Agrupa: false),
        new("ajuda", "Ajuda e suporte", "Recepção", null, null, PeloPaciente: false, Agrupa: false),
        new("consultorio-sessoes-enfermagem", "Sessões de enfermagem", "Clínico", null, "RegistrarEvolucaoEnfermagem", PeloPaciente: false, Agrupa: false),
        new("consultorio-agenda", "Minha agenda", "Clínico", null, "VerAgenda", PeloPaciente: false, Agrupa: true),
        new("consultorio-meu-dia", "Meu dia", "Clínico", "Minha agenda", "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("consultorio-registros-pendentes", "Sessões sem evolução", "Clínico", "Minha agenda", "VerProntuario", PeloPaciente: false, Agrupa: false),
        new("receituario", "Prescrições", "Clínico", null, "VerProntuario", PeloPaciente: false, Agrupa: true),
        new("consultorio-prescricoes", "Prescrições", "Clínico", "Prescrições", "VerProntuario", PeloPaciente: false, Agrupa: false),
        new("consultorio-prescricao-infusao", "Prescrição de infusão", "Clínico", "Prescrições", "Prescrever", PeloPaciente: false, Agrupa: false),
        new("consultorio-medicamentos", "Medicamentos", "Clínico", "Prescrições", "Prescrever", PeloPaciente: false, Agrupa: false),
        new("consultorio-enfermagem", "Infusões e enfermagem", "Clínico", null, "VerAgenda", PeloPaciente: false, Agrupa: true),
        new("consultorio-sala-infusao", "Sala de infusão", "Clínico", "Infusões e enfermagem", "ChecarPrescricao", PeloPaciente: false, Agrupa: false),
        new("enfermagem", "Enfermagem", "Clínico", "Infusões e enfermagem", "RegistrarEvolucaoEnfermagem", PeloPaciente: false, Agrupa: false),
        new("consultorio-meus-numeros", "Meus números", "Clínico", null, "VerAgenda", PeloPaciente: false, Agrupa: false),
        new("consultorio-atendimento", "Atendimento", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-atendimento-enfermagem", "Atendimento de enfermagem", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-avaliacoes", "Avaliações", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-evolucao-dor", "Evolução da dor", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-exames-anexos", "Exames e anexos", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-medidas", "Medidas", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-paciente", "Paciente", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("consultorio-prontuario", "Prontuário", "Dentro da ficha do paciente", null, "VerProntuario", PeloPaciente: true, Agrupa: false),
        new("ficha-balcao", "Ficha do paciente", "Dentro da ficha do paciente", null, "VerFichaPaciente", PeloPaciente: true, Agrupa: false),
    ];

    public static IReadOnlyList<AreaDoCentro> Areas { get; } =
    [
        new("visao-geral", "Visão geral", "Como está o mês?",
            ["painel-direcao", "resultado", "projecao-caixa"]),
        new("pendencias", "Pendências", "O que está parado e quem resolve?",
            ["faturamento-pendencias", "faturamento-nc", "faturamento-glosas", "conciliacao", "inadimplencia", "agenda-recepcao"]),
        new("producao", "Produção", "Quanto foi feito e quanto está marcado?",
            ["producao", "tendencias", "auditoria-atendimento", "ocupacao-agenda", "ocupacao-especialidade"]),
        new("convenios", "Convênios", "Quanto cada pagador produziu e o que falta faturar?",
            ["recebimentos-convenio", "recuperacao-competencia", "faturamento-resumo", "faturamento-faturados", "faturamento-tiss", "faturamento-guias", "rentabilidade-convenio",
             "precos-convenio", "faturamento-relatorios"]),
        new("financeiro", "Financeiro", "Quanto entrou e quanto falta entrar?",
            ["recebimentos-convenio", "caixa", "fechamento-caixa", "fluxo-caixa", "contas", "inadimplencia", "extrato-banco", "recebiveis", "taxas",
             "resultado", "custo-transacao", "plano-contas"]),
        new("repasses", "Repasses", "Quanto devo aos profissionais?",
            ["repasse-pelo-produzido", "repasses", "repasse-medico", "comissao-recuperacao"]),
        new("desempenho", "Desempenho", "Como a clínica está indo?",
            ["indicadores", "metas", "tendencias", "margem-por-sessao", "origens-pacientes", "campanhas"]),
        new("todos", "Todos os recursos", "Onde está a função que eu usava?", []),
    ];

    public static RecursoDoGerente? Buscar(string chave)
        => Todos.FirstOrDefault(r => string.Equals(r.Chave, chave, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Filtro da lista: pelo rótulo, pela área, pelo item-pai ou pela chave, sem acento e sem caixa.
    /// Vazio devolve tudo.
    /// </summary>
    public static IReadOnlyList<RecursoDoGerente> Filtrar(IEnumerable<RecursoDoGerente> recursos, string? termo)
    {
        var t = SemAcento(termo?.Trim());
        if (string.IsNullOrEmpty(t)) return recursos.ToList();
        return recursos.Where(r => SemAcento(r.Rotulo).Contains(t) || SemAcento(r.Area).Contains(t)
                                   || SemAcento(r.Pai).Contains(t) || SemAcento(r.Chave).Contains(t)).ToList();
    }

    private static string SemAcento(string? s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var d = s.Normalize(System.Text.NormalizationForm.FormD);
        var b = new System.Text.StringBuilder(d.Length);
        foreach (var c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }
}
