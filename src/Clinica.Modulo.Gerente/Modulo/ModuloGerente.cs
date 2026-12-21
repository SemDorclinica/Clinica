using Clinica.Desktop.Shell.Componentes;
using Clinica.Desktop.Shell.Modulos;
using Clinica.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Gerente.Modulo;

/// <summary>
/// Módulo do Gerente Geral (parcela 5): Indicadores (BI), Faturamento consolidado
/// (leitura), Campanhas (confirmação, NPS e recall) e Acessos (usuários e permissões).
///
/// Só entram aqui as telas que SÓ fazem sentido para a direção — o Gerente já carrega
/// Recepção e Financeiro inteiros, e repetir o que eles fazem seria manter a mesma
/// tela em dois lugares.
///
/// A ordem é a da pergunta que a direção faz: "como a clínica está" (indicadores),
/// "estamos perdendo faturamento?" (faturamento), "o que estamos fazendo a respeito"
/// (campanhas), "quem fez isso?" (auditoria) e, por último, quem pode o quê — que se
/// mexe raramente.
/// </summary>
public sealed class ModuloGerente : IModuloApp
{
    public const string ChavePainel = ChavesSuite.PainelDirecao;
    public const string ChaveIndicadores = "indicadores";
    public const string ChaveFaturamento = "faturamento-resumo";
    public const string ChaveCusto = "custo-transacao";
    public const string ChaveRentabilidade = "rentabilidade-convenio";
    public const string ChavePrecos = "precos-convenio";
    /// <summary>Prazo de pagamento por operadora: aba própria (#15), antes uma seção dentro da tela de preços.</summary>
    public const string ChavePrazos = "prazos-convenio";
    /// <summary>O item composto "Tabela de preço": Convênios (deste módulo) · Particular (shell, via Recepção).</summary>
    public const string ChaveGrupoPrecos = "precos";
    public const string ChaveCampanhas = "campanhas";
    public const string ChaveAuditoria = "auditoria";

    /// <summary>
    /// A guarda do prontuário (parcela 52) — a tela que responde "como você garante 20
    /// anos?" a quem audita a clínica. Fica no Gerente porque quem responde a auditoria é
    /// a direção, e porque exportar a base inteira não é ato de balcão.
    /// </summary>
    public const string ChaveGuarda = "guarda-prontuario";
    public const string ChaveAcessos = "acessos";
    public const string ChaveConfiguracoes = "configuracoes";
    public const string ChaveMetas = "metas";

    /// <summary>Caixa dos próximos 90 dias (etapa "Dinheiro", out/2026), aba do Dinheiro.</summary>
    public const string ChaveProjecaoCaixa = "projecao-caixa";
    public const string ChaveMargem = "margem-por-sessao";
    /// <summary>Saúde dos pacientes (dez/2026): retenção, abandono, ticket médio e LTV, pelo atendimento.</summary>
    public const string ChaveSaudePacientes = "saude-pacientes";
    public const string ChaveOrigens = "origens-pacientes";

    /// <summary>
    /// A auditoria do atendimento das secretárias no WhatsApp (26/10, pedido da direção): o @SemDor pré-avalia a
    /// amostra da semana e a gerente confirma ou corrige. Aba "Atendimento" do Desempenho.
    /// </summary>
    public const string ChaveAuditoriaAtendimento = "auditoria-atendimento";

    /// <summary>
    /// A verificação da comissão de recuperação (out/2026, pedido da clínica): o VALOR e a
    /// VALIDAÇÃO moram aqui, na gestão; a recepção e o faturamento só assumem e falam com o
    /// paciente na fila do Acompanhamento, sem ver dinheiro.
    /// </summary>
    public const string ChaveComissaoRecuperacao = "comissao-recuperacao";

    /// <summary>
    /// O que SAIU da clínica no período (set/2026, tela 4 do mockup aprovado
    /// "documentos nas quatro telas") — a leitura agregada dos papéis emitidos.
    /// </summary>
    public const string ChaveDocumentosEmitidos = "documentos-emitidos";

    /// <summary>
    /// Importar pacientes do sistema anterior (set/2026). Fica no Gerente e não na
    /// Recepção porque é ato de MIGRAÇÃO, feito uma vez pela direção — e porque cria
    /// centenas de fichas num clique, o que não é trabalho de balcão.
    /// </summary>
    public const string ChaveImportacao = ChavesSuite.ImportarPacientes;

    // ===== Itens COMPOSTOS (parcela 55) =====
    // A Direção é quem publica os que ATRAVESSAM módulo, porque ela é o único app que
    // carrega todos — e porque, sem ela carregada, cada sub-tela volta a ser item de
    // menu no app dono (ver o comentário da tela órfã no ShellViewModel).
    public const string ChaveGrupoDinheiro = "direcao-dinheiro";
    public const string ChaveGrupoProducao = "direcao-producao";
    /// <summary>
    /// Rentabilidade (21/12/2026): quanto cada atendimento rende — a produção pela tabela, a margem por sessão
    /// e o convênio por inteiro. Saiu do Dinheiro e do Desempenho, que tinham cinco abas cada.
    /// </summary>
    public const string ChaveGrupoRentabilidade = "direcao-rentabilidade";
    /// <summary>
    /// A produção DA GESTÃO (dez/2026): sessões de convênio realizadas e o que valem pela tabela.
    /// Chave própria, e não a do Financeiro (<see cref="ChavesSuite.Producao"/>), que conta guias
    /// baixadas para a conferência do balcão. São duas perguntas, então são duas portas.
    /// </summary>
    public const string ChaveProducaoAtendimento = "producao-atendimento";
    public const string ChaveGrupoPacientes = "direcao-pacientes";
    public const string ChaveGrupoConformidade = "conformidade";

    /// <summary>
    /// Administração (out/2026): Configurações · Acessos · Importar pacientes — o que se mexe
    /// raramente e muda a clínica inteira. Chave NOVA de composto; as chaves das três telas
    /// continuam as de sempre (contrato de navegação entre módulos).
    /// </summary>
    public const string ChaveGrupoAdministracao = "direcao-administracao";

    /// <summary>
    /// Ajuda e suporte — tela do SHELL; os QUATRO módulos publicam a MESMA chave
    /// (<see cref="ChavesSuite.Ajuda"/>), e a dedupe do shell funde numa linha só.
    /// </summary>
    public const string ChaveAjuda = ChavesSuite.Ajuda;

    // As telas do Gerente v2 (#15). São itens OCULTOS: só a navegação v2 as mostra, como abas. A aba
    // Pendências (guias a pedir ao paciente) saiu em 21/12/2026: "Guias não é baseamento para nada".
    public const string ChaveCircuito = "gestao-circuito";
    public const string ChaveApuracao = "gestao-apuracao";
    public const string ChavePrevisaoConvenio = "gestao-previsao-convenio";
    /// <summary>Resultados › Previsão de recebimento (nova Gestão, dez/2026): o que entra por mês e por origem, sem saldo.</summary>
    public const string ChavePrevisaoRecebimento = "previsao-recebimento";
    /// <summary>Resultados › Indicadores e metas (nova Gestão, dez/2026): metas, tendência, margem e retorno numa tela.</summary>
    public const string ChaveIndicadoresMetas = "indicadores-metas";

    // As telas da etapa B do Gerente v2 (#108). Também ocultas: são abas dos setores.
    /// <summary>Folgas e férias da equipe: o fechamento de agenda de cada profissional, lido por pessoa e por ano.</summary>
    public const string ChaveFolgasFerias = "folgas-ferias";
    /// <summary>Fornecedores: o nome das contas a pagar e das compras do estoque, com o que está em aberto e o pago no ano.</summary>
    public const string ChaveFornecedores = "fornecedores";
    public const string ChaveDemonstrativos = "demonstrativos-convenio";
    /// <summary>Repasse do mês pelo ATENDIMENTO (18/12/2026): sessões × regra, apurar e cancelar.</summary>
    public const string ChaveRepasseDoMes = ChavesSuite.RepasseDoMes;
    /// <summary>Gestão nova (21/12/2026): faltas, confirmações e sessões sem evolução numa página.</summary>
    public const string ChavePendenciasDaAgenda = "agenda-pendencias";
    /// <summary>Gestão nova (21/12/2026): login e cadastro de atendimento da mesma pessoa na mesma ficha.</summary>
    public const string ChavePessoas = "pessoas-acessos";
    /// <summary>Gestão nova (21/12/2026): alterações, documentos emitidos e guarda do prontuário num filtro só.</summary>
    public const string ChaveRegistros = "registros";

    // As telas da nova Gestão (21/12/2026), área Convênios e repasse. Ocultas: são abas dos setores da v2.
    /// <summary>Quanto cada profissional recebe por atendimento: a grade em reais ou percentual.</summary>
    public const string ChaveValoresDoRepasse = ChavesSuite.ValoresDoRepasse;
    /// <summary>O que cada convênio deve e já pagou, por mês de atendimento, com a diferença e a glosa.</summary>
    public const string ChaveConveniosAReceber = "convenios-a-receber";
    /// <summary>A tabela do particular e dos convênios numa grade só, com o prazo no cabeçalho.</summary>
    public const string ChavePrecosEPrazos = "precos-e-prazos";
    /// <summary>Os profissionais, as salas e as folgas e férias numa tela só.</summary>
    public const string ChaveProfissionais = "profissionais";

    public string Nome => "Direção";

    public IReadOnlyList<ItemMenuModulo> Itens { get; } =
    [
        // ===== DIREÇÃO (reorganizada em out/2026; menos abas em 21/12/2026) =====
        // Uma pergunta por entrada, na ordem do uso da direção, e no máximo três abas em cada
        // (Lucas, 21/12/2026: "tem muita sub-aba dentro de aba"):
        //   Mesa ............ como estamos e o que decidir hoje;
        //   Dinheiro ........ quanto entra, sai e sobra, e quanto custa receber (todas as abas
        //                     são do bit VerFinanceiro: o resultado, a projeção e o custo de taxas e impostos);
        //   Desempenho ...... quanto a clínica faz e se bate o que combinou (indicadores,
        //                     tendências e metas — as metas medem sessões e ocupação além de produção);
        //   Rentabilidade ... quanto cada atendimento rende (a produção pela tabela, a margem por
        //                     sessão e o convênio por inteiro);
        //   Auditoria do atendimento: como a equipe atende no WhatsApp (26/10), tela própria;
        //   Pacientes ....... de onde vêm, como trazê-los de volta e quanto isso custa;
        //   Tabela de preços  o que a clínica cobra (convênio e particular). As regras de repasse
        //                     moram no Repasse do mês (uma tela só, 21/12/2026);
        //   Conformidade .... o que a auditoria pergunta: quem mexeu, o que saiu, o que está guardado;
        //   Administração ... o que se mexe raramente: configurações, acessos e a importação.
        // Nenhuma tela some e nenhuma CHAVE muda: cada tela é aba do item que responde a pergunta
        // dela. Os compostos não têm `Requer`: aparecem quando a pessoa alcança ao menos uma aba,
        // e cada aba confere o bit dela (o "bit mais frouxo" de cada grupo é a própria união).
        new ItemMenuModulo
        {
            Chave = ChavePainel, Rotulo = "Mesa da direção", Glifo = "\uF246", Icone = "painel",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.VerIndicadores, Inicial = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveGrupoDinheiro, Rotulo = "Dinheiro", Glifo = "\uE825", Icone = "cofre",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("Resultado do mês", ChavesSuite.Resultado),
                new AbaMenu("Próximos 90 dias", ChaveProjecaoCaixa),
                new AbaMenu("Custo de receber", ChaveCusto)
            ]
        },
        new ItemMenuModulo
        {
            Chave = ChaveGrupoProducao, Rotulo = "Desempenho", Glifo = "\uE9D2", Icone = "grafico",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("Indicadores", ChaveIndicadores),
                new AbaMenu("Tendências", ChavesSuite.Tendencias),
                new AbaMenu("Metas", ChaveMetas)
            ]
        },
        new ItemMenuModulo
        {
            Chave = ChaveGrupoRentabilidade, Rotulo = "Rentabilidade", Glifo = "\uE9F3", Icone = "pizza",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("Produção pela tabela", ChaveProducaoAtendimento),
                new AbaMenu("Margem por sessão", ChaveMargem),
                new AbaMenu("Por convênio", ChaveRentabilidade)
            ]
        },
        // A produção pela tabela (dez/2026) é aba da Rentabilidade. O item existe para a aba achar a tela;
        // quem a mostra no menu é o pai. Valor em reais: VerFinanceiro, como a Produção do Financeiro.
        new ItemMenuModulo
        {
            Chave = ChaveProducaoAtendimento, Rotulo = "Produ\u00e7\u00e3o pela tabela", Glifo = "\uE9D2", Icone = "barras",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        // O Acompanhamento NÃO entra aqui: ele é aba do "Relacionamento" da Recepção, e dois
        // compostos com a mesma tela seriam dois caminhos para o mesmo lugar.
        new ItemMenuModulo
        {
            Chave = ChaveGrupoPacientes, Rotulo = "Pacientes e campanhas", Glifo = "\uE716", Icone = "equipe",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("De onde vêm", ChaveOrigens),
                new AbaMenu("Campanhas", ChaveCampanhas),
                new AbaMenu("Comissão de recuperação", ChaveComissaoRecuperacao)
            ]
        },
        new ItemMenuModulo
        {
            Chave = ChaveGrupoPrecos, Rotulo = "Tabela de preços", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("Convênios", ChavePrecos),
                new AbaMenu("Prazos", ChavePrazos),
                new AbaMenu("Particular", ChavesSuite.PrecosParticular)
            ]
        },
        // As perguntas de quem fiscaliza: quem MEXEU (auditoria), o que SAIU (documentos) e o
        // que está GUARDADO (guarda). Sem `Requer` (era VerAuditoria): quem tem SÓ
        // VerDocumentos passou a alcançar "Documentos emitidos" pelo menu também.
        new ItemMenuModulo
        {
            Chave = ChaveGrupoConformidade, Rotulo = "Conformidade", Glifo = "\uE72E", Icone = "escudo",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("Auditoria", ChaveAuditoria),
                new AbaMenu("Documentos emitidos", ChaveDocumentosEmitidos),
                new AbaMenu("Guarda do prontuário", ChaveGuarda)
            ]
        },
        // Configurações (GerenciarUsuarios), Acessos (GerenciarUsuarios) e Importar pacientes
        // (EditarPaciente — a direção pode delegar a migração sem entregar os acessos).
        new ItemMenuModulo
        {
            Chave = ChaveGrupoAdministracao, Rotulo = "Administração", Glifo = "\uE713", Icone = "engr",
            Grupo = GrupoSidebar.Direcao,
            Abas =
            [
                new AbaMenu("Configurações", ChaveConfiguracoes),
                new AbaMenu("Acessos", ChaveAcessos),
                new AbaMenu("Importar pacientes", ChaveImportacao)
            ]
        },
        // O resumo do faturamento é aba do composto "Faturamento de guias" (módulo do
        // faturamento); declarado aqui para continuar navegável onde ele não carrega.
        new ItemMenuModulo
        {
            Chave = ChaveFaturamento, Rotulo = "Resumo de faturamento", Glifo = "\uE8C7", Icone = "recibo",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFaturamento
        },

        // ===== Sub-telas =====
        new ItemMenuModulo
        {
            Chave = ChaveConfiguracoes, Rotulo = "Configurações da clínica", Glifo = "\uE713", Icone = "engr",
            Grupo = GrupoSidebar.Direcao, RequerAlgum = Permissao.GerenciarUsuarios | Permissao.ConfigurarFaturamento
        },
        new ItemMenuModulo
        {
            Chave = ChaveImportacao, Rotulo = "Importar pacientes", Glifo = "\uE8B5", Icone = "importar",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.EditarPaciente
        },
        // Continuam sendo itens navegáveis — o painel da direção leva a várias delas por
        // chave. Sem `Oculto`: quem as esconde é o item pai, e só onde ele existe.
        new ItemMenuModulo
        {
            Chave = ChaveIndicadores, Rotulo = "Relat\u00F3rios / BI", Glifo = "\uE9D2", Icone = "grafico",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerIndicadores
        },
        new ItemMenuModulo
        {
            Chave = ChavePrecos, Rotulo = "Tabela de pre\u00E7o por conv\u00EAnio", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        // O prazo de pagamento por operadora (#15): a seção que morava na tela de preços virou aba, e a
        // chave é oculta para a navegação achar a tela pelo endereço e pela busca.
        new ItemMenuModulo
        {
            Chave = ChavePrazos, Rotulo = "Prazo de pagamento por operadora", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        // A tela do shell, declarada também aqui e OCULTA: o composto acima a reivindica,
        // e declarar garante a aba mesmo num executável que não carregue a Recepção. No
        // Gerente Geral a dedupe por chave mantém uma só.
        new ItemMenuModulo
        {
            Chave = ChavesSuite.PrecosParticular, Rotulo = "Pre\u00E7os do particular", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        // Regras de repasse (nov/2026; até o D99 se chamava "Repasse médico"): OCULTA, sem aba em composto nenhum
        // desde 21/12/2026 — as regras moram no Repasse do mês (uma tela, uma porta), e a chave antiga abre a
        // MESMA tela. O Financeiro publica a mesma chave; no Gerente Geral a dedupe mantém uma.
        new ItemMenuModulo
        {
            Chave = ChavesSuite.RepasseMedico, Rotulo = "Regras de repasse", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveProjecaoCaixa, Rotulo = "Caixa dos pr\u00F3ximos 90 dias", Glifo = "\uE787", Icone = "cal",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveMargem, Rotulo = "Margem por sessão", Glifo = "\uE9D9", Icone = "grafico",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveSaudePacientes, Rotulo = "Saúde dos pacientes", Glifo = "\uE77B", Icone = "pessoas",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerIndicadores, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveMetas, Rotulo = "Metas", Glifo = "\uE7C1", Icone = "alvo",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerIndicadores
        },
        // A auditoria do atendimento: VerAuditoria, o bit da FISCALIZAÇÃO (só da direção nos perfis padrão). A
        // tela lê conversas de pacientes e julga a equipe — a mesma natureza da trilha de auditoria —, e os 31 bits
        // do inteiro já estão em uso (um bit próprio pediria trocar o tipo gravado). O CRM tem a segunda tranca:
        // só a gestão (administrador ou supervisor) lê /api/quality.
        // Linha própria na Direção desde 21/12/2026 (era a quinta aba do Desempenho).
        new ItemMenuModulo
        {
            Chave = ChaveAuditoriaAtendimento, Rotulo = "Auditoria do atendimento", Glifo = "\uE8BD", Icone = "balao",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.VerAuditoria
        },
        new ItemMenuModulo
        {
            Chave = ChaveRentabilidade, Rotulo = "Rentabilidade por conv\u00EAnio", Glifo = "\uE9F3", Icone = "pizza",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveCusto, Rotulo = "Custo de taxas e impostos", Glifo = "\uE9F9", Icone = "pizza",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveCampanhas, Rotulo = "Campanhas", Glifo = "\uE715", Icone = "mega",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.GerenciarCampanhas
        },
        new ItemMenuModulo
        {
            Chave = ChaveOrigens, Rotulo = "De onde v\u00EAm os pacientes", Glifo = "\uE8AF", Icone = "mega",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.GerenciarCampanhas
        },
        // Dinheiro: ver é VerFinanceiro (a régua do repasse dos profissionais); definir o
        // valor e validar exigem EditarFinanceiro, conferido na tela (as duas barreiras).
        new ItemMenuModulo
        {
            Chave = ChaveComissaoRecuperacao, Rotulo = "Comiss\u00E3o de recupera\u00E7\u00E3o", Glifo = "\uE8C7", Icone = "recibo",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveAuditoria, Rotulo = "Auditoria", Glifo = "\uE81C", Icone = "escudo",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerAuditoria
        },
        // ⚠️ O bit é o da SEÇÃO de documentos (parcela 59), não o da auditoria: quem lê a
        // trilha e quem lê os papéis emitidos são perguntas diferentes, e juntá-las seria
        // o bit sobrecarregado que a parcela 49 desfez. O composto "Conformidade" não tem
        // `Requer` (out/2026): quem tiver SÓ `VerDocumentos` vê o grupo com esta aba só.
        new ItemMenuModulo
        {
            Chave = ChaveDocumentosEmitidos, Rotulo = "Documentos emitidos",
            Glifo = "\uE8A5", Icone = "documento",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerDocumentos
        },
        new ItemMenuModulo
        {
            Chave = ChaveGuarda, Rotulo = "Guarda do prontu\u00E1rio", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.VerAuditoria
        },
        new ItemMenuModulo
        {
            Chave = ChaveAcessos, Rotulo = "Acessos", Glifo = "\uE72E", Icone = "escudo",
            Grupo = GrupoSidebar.Inteligencia, Requer = Permissao.GerenciarUsuarios
        },

        // ===== Gerente v2 (#15): telas novas, ocultas; a navegação v2 as reivindica como abas =====
        new ItemMenuModulo
        {
            Chave = ChaveCircuito, Rotulo = "Conferência do circuito", Glifo = "\uE8C7", Icone = "recibo",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.VerFaturamento, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveApuracao, Rotulo = "Apuração", Glifo = "\uE8C7", Icone = "recibo",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFaturamento, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChavePrevisaoConvenio, Rotulo = "Previsão por convênio e faixa", Glifo = "\uE787", Icone = "cal",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChavePrevisaoRecebimento, Rotulo = "Previsão de recebimento", Glifo = "\uE787", Icone = "cal",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveIndicadoresMetas, Rotulo = "Indicadores e metas", Glifo = "\uE9D2", Icone = "grafico",
            Grupo = GrupoSidebar.Direcao, Requer = Permissao.VerIndicadores, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChaveFolgasFerias, Rotulo = "Folgas e férias", Glifo = "\uE787", Icone = "cal",
            Grupo = GrupoSidebar.Financeiro, RequerAlgum = Permissao.GerenciarEquipe | Permissao.EditarAgenda, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChaveFornecedores, Rotulo = "Fornecedores", Glifo = "\uE8F1", Icone = "cheque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChaveDemonstrativos, Rotulo = "Demonstrativos", Glifo = "\uE9F9", Icone = "doc",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChaveRepasseDoMes, Rotulo = "Repasse", Glifo = "\uE716", Icone = "pessoas",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChavePendenciasDaAgenda, Rotulo = "Faltas e pendências", Glifo = "\uE787", Icone = "cal",
            Grupo = GrupoSidebar.Financeiro, RequerAlgum = Permissao.VerAgenda | Permissao.VerProntuario, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChavePessoas, Rotulo = "Pessoas e acessos", Glifo = "\uE716", Icone = "pessoas",
            Grupo = GrupoSidebar.Financeiro, RequerAlgum = Permissao.GerenciarUsuarios | Permissao.GerenciarEquipe, Oculto = true
        },

        new ItemMenuModulo
        {
            Chave = ChaveRegistros, Rotulo = "Registros", Glifo = "\uE8F1", Icone = "doc",
            Grupo = GrupoSidebar.Financeiro, RequerAlgum = Permissao.VerAuditoria | Permissao.VerDocumentos, Oculto = true,
            // É tela da direção (os documentos da clínica INTEIRA): a Recepção tem VerDocumentos e não a alcança pelo endereço.
            PerfilExclusivo = PerfilAcesso.Gerente
        },

        new ItemMenuModulo
        {
            Chave = ChaveValoresDoRepasse, Rotulo = "Valores do repasse", Glifo = "\uE8EF", Icone = "repasse",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveConveniosAReceber, Rotulo = "A receber dos convênios", Glifo = "\uE8C7", Icone = "recibo",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChavePrecosEPrazos, Rotulo = "Preços e prazos", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveProfissionais, Rotulo = "Profissionais", Glifo = "\uE716", Icone = "pessoas",
            Grupo = GrupoSidebar.Financeiro, RequerAlgum = Permissao.GerenciarEquipe | Permissao.EditarAgenda, Oculto = true
        },

        // AJUDA E SUPORTE — tela do shell, sem `Requer` de propósito (o padrão é
        // "sempre visível"): fechar o manual por permissão trancaria quem mais precisa.
        new ItemMenuModulo
        {
            Chave = ChaveAjuda, Rotulo = "Ajuda e suporte", Glifo = "\uE897", Icone = "ajuda",
            Grupo = GrupoSidebar.Gestao
        }
    ];

    public void Registrar(IServiceCollection servicos)
    {
        Clinica.Desktop.Blazor.HospedagemBlazor.AddHospedagemBlazor(servicos);
    }

    public object? CriarTela(string chave, IServiceProvider servicos) => chave switch
    {
        // A Mesa da direção (out/2026) substitui o painel WPF: Blazor, no navegador único da janela.
        ChavePainel => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.MesaDaDirecao), servicos),
        // Etapa 6 (out/2026): TODAS as telas do módulo saíram do WPF — Blazor, no navegador
        // único da janela (docs/gerente-blazor.md). "Preços do particular" também, desde a
        // frente "Blazor total": a mesma tela que a Recepção publica pela mesma chave.
        ChaveIndicadores => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.IndicadoresDaClinica), servicos),
        // Blazor desde out/2026 (docs/faturamento-blazor.md): é a aba "Resumo" do faturamento,
        // e as abas vizinhas também são Blazor — mesmo navegador, sem flash entre elas.
        ChaveFaturamento => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ResumoFaturamento), servicos),
        ChaveComissaoRecuperacao => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ComissaoRecuperacao), servicos),
        ChavePrecos => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PrecosDoConvenio), servicos),
        ChavePrazos => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PrazosPorConvenio), servicos),
        // Blazor desde out/2026 (a mesma tela que a Recepção publica pela mesma chave).
        ChavesSuite.PrecosParticular => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PrecosDoParticular), servicos),
        // As regras de repasse moram no Repasse do mês (21/12/2026): a chave antiga abre a MESMA tela.
        ChavesSuite.RepasseMedico => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes), servicos),
        ChaveCusto => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.CustoDeTaxasEImpostos), servicos),
        ChaveRentabilidade => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.RentabilidadePorConvenio), servicos),
        ChaveProducaoAtendimento => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ProducaoPorAtendimento), servicos),
        ChaveCampanhas => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.CampanhasDaClinica), servicos),
        ChaveAuditoria => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.TrilhaDeAuditoria), servicos),
        ChaveGuarda => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.GuardaDoProntuario), servicos),
        ChaveAcessos => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.AcessosDaClinica), servicos),
        ChaveConfiguracoes => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ConfiguracoesDaClinica), servicos),
        ChaveMetas => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.MetasDaClinica), servicos),
        ChaveAuditoriaAtendimento => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.AuditoriaDoAtendimento), servicos),
        ChavePrevisaoRecebimento => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PrevisaoPorMesEOrigem), servicos),
        ChaveIndicadoresMetas => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.IndicadoresEMetas), servicos),
        ChaveProjecaoCaixa => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ProjecaoEFluxo), servicos),
        ChaveMargem => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.MargemPorSessao), servicos),
        ChaveSaudePacientes => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.SaudeDosPacientes), servicos),
        ChaveDocumentosEmitidos => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.DocumentosEmitidos), servicos),
        ChaveOrigens => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.OrigensDosPacientes), servicos),
        ChaveImportacao => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ImportacaoDePacientes), servicos),
        // Tela do shell, ESTÁTICA: conteúdo literal, sem ViewModel — não há o que resolver.
        ChaveAjuda => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.AjudaESuporte), servicos),
        ChaveCircuito => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.CircuitoDaMesa), servicos),
        ChaveApuracao => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.AtendimentosEApuracao), servicos),
        ChavePrevisaoConvenio => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PrevisaoPorConvenioEFaixa), servicos),
        ChaveFornecedores => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.Fornecedores), servicos),
        ChaveDemonstrativos => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.Demonstrativos), servicos),
        ChaveRepasseDoMes => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes), servicos),
        ChavePendenciasDaAgenda => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.FaltasEPendencias), servicos),
        ChavePessoas => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PessoasEAcessos), servicos),
        ChaveRegistros => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.Registros), servicos),
        ChaveValoresDoRepasse => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ValoresDoRepasse), servicos),
        ChaveConveniosAReceber => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ConveniosAReceber), servicos),
        ChavePrecosEPrazos => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.PrecosEPrazos), servicos),
        ChaveProfissionais => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.ProfissionaisDaClinica), servicos),
        ChaveFolgasFerias => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.FolgasEFerias), servicos),
        _ => null
    };
}
