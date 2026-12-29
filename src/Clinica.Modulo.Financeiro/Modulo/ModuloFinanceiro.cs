using Clinica.Desktop.Shell.Modulos;
using Clinica.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Financeiro.Modulo;

/// <summary>
/// Módulo Financeiro: Caixa (entradas e saídas), Contas a pagar e a receber (o que vence),
/// Fluxo de caixa (a série dos meses e para onde o dinheiro vai), Fechamento de caixa (a
/// conferência da gaveta), Recebíveis de cartão (o que a maquininha ainda deve
/// depositar), Conciliação (guias efetivadas que ainda não viraram receita),
/// Produção (volume do faturamento), Pacotes (o que a clínica vende), Estoque (insumos),
/// Repasse do mês (o que cada profissional tem a receber, pelo atendimento), Taxas e impostos, e o Plano de contas.
///
/// A ordem é a do dia de trabalho: primeiro o dinheiro que entra e sai (Caixa), depois o
/// que ainda VAI entrar ou sair e quando (Contas), a tendência ao longo dos meses (Fluxo),
/// a conferência da gaveta no fim do expediente (Fechamento), o que já foi efetivado no
/// convênio e não entrou (Conciliação), o volume (Produção), o que foi vendido (Pacotes),
/// o que se gasta (Estoque), o que se paga (Repasse do mês), o que descontam de cada recebimento
/// (Taxas) e, por último, o cadastro que classifica tudo — que se mexe raramente.
/// </summary>
public sealed class ModuloFinanceiro : IModuloApp
{
    public const string ChaveCaixa = ChavesSuite.Caixa;
    // O "Caixa do dia" do Gerente v2 (D47): o mesmo Caixa, aberto em Hoje. Saiu das abas em 21/12/2026; na v2 a chave abre Contas (NavegacaoGerenteV2.Substituidas).
    public const string ChaveCaixaDoDia = "caixa-do-dia";
    public const string ChaveContas = ChavesSuite.Contas;
    public const string ChaveInadimplencia = ChavesSuite.Inadimplencia;
    public const string ChaveFluxo = "fluxo-caixa";

    public const string ChaveResultado = ChavesSuite.Resultado;
    public const string ChaveFechamento = ChavesSuite.FechamentoCaixa;
    public const string ChaveRecebiveis = ChavesSuite.Recebiveis;

    // Conciliação BANCÁRIA (parcela 63): casa o que o sistema diz que entrou com o que o
    // BANCO diz que entrou. A Conciliação por GUIA (chave "conciliacao") saiu em dez/2026:
    // o dinheiro da gestão vem do atendimento × tabela, não da guia baixada.
    public const string ChaveExtrato = "extrato-banco";
    public const string ChaveProducao = ChavesSuite.Producao;
    // A MESMA chave que a Recepção publica (parcela 60) — vem de ChavesSuite porque
    // atravessa módulo, e a dedupe do shell funde as duas linhas no Gerente.
    public const string ChavePacotes = ChavesSuite.Pacotes;
    public const string ChaveEstoque = "estoque";
    // As abas do setor "Estoque e compras" e do "Entradas" / "Saídas" do Gerente v2 (#15): a mesma tela, um recorte por chave.
    public const string ChaveEstoqueMinimo = "estoque-minimo";
    public const string ChaveEstoqueValidades = "estoque-validades";
    public const string ChaveEstoqueMateriais = "estoque-materiais";
    public const string ChaveEstoqueCusto = "estoque-custo";
    public const string ChaveEstoqueSaldos = "estoque-saldos";
    public const string ChaveEstoqueMovimentos = "estoque-movimentos";
    public const string ChaveEstoqueInventario = "estoque-inventario";
    public const string ChaveEstoqueCompras = "estoque-compras";
    public const string ChaveContasAReceber = "contas-receber";
    public const string ChaveContasAPagar = "contas-pagar";
    // Contas a pagar/receber da Gestão (dez/2026): Hoje, Contas (a ChaveContas, a mesma tela do Financeiro) e Conferir.
    public const string ChaveContasHoje = "contas-hoje";
    public const string ChaveContasConferir = "contas-conferir";
    /// <summary>O repasse do mês pelo atendimento — a MESMA chave que o Gerente publica (ChavesSuite).</summary>
    public const string ChaveRepasseDoMes = ChavesSuite.RepasseDoMes;
    /// <summary>A tabela de repasse (nov/2026) — a MESMA chave que o Gerente publica (ChavesSuite).</summary>
    public const string ChaveRepasseMedico = ChavesSuite.RepasseMedico;
    /// <summary>A grade de valores do repasse (21/12/2026) — a MESMA chave que o Gerente publica (ChavesSuite).</summary>
    public const string ChaveValoresDoRepasse = ChavesSuite.ValoresDoRepasse;
    public const string ChaveTaxas = "taxas";
    public const string ChavePlanoContas = "plano-contas";

    // ===== Itens COMPOSTOS (parcela 55) =====
    // Chave própria, e não a de uma das abas: o item pai e a sub-tela são dois destinos
    // de navegação diferentes, e reaproveitar a chave faria `NavegacaoSuite.Ir(Caixa)`
    // ficar ambíguo entre "abra o grupo" e "abra a tela do caixa".
    public const string ChaveGrupoCaixa = "financeiro-caixa";
    public const string ChaveGrupoContas = "financeiro-contas";
    public const string ChaveGrupoRecebimentos = "financeiro-recebimentos";

    /// <summary>
    /// Ajuda e suporte — tela do SHELL; os QUATRO módulos publicam a MESMA chave
    /// (<see cref="ChavesSuite.Ajuda"/>), e a dedupe do shell funde no Gerente.
    /// </summary>
    public const string ChaveAjuda = ChavesSuite.Ajuda;

    public string Nome => "Financeiro";

    // Todas exigem VerFinanceiro (parcela 5): dinheiro não aparece para quem só
    // trabalha o balcão, a menos que a direção conceda a permissão.
    // Tudo aqui \u00E9 da se\u00e7\u00e3o FINANCEIRO da proposta: \u00E9 o mesmo assunto \u2014 o dinheiro da
    // cl\u00EDnica \u2014, visto de sete \u00E2ngulos.
    public IReadOnlyList<ItemMenuModulo> Itens { get; } =
    [
        // ===== Os três grupos de dinheiro =====
        // Antes eram nove itens soltos. O critério da junção é a PERGUNTA: "quanto entrou
        // e saiu" (Caixa), "o que vence" (Contas) e "o que a operadora/adquirente ainda
        // deve" (Recebimentos). Quem trabalha o financeiro faz uma das três por vez.
        new ItemMenuModulo
        {
            Chave = ChaveGrupoCaixa, Rotulo = "Caixa", Glifo = "\uE8AE", Icone = "cofre",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro,
            Abas =
            [
                new AbaMenu("Caixa", ChaveCaixa),
                new AbaMenu("Fechamento", ChaveFechamento),
                new AbaMenu("Fluxo", ChaveFluxo)
            ]
        },
        new ItemMenuModulo
        {
            Chave = ChaveGrupoContas, Rotulo = "Contas", Glifo = "\uE8F1", Icone = "lista",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro,
            Abas =
            [
                // "Quem me deve" vem logo depois de "A pagar/receber" pela razão que já
                // estava escrita aqui: são a mesma dívida vista de dois lados — uma
                // responde "o que vence", a outra "quem deve".
                new AbaMenu("A pagar/receber", ChaveContas),
                new AbaMenu("Quem me deve", ChaveInadimplencia),
                new AbaMenu("Plano de contas", ChavePlanoContas)
            ]
        },
        new ItemMenuModulo
        {
            Chave = ChaveGrupoRecebimentos, Rotulo = "Recebimentos", Glifo = "\uE896", Icone = "cartao",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro,
            Abas =
            [
                new AbaMenu("Receb\u00EDveis de cart\u00E3o", ChaveRecebiveis),
                new AbaMenu("Extrato do banco", ChaveExtrato),
                new AbaMenu("Taxas e impostos", ChaveTaxas)
            ]
        },

        // ===== Telas de assunto próprio =====
        new ItemMenuModulo
        {
            Chave = ChavePacotes, Rotulo = "Pacotes", Glifo = "\uE719", Icone = "caixa",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VenderPacote
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoque, Rotulo = "Estoque", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        // Recortes da mesma tela para as abas do Gerente v2 (#15): ocultos, para a busca e o endereço os acharem.
        new ItemMenuModulo
        {
            Chave = ChaveCaixaDoDia, Rotulo = "Caixa do dia", Glifo = "\uE8C7", Icone = "cofre",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueSaldos, Rotulo = "Saldos do estoque", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueMinimo, Rotulo = "Abaixo do mínimo", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueValidades, Rotulo = "Validades", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueMateriais, Rotulo = "Materiais dos atendimentos", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueCusto, Rotulo = "Custo por sessão", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueMovimentos, Rotulo = "Movimentos do estoque", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueInventario, Rotulo = "Inventário do estoque", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveEstoqueCompras, Rotulo = "Compras do estoque", Glifo = "\uE7B8", Icone = "estoque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveContasAReceber, Rotulo = "Contas a receber", Glifo = "\uE7B8", Icone = "lista",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveContasAPagar, Rotulo = "Contas a pagar", Glifo = "\uE7B8", Icone = "lista",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveContasHoje, Rotulo = "Dinheiro de hoje", Glifo = "\uE7B8", Icone = "calendario",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            Chave = ChaveContasConferir, Rotulo = "Conferir cartão e fechar o mês", Glifo = "\uE7B8", Icone = "cadeado",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        new ItemMenuModulo
        {
            // 18/12/2026: o Repasse do mês (sessões × regra, pelo ATENDIMENTO) substitui a tela "Repasses"
            // por guia recebida, que saiu inteira — "nada se baseia por guia" (direção). Desde 21/12/2026 a mesma
            // tela tem os valores por profissional e o mês: o item diz "Repasse", como o título dela.
            Chave = ChaveRepasseDoMes, Rotulo = "Repasse", Glifo = "\uE72D", Icone = "repasse",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        // Regras de repasse (nov/2026): sem linha própria no menu. Desde 21/12/2026 as regras moram no
        // Repasse do mês (uma tela, uma porta) e a chave antiga abre a MESMA tela, com o nome dela (D217). `Oculto` não bloqueia a
        // rota: o NavegarAsync de quem ainda a chama continua abrindo.
        new ItemMenuModulo
        {
            Chave = ChaveRepasseMedico, Rotulo = "Repasse", Glifo = "\uE8EF", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },
        // Valores do repasse (21/12/2026): a grade saiu da tela Repasse e virou tela própria. Aqui ela não ocupa
        // linha no menu: abre pelo botão "Mais" do Repasse.
        new ItemMenuModulo
        {
            Chave = ChaveValoresDoRepasse, Rotulo = "Valores do repasse", Glifo = "\uE8EF", Icone = "repasse",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro, Oculto = true
        },

        // ===== Sub-telas =====
        // Elas continuam sendo ITENS, e é isso que faz `NavegacaoSuite.Ir("caixa")`,
        // `Ir("fechamento-caixa")` e as outras continuarem funcionando — o shell acha o
        // item pai que as contém e abre a aba certa. Apagá-las daqui devolveria o botão
        // que não faz nada da 4ª rodada da parcela 37.
        //
        // Não levam `Oculto`: quem as esconde é o PAI, e só onde o pai existe. "Resultado
        // do mês" e "Produção" são abas de "Relatórios / BI", que a DIREÇÃO publica — no
        // `Clinica.Financeiro.exe` esse pai não existe, e as duas voltam a ser itens de
        // menu sozinhas, que é como o financeiro sempre as usou.
        new ItemMenuModulo
        {
            Chave = ChaveCaixa, Rotulo = "Caixa", Glifo = "\uE8C7", Icone = "cofre",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveFechamento, Rotulo = "Fechamento de caixa", Glifo = "\uE8AE", Icone = "cheque",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveFluxo, Rotulo = "Fluxo de caixa", Glifo = "\uEB05", Icone = "grafico",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveContas, Rotulo = "Contas a pagar/receber", Glifo = "\uE8F1", Icone = "lista",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveInadimplencia, Rotulo = "Quem me deve", Glifo = "\uE8D1", Icone = "pessoa",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChavePlanoContas, Rotulo = "Plano de contas", Glifo = "\uE8FD", Icone = "lista",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveRecebiveis, Rotulo = "Receb\u00EDveis de cart\u00E3o", Glifo = "\uE896", Icone = "cartao",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveExtrato, Rotulo = "Extrato do banco", Glifo = "\uE8C7", Icone = "recibo",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveTaxas, Rotulo = "Taxas e impostos", Glifo = "\uE9F9", Icone = "etiqueta",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveResultado, Rotulo = "Resultado do m\u00EAs", Glifo = "\uE9D9", Icone = "grafico",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        new ItemMenuModulo
        {
            Chave = ChaveProducao, Rotulo = "Produ\u00e7\u00e3o", Glifo = "\uE9D2", Icone = "barras",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },
        // Tendência dos atendimentos (out/2026): no Financeiro abre pela RECEITA. No Gerente
        // ela é aba de "Relatórios / BI", que a esconde do menu (quem esconde é o pai).
        new ItemMenuModulo
        {
            Chave = ChavesSuite.Tendencias, Rotulo = "Tend\u00EAncias", Glifo = "\uE9D2", Icone = "grafico",
            Grupo = GrupoSidebar.Financeiro, Requer = Permissao.VerFinanceiro
        },

        // AJUDA E SUPORTE \u2014 tela do shell, sem `Requer` de prop\u00f3sito (o padr\u00e3o \u00e9
        // "sempre vis\u00edvel"): fechar o manual por permiss\u00e3o trancaria quem mais precisa.
        new ItemMenuModulo
        {
            Chave = ChaveAjuda, Rotulo = "Ajuda e suporte", Glifo = "\uE897", Icone = "ajuda",
            Grupo = GrupoSidebar.Gestao
        }
    ];

    public void Registrar(IServiceCollection servicos)
    {
        // O Financeiro é BLAZOR desde out/2026 (docs/telas-blazor.md): as telas não têm
        // ViewModel registrado — cada uma abre escopo por operação. Aqui só o motor do
        // BlazorWebView, o que a tela pede ao WPF e os serviços de tela (diálogos, avisos).
        Clinica.Desktop.Blazor.HospedagemBlazor.AddHospedagemBlazor(servicos);
    }

    public object? CriarTela(string chave, IServiceProvider servicos) => chave switch
    {
        // ===== Telas em Blazor (out/2026, docs/telas-blazor.md) =====
        // HTML/CSS sobre os MESMOS serviços; o WPF só hospeda. As telas WPF antigas foram
        // removidas — o Financeiro é só Blazor.
        ChaveCaixa => Blazor(typeof(Clinica.Ui.Blazor.Telas.Caixa), servicos),
        ChaveCaixaDoDia => Blazor(typeof(Clinica.Ui.Blazor.Telas.CaixaDoDia), servicos),
        ChaveContas => Blazor(typeof(Clinica.Ui.Blazor.Telas.Contas), servicos),
        ChaveInadimplencia => Blazor(typeof(Clinica.Ui.Blazor.Telas.QuemMeDeve), servicos),
        // Gerente v2 (#108): o Fluxo de caixa abre dentro da Projeção, já no mês a mês.
        ChaveFluxo => Blazor(typeof(Clinica.Ui.Blazor.Telas.FluxoNaProjecao), servicos),
        ChaveResultado => Blazor(typeof(Clinica.Ui.Blazor.Telas.ResultadoDoMes), servicos),
        ChaveFechamento => Blazor(typeof(Clinica.Ui.Blazor.Telas.FechamentoDeCaixa), servicos),
        ChaveRecebiveis => Blazor(typeof(Clinica.Ui.Blazor.Telas.Recebiveis), servicos),
        ChaveExtrato => Blazor(typeof(Clinica.Ui.Blazor.Telas.ExtratoDoBanco), servicos),
        ChaveProducao => Blazor(typeof(Clinica.Ui.Blazor.Telas.Producao), servicos),
        ChavesSuite.Tendencias => Blazor(typeof(Clinica.Ui.Blazor.Telas.TendenciasDeAtendimento), servicos),
        // A tela SUBIU para o shell (parcela 60), como a sala de infusão na 48: quem
        // vende as dez sessões ao paciente é a RECEPÇÃO, no balcão, e a única porta estava
        // no app do Financeiro. Os dois módulos publicam a MESMA chave — a dedupe do
        // ShellViewModel faz o Gerente, que carrega os dois, mostrar uma linha só.
        // Blazor desde out/2026 (a mesma tela que a Recepção publica pela mesma chave).
        ChavePacotes => Blazor(typeof(Clinica.Ui.Blazor.Telas.PacotesDaClinica), servicos),
        ChaveEstoque => Blazor(typeof(Clinica.Ui.Blazor.Telas.Estoque), servicos),
        ChaveEstoqueSaldos => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueSaldos), servicos),
        ChaveEstoqueMinimo => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueAbaixoDoMinimo), servicos),
        ChaveEstoqueValidades => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueValidades), servicos),
        ChaveEstoqueMateriais => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueMateriais), servicos),
        ChaveEstoqueMovimentos => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueMovimentos), servicos),
        ChaveEstoqueInventario => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueInventario), servicos),
        ChaveEstoqueCompras => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueCompras), servicos),
        ChaveEstoqueCusto => Blazor(typeof(Clinica.Ui.Blazor.Telas.EstoqueCustoPorSessao), servicos),
        ChaveContasAReceber => Blazor(typeof(Clinica.Ui.Blazor.Telas.ContasAReceber), servicos),
        ChaveContasAPagar => Blazor(typeof(Clinica.Ui.Blazor.Telas.ContasAPagar), servicos),
        ChaveContasHoje => Blazor(typeof(Clinica.Ui.Blazor.Telas.ContasHoje), servicos),
        ChaveContasConferir => Blazor(typeof(Clinica.Ui.Blazor.Telas.ContasConferir), servicos),
        ChaveRepasseDoMes => Blazor(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes), servicos),
        ChaveValoresDoRepasse => Blazor(typeof(Clinica.Ui.Blazor.Telas.ValoresDoRepasse), servicos),
        // As regras de repasse moram no Repasse do mês (21/12/2026): a chave antiga abre a MESMA tela.
        ChaveRepasseMedico => Blazor(typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes), servicos),
        ChaveTaxas => Blazor(typeof(Clinica.Ui.Blazor.Telas.TaxasEImpostos), servicos),
        ChavePlanoContas => Blazor(typeof(Clinica.Ui.Blazor.Telas.PlanoDeContas), servicos),
        // Tela do shell, ESTÁTICA: conteúdo literal, sem ViewModel — não há o que resolver.
        ChaveAjuda => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(typeof(Clinica.Ui.Blazor.Telas.AjudaESuporte), servicos),
        _ => null
    };

    private static Clinica.Desktop.Blazor.TelaBlazor Blazor(Type tela, IServiceProvider servicos)
        => Clinica.Desktop.Blazor.HospedagemBlazor.Tela(tela, servicos);
}
