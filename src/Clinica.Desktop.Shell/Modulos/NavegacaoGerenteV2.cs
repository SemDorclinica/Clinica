using Clinica.Application.Abstracoes;
using Clinica.Application.Servicos;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Desktop.Shell.Modulos;

/// <summary>
/// A navegação do Gerente v2 (dez/2026, #15, rev. 5 do Design e decisões do Lucas de 17/12 às 11:48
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
    /// O mapa da rev. 5, só com o que já existe. As telas novas do Design (apuração, circuito,
    /// recebimento do convênio, prazo) entram aqui quando forem construídas.
    /// </summary>
    public static readonly IReadOnlyList<Def> Mapa =
    [
        // A MESA DA DIREÇÃO é o primeiro item do grupo (ver Aplicar); aqui, o resto do que era Direção.
        // AGENDA E RECEPÇÃO: as telas de hoje da Agenda (Dia, Visão geral, Por tipo, Grade, Semana da
        // equipe), o Início, Profissionais e salas e a Minha agenda do Consultório (Meu dia, Sem
        // evolução). Mesmas telas e rótulos; a "Semana" da Minha agenda é a mesma chave da "Semana
        // da equipe" e aparece uma vez só.
        new("v2-agenda-recepcao", "Agenda e recepção", GrupoSidebar.Gestao, "cal",
            ("Início", "painel-recepcao"), ("Dia", "fila"), ("Visão geral", "ocupacao-agenda"),
            ("Por tipo de atendimento", "ocupacao-especialidade"), ("Grade", "agenda-recepcao"),
            ("Semana da equipe", "consultorio-semana"), ("Profissionais e salas", "equipe"),
            ("Meu dia", "consultorio-meu-dia"), ("Sem evolução", "consultorio-registros-pendentes")),
        new("v2-desempenho", "Desempenho", GrupoSidebar.Gestao, "grafico",
            ("Indicadores", "indicadores"), ("Metas", "metas"), ("Produção", "producao"), ("Tendências", "tendencias"),
            ("Auditoria do atendimento", "auditoria-atendimento"), ("Meus números", "consultorio-meus-numeros")),
        new("conformidade", "Conformidade", GrupoSidebar.Gestao, "escudo",
            ("Auditoria", "auditoria"), ("Documentos emitidos", "documentos-emitidos"), ("Guarda do prontuário", "guarda-prontuario")),
        new("direcao-administracao", "Administração", GrupoSidebar.Gestao, "engr",
            ("Configurações", "configuracoes"), ("Acessos", "acessos"), ("Importar pacientes", "importar-pacientes")),
        // RELACIONAMENTO
        new("relacionamento", "Relacionamento", GrupoSidebar.Relacionamento, "balao",
            ("Confirmações", "agenda-confirmacoes"), ("Fila 360", "retorno-pacientes"), ("Pedidos da enfermagem", "pedidos-enfermagem")),
        new("v2-campanhas", "Campanhas e origem", GrupoSidebar.Relacionamento, "mega",
            ("Campanhas", "campanhas"), ("De onde vêm", "origens-pacientes"), ("Comissão de recuperação", "comissao-recuperacao")),
        // GESTÃO · finanças (o do Gerente e o do Financeiro numa porta só, com o foco em previsão e provisão)
        new("v2-resultado", "Resultado e projeção", GrupoSidebar.Gestao, "grafico",
            ("Resultado do mês", "resultado"), ("Próximos 90 dias", "projecao-caixa"), ("Fluxo de caixa", "fluxo-caixa"),
            ("Margem por sessão", "margem-por-sessao"), ("Rentabilidade por convênio", "rentabilidade-convenio"),
            ("Custo de receber e taxas", "custo-transacao")),
        new("v2-convenios", "Convênios", GrupoSidebar.Gestao, "etiqueta",
            ("Tabela de preço por convênio", "precos-convenio")),
        new("financeiro-caixa", "Caixa", GrupoSidebar.Gestao, "caixa",
            ("Caixa do dia", "caixa"), ("Fechamento de caixa", "fechamento-caixa")),
        new("financeiro-contas", "Contas", GrupoSidebar.Gestao, "cheque",
            ("A pagar e a receber", "contas"), ("Quem me deve", "inadimplencia"), ("Plano de contas", "plano-contas")),
        new("financeiro-recebimentos", "Recebimentos e conciliação", GrupoSidebar.Gestao, "cartao",
            ("Recebíveis de cartão", "recebiveis"), ("Conciliação", "conciliacao"), ("Extrato do banco", "extrato-banco")),
        new(ChavesSuite.FaturamentoTiss, "Guias e TISS", GrupoSidebar.Gestao, "recibo",
            ("Resumo", "faturamento-resumo"), ("Pendências e baixas", "faturamento-pendencias"), ("Consultar guias", "faturamento-guias"),
            ("Faturados", "faturamento-faturados"), ("Glosas e recursos", "faturamento-glosas"), ("Não conformidades", "faturamento-nc"),
            ("Lotes e XML TISS", "faturamento-tiss"), ("Relatórios de guias", "faturamento-relatorios"),
            ("Regras e catálogos TISS", "faturamento-parametros")),
        new("v2-repasse", "Repasse", GrupoSidebar.Gestao, "repasse",
            ("Repasses", "repasses"), ("Regras de repasse", "repasse-medico")),
    ];

    /// <summary>
    /// Os itens de hoje que a v2 deixa de mostrar como linha (a tela continua navegável por chave):
    /// são os compostos antigos, que a v2 refaz, e as telas que eram segunda porta de outra.
    /// </summary>
    private static readonly HashSet<string> Escondidos = new(StringComparer.Ordinal)
    {
        "direcao-dinheiro", "direcao-producao", "direcao-pacientes", "precos", "marketing", "taxas",
        // Os pais antigos do setor "Agenda e recepção": a v2 mostra as telas deles como abas dele.
        "agenda", "painel-recepcao", "equipe", "consultorio-agenda"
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
            var oculto = item.Oculto || Escondidos.Contains(item.Chave);
            // O que era Direção (a Mesa, a produção, a conformidade…) mora no grupo único.
            if (item.Grupo == GrupoSidebar.Direcao)
                resultado.Add(Copiar(item, item.Rotulo, GrupoSidebar.Gestao, item.Icone, item.Abas, oculto));
            // O que sobrou no FINANCEIRO de hoje: o Particular volta a Paciente; o resto vai ao grupo único.
            else if (item.Grupo == GrupoSidebar.Financeiro)
                resultado.Add(Copiar(item, item.Rotulo, DoPaciente.Contains(item.Chave) ? GrupoSidebar.Paciente : GrupoSidebar.Gestao,
                    item.Icone, item.Abas, oculto));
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
                Abas = [.. def.Abas.Select(a => new AbaMenu(a.Rotulo, a.Chave))],
                // Uma tela só (Equipe, Documentos) segue como tela, não como régua de uma aba.
                Oculto = false
            });
        }
        // A Mesa da direção abre o grupo: primeiro da lista, e o shell mantém a ordem dentro do grupo.
        var mesa = resultado.FindIndex(i => i.Chave == ChaveDaMesa);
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
