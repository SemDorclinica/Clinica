using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Desktop.Shell.Modulos;

/// <summary>
/// A navegação do Gerente v2 (dez/2026, #15, rev. 6 do Design e decisões do Lucas de 17/12 às 11:48
/// e 11:51): os MESMOS itens e telas de hoje. A Recepção e a área clínica (Paciente e Atendimento)
/// ficam como estão. A Direção, a Gestão do Gerente e o Financeiro viram UM grupo só, GESTÃO
/// (rótulo que já existe), com a Visão geral primeiro; a Inteligência sai. A Agenda, o Início,
/// Profissionais e salas e a Minha agenda moram nele, no setor "Agenda e recepção" (tabela 3.1.1 do
/// mapa do Design), cada chave uma vez só. Não cria tela, ícone, token nem estilo: só decide em
/// que grupo cada tela mora e qual item a compõe como aba. Fica atrás de uma chave por clínica (e
/// por usuário) que, desde 21/12/2026, é LIGADA por padrão (<see cref="ChaveDoGerenteV2"/>): só quem a
/// desliga de propósito volta ao menu de antes, e aí o <see cref="ShellViewModel"/> nem chama <see cref="Aplicar"/>.
/// </summary>
public static class NavegacaoGerenteV2
{
    /// <summary>Chave de configuração da clínica (a regra mora em <see cref="ChaveDoGerenteV2"/>, igual na gestão web).</summary>
    public const string ChaveDaClinica = ChaveDoGerenteV2.ChaveDaClinica;

    /// <summary>A pergunta de quem abre o app: a chave vale para esta pessoa?</summary>
    public static bool ValeParaUsuario(string? valor, string? login) => ChaveDoGerenteV2.ValeParaUsuario(valor, login);

    /// <summary>Lê a chave da clínica numa ida só, antes de a moldura nascer (o shell é síncrono).</summary>
    public static async Task<bool> LigadaAsync(IServiceProvider servicos, string? login, CancellationToken ct = default)
    {
        try
        {
            using var escopo = servicos.CreateScope();
            var repo = escopo.ServiceProvider.GetRequiredService<IClinicaRepositorio>();
            return ValeParaUsuario(await repo.ObterConfiguracaoAsync(ChaveDaClinica, ct), login);
        }
        catch (Exception ex)
        {
            // Sem leitura, fica o padrão (a v2, desde 21/12/2026): os dois menus abrem as mesmas telas, e a
            // chave nunca tranca a clínica fora.
            Clinica.Application.Diagnostico.Registrar("Shell — chave do Gerente v2", ex);
            return ValeParaUsuario(null, login);
        }
    }

    /// <summary>Um item da barra: a chave dele, o grupo e as telas (por chave) que ele compõe.</summary>
    public sealed record Def(string Chave, string Rotulo, GrupoSidebar Grupo, string Icone, params (string Rotulo, string Chave)[] Abas);

    /// <summary>
    /// O mapa (rev. 6 do Lucas, 17/12 19:39; simplificado em 21/12/2026): oito setores, no máximo três abas em
    /// cada (vinte à vista: a Visão geral é uma página só), para a barra caber em UMA linha a 1366 e a 1024. A ordem é a do dia do gerente: ver, agenda, as contas
    /// (o que entra e o que sai), convênios, equipe e repasse, estoque, resultado, administração. Cada chave aparece UMA
    /// vez (regra 1 do CLAUDE.md) e toda tela antiga continua abrindo pela busca e pelo endereço.
    /// <para>
    /// 21/12/2026 (Lucas: "Guias não é baseamento para nada"): o setor Guias saiu inteiro — o faturamento TISS
    /// mora no app Faturamento (<see cref="ForaDaV2"/>) —, a aba Pendências (guias a pedir) saiu da Visão geral,
    /// os Relatórios de guias saíram de Convênios, e "Regras de repasse" e "Repasse do mês" viraram UMA aba,
    /// "Repasse do mês"; os valores que a regra guardava são a aba "Valores do repasse" (a chave <c>repasse-medico</c> abre
    /// nela). O circuito, a apuração, os demonstrativos e a previsão por convênio são a aba "A receber" de Convênios.
    /// </para>
    /// <para>
    /// 21/12/2026, à tarde (Lucas: "Entradas e saidas poderia se tornar uma só chamada: Contas a Pagar/Receber"):
    /// Entradas e Saídas viraram UM setor, com três abas: Hoje, Contas e Conferir. "Contas" é a tela inteira, que mostra
    /// o que se paga e o que se recebe juntos, com o filtro "Mostrar"; os recortes A receber e A pagar da mesma tela são
    /// Atalhos do setor. Saíram "Quem me deve", "Custo de receber", "Caixa do dia" e "Fechamento de caixa": a chave de
    /// cada uma abre Contas (<see cref="Substituidas"/>). Das "Taxas e impostos" ficou o cadastro das maquininhas, que
    /// desde 22/12/2026 é uma seção das Configurações (sem ele a Recepção não recebe no cartão). Plano de contas e Fornecedores, que são
    /// cadastro, também são Atalhos.
    /// </para>
    /// </summary>
    public static readonly IReadOnlyList<Def> Mapa =
    [
        // 21/12/2026 (nova Gestão): uma página só, sem abas à vista (a régua de uma aba não se desenha).
        new("v2-visao-geral", "Visão geral", GrupoSidebar.Gestao, "painel",
            ("Visão geral", ChaveDaMesa)),
        // 21/12/2026 (nova Gestão, área Operação): o dia e a grade são do balcão e ficam na Recepção. Aqui, a leitura da
        // direção: quanto a agenda enche (por tipo dentro da mesma tela), quem trabalha na semana (com folgas e férias)
        // e o que ficou para trás (faltas, confirmações e sessões sem evolução).
        new("v2-agenda", "Agenda", GrupoSidebar.Gestao, "cal",
            ("Ocupação", "ocupacao-agenda"), ("Equipe na semana", "agenda-semana-equipe"),
            ("Faltas e pendências", "agenda-pendencias")),
        new("v2-contas", "Contas a pagar/receber", GrupoSidebar.Gestao, "caixa",
            ("Hoje", "contas-hoje"), ("Contas", "contas"), ("Conferir", "contas-conferir")),
        new("v2-convenios", "Convênios", GrupoSidebar.Gestao, "cartao",
            ("A receber", "convenios-a-receber"), ("Preços e prazos", "precos-e-prazos")),
        new("v2-equipe-repasse", "Equipe e repasse", GrupoSidebar.Gestao, "equipe",
            ("Repasse do mês", "repasse-do-mes"), ("Valores do repasse", "valores-do-repasse"), ("Profissionais", "profissionais")),
        // 21/12/2026 (Lucas: "no máximo 3 em estoque e compras"): Abaixo do mínimo e Validades viraram chips da aba
        // Estoque, e o Inventário um chip da aba Movimentos. As chaves estoque-minimo, estoque-validades e
        // estoque-inventario seguem ocultas, abrindo a mesma tela já no chip certo.
        new("v2-estoque", "Estoque e compras", GrupoSidebar.Gestao, "estoque",
            ("Estoque", "estoque-saldos"), ("Movimentos", "estoque-movimentos"), ("Compras", "estoque-compras")),
        new("v2-resultados", "Resultados", GrupoSidebar.Gestao, "grafico",
            ("Resultado do mês", "resultado"), ("Previsão de recebimento", "previsao-recebimento"),
            ("Indicadores e metas", "indicadores-metas")),
        // 21/12/2026: a pessoa, o login e o acesso num lugar só; as regras TISS e os códigos TUSS dentro das Configurações;
        // o histórico de alterações, os documentos emitidos e a guarda do prontuário num registro só.
        new("v2-administracao", "Administração", GrupoSidebar.Gestao, "engr",
            ("Pessoas e acessos", "pessoas-acessos"), ("Configurações", "configuracoes"), ("Registros", "registros")),
    ];

    /// <summary>
    /// As telas de um setor que não são aba dele (homologação do PR 108, D23: Materiais dos atendimentos e
    /// Custo por sessão só abriam pelo endereço, e a Importação de pacientes, que "segue pela busca", a busca não
    /// achava). Na gestão web a busca as acha com o setor no caminho, e elas abrem com o setor aceso e nenhuma aba
    /// ativa; o rótulo é o da própria tela. Quem lê isto é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// Desde 21/12/2026 as chaves antigas do estoque que viraram chips (Abaixo do mínimo, Validades, Inventário)
    /// também são atalhos: a busca pelo nome de antes as acha, e a pauta da Mesa abre nelas com o setor aceso.
    /// </summary>
    public static readonly IReadOnlyList<(string Setor, string Chave)> Atalhos =
    [
        ("v2-contas", "plano-contas"), ("v2-contas", "fornecedores"),
        // Os recortes de Contas (o filtro "Mostrar" já posto): os links "a receber" e "a pagar" abrem com o setor aceso.
        ("v2-contas", "contas-receber"), ("v2-contas", "contas-pagar"),
        ("v2-estoque", "estoque-materiais"), ("v2-estoque", "estoque-custo"),
        ("v2-estoque", "estoque-minimo"), ("v2-estoque", "estoque-validades"), ("v2-estoque", "estoque-inventario"),
        ("v2-administracao", "importar-pacientes"),
        // 21/12/2026 (nova Gestão): consulta de vez em quando, sem aba própria.
        ("v2-agenda", "auditoria-atendimento"), ("v2-equipe-repasse", "equipe"), ("v2-resultados", "indicadores")
    ];

    /// <summary>
    /// As quatro colunas do menu Gestão (21/12/2026, nova Gestão): a área, o setor e a linha curta que diz o que há
    /// dentro. Não é uma segunda lista: cada setor é um dos do <see cref="Mapa"/>, cada um numa coluna só, e a barra
    /// segue com os mesmos itens (o teste do mapa confere). A ordem das colunas é a da primeira aparição.
    /// Quem lê isto também é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlyList<(string Coluna, string Setor, string Descricao)> Colunas =
    [
        ("Direção", "v2-visao-geral", "Quanto entra e o que precisa de você hoje"),
        ("Direção", "v2-resultados", "Resultado do mês, previsão, indicadores e metas"),
        ("Dinheiro", "v2-contas", "O que pagar, o que receber e o que conferir"),
        ("Convênios e repasse", "v2-convenios", "O que cada convênio deve, preços e prazos"),
        ("Convênios e repasse", "v2-equipe-repasse", "Fechar o repasse do mês, valores e profissionais"),
        ("Operação", "v2-agenda", "Ocupação, a equipe na semana, faltas e pendências"),
        ("Operação", "v2-estoque", "O que falta, o que vence e o que comprar"),
        ("Operação", "v2-administracao", "Pessoas e acessos, configurações e registros"),
    ];

    /// <summary>A coluna e a descrição do setor no menu Gestão; nulo para quem não é setor da v2.</summary>
    public static (string Coluna, string Descricao)? ColunaDe(string setor)
    {
        foreach (var c in Colunas) if (c.Setor == setor) return (c.Coluna, c.Descricao);
        return null;
    }

    /// <summary>
    /// Uma ação do Ctrl K ("Fazer"): abre a tela da chave já no formulário. <paramref name="Requer"/> é a barreira do
    /// BOTÃO daquela tela (basta um dos bits); a tela e o serviço conferem de novo. <paramref name="Palavras"/> são
    /// separadas por vírgula. A tela recebe o pedido pelo <c>PedidoDeAcao</c>.
    /// </summary>
    public sealed record Acao(string Id, string Rotulo, string Tela, Clinica.Domain.Entities.Permissao Requer, string Palavras);

    /// <summary>
    /// As ações da busca "Ir para ou fazer" (Ctrl K, 21/12/2026). Uma linha por ação, com a tela que a resolve.
    /// Quem lê isto também é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlyList<Acao> Acoes =
    [
        new("nova-conta", "Nova conta a pagar ou receber", "contas", Permissao.EditarFinanceiro, "lançar, despesa, receita, boleto, pagamento, conta"),
        new("receber-compra", "Receber compra", "estoque-compras", Permissao.EditarFinanceiro, "compra, nota, fornecedor, entrada, insumo, estoque"),
        new("lancar-movimento", "Lançar movimento do estoque", "estoque-movimentos", Permissao.EditarFinanceiro, "saída, perda, entrada, baixa, insumo"),
        new("contar-estoque", "Contar estoque", "estoque-movimentos", Permissao.EditarFinanceiro, "inventário, contagem, acerto"),
        new("nova-pessoa", "Nova pessoa", "pessoas-acessos", Permissao.GerenciarUsuarios | Permissao.GerenciarEquipe, "usuário, login, funcionário, profissional, cadastrar, acesso, senha"),
        new("lancar-folga", "Lançar folga ou férias", "agenda-semana-equipe", Permissao.EditarAgenda | Permissao.GerenciarEquipe, "ausência, afastamento, férias, folga, atestado"),
        new("nova-maquininha", "Cadastrar maquininha", "configuracoes", Permissao.EditarFinanceiro, "maquininha, taxa do cartão, crédito, débito, bandeira, adquirente"),
        new("importar-pacientes", "Importar pacientes", "importar-pacientes", Permissao.EditarPaciente, "planilha, csv, importação"),
    ];

    /// <summary>
    /// O setor "Contas a pagar/receber" (21/12/2026: Entradas e Saídas num só). A chave é a mesma que o contador
    /// do setor usa (<c>ContadoresDosSetoresService.SetorContas</c>; o teste do mapa confere).
    /// </summary>
    public const string ChaveDasContas = "v2-contas";

    /// <summary>A chave do composto Relacionamento da Recepção (<c>ModuloRecepcao.ChaveGrupoRelacionamento</c>).</summary>
    public const string ChaveDoRelacionamento = "relacionamento";

    /// <summary>
    /// As telas de quem trata o paciente saem da Gestão e entram no Relacionamento (rev. 6). Só aparecem para quem alcança a tela (cada aba segue com a permissão da própria chave).
    /// </summary>
    public static readonly IReadOnlyList<(string Rotulo, string Chave)> AbasDoRelacionamento =
    [
        ("Campanhas", "campanhas"), ("De onde vêm", "origens-pacientes"), ("Comissão de recuperação", "comissao-recuperacao")
    ];

    /// <summary>
    /// Os itens de hoje que a v2 deixa de mostrar como linha (a tela continua navegável por chave):
    /// são os compostos antigos, que a v2 refaz, e as telas que eram segunda porta de outra.
    /// </summary>
    private static readonly HashSet<string> Escondidos = new(StringComparer.Ordinal)
    {
        "direcao-dinheiro", "direcao-producao", "direcao-pacientes", "precos", "marketing",
        // Os compostos antigos do Financeiro, do Faturamento e da Direção: cada tela deles é aba de um setor v2.
        "financeiro-caixa", "financeiro-contas", "direcao-administracao", "estoque",
        // O Caixa sai do menu e segue abrindo pela chave: a Central de documentos pergunta se ele existe neste app
        // (CaixaNesteAplicativo) para o recibo levar a ele. O Plano de contas é Atalho do setor (cadastro, mexe-se
        // raramente). Quem me deve, Custo de receber, Caixa do dia, Fechamento de caixa e Taxas e impostos saíram
        // de vez: ver Substituidas.
        "caixa", "plano-contas",
        // Os pais antigos da agenda: a v2 mostra as telas deles como abas do setor Agenda. O Início da recepção
        // volta à Recepção e o Meu dia ao Atendimento (rev. 6): não são mais da Gestão.
        "agenda", "equipe", "consultorio-agenda",
        // A Importação de pacientes é de uma vez só: segue pela busca (um dos Atalhos da Administração).
        "importar-pacientes",
        // 21/12/2026 (nova Gestão): Atalhos dos setores Agenda e Resultados.
        "auditoria-atendimento", "indicadores"
    };

    /// <summary>
    /// As telas que saíram da Gestão (homologação de 21/12/2026, Lucas: "não precisa de Quem me deve, custo de
    /// receber, caixa do dia também não precisa"; "o fechamento de caixa ... pedi para retirar"; e as Taxas e
    /// impostos, cujo cadastro de maquininhas foi para as Configurações). Diferente de <see cref="ForaDaV2"/>, o endereço
    /// antigo (o favorito, o link da Visão geral) não morre: abre o destino, a tela que ficou com o assunto (Quem me deve
    /// abre a aba Contas de Contas a pagar/receber). Nem linha, nem aba, nem busca com o nome de antes. Os serviços seguem: o app
    /// Financeiro mostra estas telas como sempre, e a Mesa e os contadores leem os mesmos números.
    /// Quem lê isto também é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Substituidas = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "inadimplencia", "contas" }, { "custo-transacao", "contas" }, { "caixa-do-dia", "contas" },
        { "fechamento-caixa", "contas" }, { "taxas", "configuracoes" },
        // 21/12/2026 (nova Gestão, área Operação): telas que viraram parte de outra. O app que as declara (Recepção,
        // Consultório, Faturamento) segue com elas.
        { "ocupacao-especialidade", "ocupacao-agenda" }, { "agenda-sem-evolucao", "agenda-pendencias" },
        { "folgas-ferias", "agenda-semana-equipe" },
        { "acessos", "pessoas-acessos" }, { "faturamento-parametros", "configuracoes" },
        { "auditoria", "registros" }, { "documentos-emitidos", "registros" }, { "guarda-prontuario", "registros" },
        // Área Dinheiro: sem extrato do banco (Lucas, 21/12/2026), o cartão se confirma em Conferir.
        { "recebiveis", "contas-conferir" }, { "extrato-banco", "contas-conferir" },
        // Área Direção: um resultado só, uma previsão só, um lugar para indicador e meta.
        { "producao-atendimento", "resultado" }, { "rentabilidade-convenio", "resultado" },
        { "projecao-caixa", "previsao-recebimento" }, { "fluxo-caixa", "previsao-recebimento" },
        { "tendencias", "indicadores-metas" }, { "metas", "indicadores-metas" },
        { "saude-pacientes", "indicadores-metas" }, { "margem-por-sessao", "indicadores-metas" },
        // Área Convênios e repasse.
        { "gestao-previsao-convenio", "convenios-a-receber" }, { "gestao-circuito", "convenios-a-receber" },
        { "demonstrativos-convenio", "convenios-a-receber" }, { "gestao-apuracao", "convenios-a-receber" },
        { "precos-convenio", "precos-e-prazos" }, { "prazos-convenio", "precos-e-prazos" },
        { "repasse-medico", "valores-do-repasse" },
        // Os compostos antigos em que TODA aba saiu: sem isto o item ficava vazio (nem tela, nem aba) e o endereço dele
        // dizia que a tela não era do perfil do próprio Gerente.
        { "conformidade", "registros" }, { "direcao-rentabilidade", "resultado" }, { "financeiro-recebimentos", "contas-conferir" }
    };

    /// <summary>A chave que abre no lugar de uma tela que saiu (<see cref="Substituidas"/> e
    /// <see cref="TelasRetiradas"/>); a própria chave, se não saiu.</summary>
    public static string Destino(string chave) => Substituidas.TryGetValue(chave, out var nova)
        || TelasRetiradas.Destinos.TryGetValue(chave, out nova) ? nova : chave;

    /// <summary>
    /// As telas que a v2 NÃO carrega: nem linha, nem aba, nem busca, nem endereço. Diferente de
    /// <see cref="Escondidos"/> (sem linha, mas abre pela chave). A direção decidiu (dez/2026) que na Gestão
    /// "nada se baseia por guia", e em 21/12/2026: "Guias não é baseamento para nada". Saem a "producao" (conta
    /// GUIAS baixadas: o número de produção da Gestão é a "Produção pela tabela") e o faturamento TISS inteiro,
    /// que é do app Faturamento (o composto "Faturamento de guias", o Resumo e cada tela dele). No app
    /// Faturamento tudo segue como está, e as Regras TISS continuam na Administração (configuração).
    /// Quem lê isto também é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> ForaDaV2 = new HashSet<string>(StringComparer.Ordinal)
    {
        ChavesSuite.Producao, ChavesSuite.FaturamentoTiss, "faturamento-resumo",
        "faturamento-pendencias", "faturamento-guias", "faturamento-faturados", "faturamento-glosas",
        "faturamento-nc", "faturamento-tiss", "faturamento-relatorios"
    };

    /// <summary>
    /// Na GESTÃO WEB as áreas são por módulo, e a Recepção volta a mostrar a Agenda dela (Lucas, 18/12/2026:
    /// "Volte a agenda para o grupo recepção também"): o gerente acha o dia do balcão onde a recepção o acha.
    /// No app não há área Recepção (os grupos são temáticos) e a Agenda da recepção cairia em GESTÃO, ao lado
    /// do setor Agenda — duas linhas "Agenda" no mesmo grupo —, então lá ela segue em <see cref="Escondidos"/>.
    /// Desde 21/12/2026 o Dia e a Grade saíram do setor Agenda; no app, a Agenda da recepção aparece no grupo PACIENTE
    /// só com essas duas (<see cref="AgendaDoDiaNoApp"/>), senão ninguém acharia o dia do balcão no Gerente.
    /// Quem lê isto é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> NaRecepcaoDaWeb = new HashSet<string>(StringComparer.Ordinal)
    {
        "agenda"
    };

    /// <summary>As abas da Agenda da recepção no app Gerente: o dia e a grade, que não moram mais no setor Agenda.</summary>
    public static readonly IReadOnlyList<(string Rotulo, string Chave)> AgendaDoDiaNoApp =
        [("Dia", "fila"), ("Grade", ChavesSuite.AgendaRecepcao)];

    /// <summary>
    /// Rótulos que a v2 troca (o item e a tela são os de sempre). "Marcar" sozinho não dizia o quê
    /// (Lucas, 18/12/2026: "está faltando marcar atendimento"): no v2 o item diz "Marcar atendimento",
    /// como a aba da agenda do Consultório. O app Recepção segue com "Marcar" na barra dele.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Rotulos = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "atendimento", "Marcar atendimento" }
    };

    /// <summary>
    /// O Particular e os recebimentos do balcão são do paciente (tabela 3.1.1): saem do FINANCEIRO
    /// de hoje e voltam ao grupo PACIENTE, para o grupo fundido não ter dois nomes.
    /// </summary>
    private static readonly HashSet<string> DoPaciente = new(StringComparer.Ordinal)
    {
        "pagamentos-recepcao", "particular", "pacotes", "precos-particular"
    };

    /// <summary>Devolve os itens reorganizados. Quem não está no mapa nem em <see cref="Escondidos"/> fica como estava.</summary>
    public static IReadOnlyList<ItemMenuModulo> Aplicar(IReadOnlyList<ItemMenuModulo> itens)
    {
        var porChave = itens.GroupBy(i => i.Chave).ToDictionary(g => g.Key, g => g.First());
        var resultado = new List<ItemMenuModulo>();
        var definidas = Mapa.Select(d => d.Chave).ToHashSet(StringComparer.Ordinal);

        foreach (var item in itens)
        {
            if (definidas.Contains(item.Chave)) continue; // refeito abaixo, com as abas e o grupo da v2
            if (ForaDaV2.Contains(item.Chave)) continue;   // nem pela chave: a v2 não tem esta tela
            if (Substituidas.ContainsKey(item.Chave)) continue; // saiu: a chave abre o destino (ShellViewModel.IrPara)
            if (item.Chave == "agenda")
            {
                resultado.Add(Copiar(item, "Agenda do dia", GrupoSidebar.Paciente, item.Icone,
                    [.. AgendaDoDiaNoApp.Where(a => porChave.ContainsKey(a.Chave)).Select(a => new AbaMenu(a.Rotulo, a.Chave))], oculto: false));
                continue;
            }
            var oculto = item.Oculto || Escondidos.Contains(item.Chave);
            if (Rotulos.TryGetValue(item.Chave, out var rotulo))
            {
                resultado.Add(Copiar(item, rotulo, item.Grupo, item.Icone, item.Abas, oculto));
                continue;
            }
            // O que era Direção (a Mesa, a produção, a conformidade…) mora no grupo único.
            if (item.Grupo == GrupoSidebar.Direcao)
                resultado.Add(Copiar(item, item.Rotulo, GrupoSidebar.Gestao, item.Icone, item.Abas, oculto));
            // O que sobrou no FINANCEIRO de hoje: o Particular volta a Paciente; o resto vai ao grupo único.
            else if (item.Grupo == GrupoSidebar.Financeiro)
                resultado.Add(Copiar(item, item.Rotulo, DoPaciente.Contains(item.Chave) ? GrupoSidebar.Paciente : GrupoSidebar.Gestao,
                    item.Icone, item.Abas, oculto));
            // "Meus números" é da própria pessoa que atende, não do Gerente: sai da Inteligência (que a v2 não tem) e fica no ATENDIMENTO.
            else if (item.Chave == ChavesSuite.ConsultorioMeusNumeros)
                resultado.Add(Copiar(item, item.Rotulo, GrupoSidebar.Atendimento, item.Icone, item.Abas, oculto));
            else if (oculto != item.Oculto) resultado.Add(Copiar(item, item.Rotulo, item.Grupo, item.Icone, item.Abas, oculto: true));
            else resultado.Add(item);
        }

        foreach (var def in Mapa)
        {
            porChave.TryGetValue(def.Chave, out var base_);
            // Tela sem item de origem = módulo não carregado ou permissão que a pessoa não tem.
            if (base_ is null && def.Abas.Length == 0) continue;
            // Sem item de origem (o composto é novo), herda do primeiro item das abas, para a
            // permissão do composto ser a mesma de quem alcança as telas dele.
            resultado.Add(new ItemMenuModulo
            {
                Chave = def.Chave,
                Rotulo = def.Rotulo,
                Glifo = base_?.Glifo ?? "",
                Icone = def.Icone,
                Grupo = def.Grupo,
                Requer = base_?.Requer ?? Clinica.Domain.Entities.Permissao.Nenhuma,
                RequerAlgum = base_?.RequerAlgum ?? PermissaoDasAbas(def, porChave),
                PerfilExclusivo = base_?.PerfilExclusivo,
                // O primeiro setor (Visão geral) abre o grupo.
                Inicial = def.Chave == Mapa[0].Chave,
                Abas = [.. def.Abas.Select(a => new AbaMenu(a.Rotulo, a.Chave))],
                // Uma tela só (Equipe, Documentos) segue como tela, não como régua de uma aba.
                Oculto = false
            });
        }
        // O Relacionamento da Recepção ganha as telas de campanha que saíram da Gestão.
        var rel = resultado.FindIndex(i => i.Chave == ChaveDoRelacionamento);
        if (rel >= 0)
        {
            var r = resultado[rel];
            var extras = AbasDoRelacionamento.Where(a => porChave.ContainsKey(a.Chave) && r.Abas.All(x => x.Chave != a.Chave))
                .Select(a => new AbaMenu(a.Rotulo, a.Chave));
            resultado[rel] = Copiar(r, r.Rotulo, r.Grupo, r.Icone, [.. r.Abas, .. extras], r.Oculto);
        }
        // Nenhuma aba leva a uma tela que a v2 não carrega (o faturamento TISS, a produção por guia) nem a uma que saiu.
        for (var k = 0; k < resultado.Count; k++)
        {
            var it = resultado[k];
            if (it.Abas.Any(Saiu))
                resultado[k] = Copiar(it, it.Rotulo, it.Grupo, it.Icone, [.. it.Abas.Where(a => !Saiu(a))], it.Oculto);
        }
        // A Visão geral abre o grupo: primeira da lista, e o shell mantém a ordem dentro do grupo.
        var mesa = resultado.FindIndex(i => i.Chave == Mapa[0].Chave);
        if (mesa > 0) { var m = resultado[mesa]; resultado.RemoveAt(mesa); resultado.Insert(0, m); }
        return resultado;
    }

    /// <summary>
    /// O composto novo aparece para quem alcança QUALQUER uma das telas dele (cada aba segue com a
    /// permissão da própria chave). Se alguma aba não exige nada, o composto também não.
    /// </summary>
    private static Clinica.Domain.Entities.Permissao PermissaoDasAbas(Def def, Dictionary<string, ItemMenuModulo> porChave)
    {
        var ou = Clinica.Domain.Entities.Permissao.Nenhuma;
        foreach (var (_, chave) in def.Abas)
        {
            if (!porChave.TryGetValue(chave, out var i)) continue;
            var bits = i.Requer | i.RequerAlgum;
            if (bits == Clinica.Domain.Entities.Permissao.Nenhuma) return Clinica.Domain.Entities.Permissao.Nenhuma;
            ou |= bits;
        }
        return ou;
    }

    private static bool Saiu(AbaMenu a) => ForaDaV2.Contains(a.Chave) || Substituidas.ContainsKey(a.Chave);

    /// <summary>A abertura do Gerente: a Visão geral, primeira do grupo único.</summary>
    public const string ChaveDaMesa = ChavesSuite.PainelDirecao;

    private static ItemMenuModulo Copiar(ItemMenuModulo i, string rotulo, GrupoSidebar grupo, string? icone,
        IReadOnlyList<AbaMenu> abas, bool oculto) => new()
    {
        Chave = i.Chave, Rotulo = rotulo, Grupo = grupo, Glifo = i.Glifo, Icone = icone, Requer = i.Requer,
        RequerAlgum = i.RequerAlgum, PerfilExclusivo = i.PerfilExclusivo, Inicial = i.Inicial, Oculto = oculto,
        Abas = abas, PreservarAoNavegar = i.PreservarAoNavegar, Principal = i.Principal, ModuloNome = i.ModuloNome
    };
}
