using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Desktop.Shell.Modulos;

/// <summary>
/// A navegação do Gerente v2 (dez/2026, #15, rev. 6 do Design e decisões do Lucas de 17/12 às 11:48
/// e 11:51): os MESMOS itens e telas de hoje. A Recepção e a área clínica (Paciente e Atendimento)
/// ficam como estão. A Direção, a Gestão do Gerente e o Financeiro viram UM grupo só, GESTÃO
/// (rótulo que já existe), com a Mesa da direção primeiro; a Inteligência sai. A Agenda, o Início,
/// Profissionais e salas e a Minha agenda moram nele, no setor "Agenda e recepção" (tabela 3.1.1 do
/// mapa do Design), cada chave uma vez só. Não cria tela, ícone, token nem estilo: só decide em
/// que grupo cada tela mora e qual item a compõe como aba. Fica atrás de uma chave por clínica (e
/// por usuário), desligada por padrão: sem ela o <see cref="ShellViewModel"/> nem chama <see cref="Aplicar"/>.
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
            // Sem leitura, fica a navegação de sempre: a chave nunca tranca a clínica fora.
            Clinica.Application.Diagnostico.Registrar("Shell — chave do Gerente v2", ex);
            return false;
        }
    }

    /// <summary>Um item da barra: a chave dele, o grupo e as telas (por chave) que ele compõe.</summary>
    public sealed record Def(string Chave, string Rotulo, GrupoSidebar Grupo, string Icone, params (string Rotulo, string Chave)[] Abas);

    /// <summary>
    /// O mapa da rev. 6 (Lucas, 17/12 19:39): dez setores, no máximo seis abas em cada, para a barra caber
    /// em UMA linha a 1366 e a 1024. A ordem é a do dia do gerente: ver, agenda, o que entra, o que sai,
    /// guias, convênios, equipe e repasse, estoque, resultado, administração. Cada chave aparece UMA vez
    /// (regra 1 do CLAUDE.md) e toda tela antiga continua abrindo pela busca e pelo endereço. Só entra o
    /// que já tem tela: as abas novas da etapa B (Fornecedores, Folgas e férias) entram quando existirem.
    /// </summary>
    public static readonly IReadOnlyList<Def> Mapa =
    [
        new("v2-visao-geral", "Visão geral", GrupoSidebar.Gestao, "painel",
            ("Mesa", ChaveDaMesa), ("Pendências", "gestao-pendencias"), ("Conferência do circuito", "gestao-circuito"),
            ("Indicadores", "indicadores"), ("Saúde dos pacientes", "saude-pacientes"), ("Auditoria do atendimento", "auditoria-atendimento")),
        new("v2-agenda", "Agenda", GrupoSidebar.Gestao, "cal",
            ("Dia", "fila"), ("Grade", "agenda-recepcao"), ("Semana da equipe", "agenda-semana-equipe"),
            ("Ocupação", "ocupacao-agenda"), ("Ocupação por tipo", "ocupacao-especialidade"),
            ("Sem evolução", "agenda-sem-evolucao")),
        new("v2-entradas", "Entradas", GrupoSidebar.Gestao, "caixa",
            ("A receber", "contas-receber"), ("Quem me deve", "inadimplencia"), ("Cartão", "recebiveis"),
            ("Custo de receber", "custo-transacao"), ("Caixa do dia", "caixa-do-dia"), ("Fechamento de caixa", "fechamento-caixa")),
        new("v2-saidas", "Saídas", GrupoSidebar.Gestao, "cheque",
            ("A pagar", "contas-pagar"), ("Plano de contas", "plano-contas"), ("Extrato do banco", "extrato-banco"),
            ("Fornecedores", "fornecedores"), ("Taxas e impostos", "taxas")),
        new("v2-guias", "Guias", GrupoSidebar.Gestao, "doc",
            ("Consultar guias", "faturamento-guias"), ("Pendências e baixas", "faturamento-pendencias"),
            ("Lotes e XML TISS", "faturamento-tiss"), ("Glosas e recursos", "faturamento-glosas"),
            ("Não conformidades", "faturamento-nc"), ("Faturados", "faturamento-faturados")),
        new("v2-convenios", "Convênios", GrupoSidebar.Gestao, "cartao",
            ("Previsão e recebimento", "gestao-previsao-convenio"), ("Demonstrativos", "demonstrativos-convenio"),
            ("Tabela de preço", "precos-convenio"), ("Prazos", "prazos-convenio"),
            ("Rentabilidade", "rentabilidade-convenio"), ("Relatórios de guias", "faturamento-relatorios")),
        new("v2-equipe-repasse", "Equipe e repasse", GrupoSidebar.Gestao, "equipe",
            ("Profissionais e salas", "equipe"), ("Apuração", "gestao-apuracao"), ("Repasse do mês", "repasse-do-mes"),
            ("Regras de repasse", "repasse-medico"), ("Folgas e férias", "folgas-ferias")),
        new("v2-estoque", "Estoque e compras", GrupoSidebar.Gestao, "estoque",
            ("Saldos", "estoque-saldos"), ("Abaixo do mínimo", "estoque-minimo"), ("Validades", "estoque-validades"),
            ("Movimentos", "estoque-movimentos"), ("Inventário", "estoque-inventario"), ("Compras", "estoque-compras")),
        new("v2-resultados", "Resultados e projeções", GrupoSidebar.Gestao, "grafico",
            ("Resultado do mês", "resultado"), ("Produção pela tabela", "producao-atendimento"), ("Tendências", "tendencias"),
            ("Margem por sessão", "margem-por-sessao"), ("Metas", "metas"), ("Projeção 90 dias", "projecao-caixa")),
        new("v2-administracao", "Administração", GrupoSidebar.Gestao, "engr",
            ("Configurações", "configuracoes"), ("Acessos", "acessos"), ("Regras TISS", "faturamento-parametros"),
            ("Documentos emitidos", "documentos-emitidos"), ("Histórico de alterações", "auditoria"),
            ("Guarda do prontuário", "guarda-prontuario")),
    ];

    /// <summary>
    /// As telas de um setor que não cabem nas seis abas (homologação do PR 108, D23: Materiais dos atendimentos e
    /// Custo por sessão só abriam pelo endereço, e a Importação de pacientes, que "segue pela busca", a busca não
    /// achava). Na gestão web a busca as acha com o setor no caminho, e elas abrem com o setor aceso e nenhuma aba
    /// ativa; o rótulo é o da própria tela. Quem lê isto é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlyList<(string Setor, string Chave)> Atalhos =
    [
        ("v2-estoque", "estoque-materiais"), ("v2-estoque", "estoque-custo"), ("v2-administracao", "importar-pacientes")
    ];

    /// <summary>A chave do composto Relacionamento da Recepção (<c>ModuloRecepcao.ChaveGrupoRelacionamento</c>).</summary>
    public const string ChaveDoRelacionamento = "relacionamento";

    /// <summary>
    /// As telas de quem trata o paciente saem da Gestão e entram no Relacionamento, onde a Fila 360 já mora
    /// (rev. 6). Só aparecem para quem alcança a tela (cada aba segue com a permissão da própria chave).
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
        "direcao-dinheiro", "direcao-producao", "direcao-pacientes", "precos", "marketing", "taxas",
        // Os compostos antigos do Financeiro, do Faturamento e da Direção: cada tela deles é aba de um setor v2.
        "financeiro-caixa", "financeiro-contas", "financeiro-recebimentos", "conformidade", "direcao-administracao",
        ChavesSuite.FaturamentoTiss, "estoque", "faturamento-resumo",
        // As telas inteiras de antes, cujos recortes viraram abas (A receber e A pagar, os recortes do Estoque):
        // a chave segue abrindo a tela, só não ganha linha própria.
        "contas", "fluxo-caixa",
        // O Caixa abre pela aba "Caixa do dia" (D47), no Hoje; o Mês é um clique dentro dela.
        "caixa",
        // Os pais antigos da agenda: a v2 mostra as telas deles como abas do setor Agenda. O Início da recepção
        // volta à Recepção e o Meu dia ao Atendimento (rev. 6): não são mais da Gestão.
        "agenda", "equipe", "consultorio-agenda",
        // Etapa B (item 4): a aba Demonstrativos entrou em Convênios, que já tinha seis; as Regras TISS (configuração)
        // foram para a Administração no lugar da Importação de pacientes, que é de uma vez só e segue pela busca
        // (um dos Atalhos da Administração).
        "importar-pacientes"
    };

    /// <summary>
    /// As telas que a v2 NÃO carrega: nem linha, nem aba, nem busca, nem endereço. Diferente de
    /// <see cref="Escondidos"/> (sem linha, mas abre pela chave). A "producao" conta GUIAS baixadas, e a
    /// direção decidiu (dez/2026) que na Gestão "nada se baseia por guia": o número de produção é a
    /// "Produção pela tabela" (atendimento × tabela). No app Faturamento ela segue como está.
    /// Quem lê isto também é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> ForaDaV2 = new HashSet<string>(StringComparer.Ordinal)
    {
        ChavesSuite.Producao
    };

    /// <summary>
    /// Na GESTÃO WEB as áreas são por módulo, e a Recepção volta a mostrar a Agenda dela (Lucas, 18/12/2026:
    /// "Volte a agenda para o grupo recepção também"): o gerente acha o dia do balcão onde a recepção o acha.
    /// No app não há área Recepção (os grupos são temáticos) e a Agenda da recepção cairia em GESTÃO, ao lado
    /// do setor Agenda — duas linhas "Agenda" no mesmo grupo —, então lá ela segue em <see cref="Escondidos"/>.
    /// Quem lê isto é o <c>tools/gerar-catalogo-gestao-web.py</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> NaRecepcaoDaWeb = new HashSet<string>(StringComparer.Ordinal)
    {
        "agenda"
    };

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
                // O primeiro setor (Visão geral, com a Mesa de primeira aba) abre o grupo.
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
        // A Visão geral (a Mesa da direção é a primeira aba) abre o grupo: primeira da lista, e o shell mantém a ordem dentro do grupo.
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

    /// <summary>A abertura do Gerente: a Mesa da direção, primeira do grupo único.</summary>
    public const string ChaveDaMesa = ChavesSuite.PainelDirecao;

    private static ItemMenuModulo Copiar(ItemMenuModulo i, string rotulo, GrupoSidebar grupo, string? icone,
        IReadOnlyList<AbaMenu> abas, bool oculto) => new()
    {
        Chave = i.Chave, Rotulo = rotulo, Grupo = grupo, Glifo = i.Glifo, Icone = icone, Requer = i.Requer,
        RequerAlgum = i.RequerAlgum, PerfilExclusivo = i.PerfilExclusivo, Inicial = i.Inicial, Oculto = oculto,
        Abas = abas, PreservarAoNavegar = i.PreservarAoNavegar, Principal = i.Principal, ModuloNome = i.ModuloNome
    };
}
