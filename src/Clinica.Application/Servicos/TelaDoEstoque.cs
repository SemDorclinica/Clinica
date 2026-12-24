using System.Globalization;
using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela de ESTOQUE afirma (out/2026, migração do EstoqueViewModel do WPF para
/// Blazor). Cada decisão que o ViewModel tomava por conta própria — a frase do resumo, a
/// situação do lote, a sugestão de compra, o saldo depois de cada movimento, o custo
/// "parcial", quando o inventário pede lote e validade — mora aqui, pura e com teste:
/// projeto de tela não é alcançado pelo `dotnet test`, e regra que o teste não alcança
/// apodrece sem ninguém notar.
///
/// Número e dinheiro saem em pt-BR FIXO: a mesma tela roda no Windows da clínica e na
/// prévia em Linux, onde a cultura do processo é a invariante.
/// </summary>
public static class TelaDoEstoque
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"12,5" — quantidade com até três casas, sem zero à direita.</summary>
    public static string Quantidade(decimal q) => q.ToString("0.###", PtBr);

    /// <summary>"12,5 un".</summary>
    public static string QuantidadeComUnidade(decimal q, string unidade) => $"{Quantidade(q)} {unidade}";

    public static string Dinheiro(decimal valor) => valor.ToString("C", PtBr);

    // ==================== Lista de itens ====================

    /// <summary>Código · grupo · uso · local — o que identifica o item além do nome.</summary>
    public static string Cadastro(SaldoItemEstoque s)
        => string.Join(" · ", new[] { s.CodigoInterno, RotulosEnum.De(s.Grupo), RotulosEnum.De(s.Uso), s.LocalArmazenamento }
            .Where(x => !string.IsNullOrWhiteSpace(x)));

    /// <summary>Mínimo zero é "sem mínimo": "—", nunca "0 un" (que pareceria alerta configurado).</summary>
    public static string Minimo(SaldoItemEstoque s)
        => s.EstoqueMinimo > 0 ? QuantidadeComUnidade(s.EstoqueMinimo, s.Unidade) : "—";

    /// <summary>Custo médio sem entrada com custo é "—": o item não tem preço conhecido, não preço zero.</summary>
    public static string CustoMedio(SaldoItemEstoque s) => s.CustoMedio is { } c ? Dinheiro(c) : "—";

    /// <summary>
    /// A busca casa o nome, códigos, fabricante, apresentação, local, grupo e uso. Cada palavra digitada tem de ser o
    /// COMEÇO de uma palavra do cadastro, e todas valem juntas (<see cref="Busca.CasaPalavras"/>; homologação
    /// 21/12/2026: "armário 2" trazia os itens do Armário 1, porque o "2" casava dentro de "0,25" e de "AG2530").
    /// </summary>
    public static bool CasaBusca(SaldoItemEstoque s, string? termo)
        => Busca.CasaPalavras(s.TextoBusca + " " + Cadastro(s), termo);

    /// <summary>
    /// A contagem ao lado da busca, DENTRO do chip (homologação 21/12/2026: com "Abaixo do mínimo" ligado, a tela
    /// dizia "0 de 14 item(ns) na busca", contando o estoque inteiro): "Busca: 0 de 2 itens abaixo do mínimo".
    /// </summary>
    public static string ResumoDaBusca(int achados, int noRecorte, RecorteDoEstoque recorte)
        => $"Busca: {achados.ToString(PtBr)} de {Plural.Contar(noRecorte, "item", "itens")}" + recorte switch
        {
            RecorteDoEstoque.AbaixoDoMinimo => " abaixo do mínimo",
            RecorteDoEstoque.Vencendo => Plural.Palavra(noRecorte, " que vence logo", " que vencem logo"),
            _ => ""
        };

    /// <summary>
    /// "abaixo do mínimo" (saldo menor que o mínimo), "no mínimo" (igual) ou nulo (sem mínimo, ou acima dele).
    /// Homologação 21/12/2026: o Álcool com 5 fr e mínimo 6 aparecia em Compras como "no mínimo". A mesma frase vai
    /// à tela e à lista de compras em CSV.
    /// </summary>
    public static string? SituacaoDoMinimo(SaldoItemEstoque s)
        => !s.AbaixoDoMinimo ? null : s.Saldo < s.EstoqueMinimo ? "abaixo do mínimo" : "no mínimo";

    /// <summary>
    /// A frase do cabeçalho. A tela abre pelos ALERTAS: quem entra aqui quer saber o que
    /// está faltando e o que vai vencer.
    /// </summary>
    public static (string Texto, bool SemAlertas) Resumo(int itens, int abaixoDoMinimo, int lotesVencendo)
    {
        var sem = abaixoDoMinimo == 0 && lotesVencendo == 0;
        return (sem
            ? $"{Itens(itens)} no estoque — nada abaixo do mínimo nem vencendo."
            : $"{Itens(abaixoDoMinimo)} para repor · {(lotesVencendo == 1 ? "1 lote vencendo ou vencido" : $"{lotesVencendo} lotes vencendo ou vencidos")}.", sem);
    }

    private static string Itens(int n) => n == 1 ? "1 item" : $"{n} itens";

    /// <summary>"VENCIDO", "vence amanhã" ou "vence em N dias" (sem o "dia(s)").</summary>
    public static string SituacaoDoLote(ValidadeProxima v, DateOnly hoje)
    {
        if (v.Vencido(hoje)) return "VENCIDO";
        var dias = v.DiasRestantes(hoje);
        return dias switch { 0 => "vence hoje", 1 => "vence amanhã", _ => $"vence em {dias} dias" };
    }

    /// <summary>
    /// Quanto comprar: até o MÁXIMO cadastrado, ou o DOBRO do mínimo quando não há máximo —
    /// repor só até o mínimo faz o item voltar ao alerta na semana seguinte. Nunca negativo.
    /// </summary>
    public static decimal SugestaoDeCompra(SaldoItemEstoque s)
        => Math.Max((s.EstoqueMaximo ?? s.EstoqueMinimo * 2) - s.Saldo, 0m);

    /// <summary>
    /// A sugestão na embalagem de COMPRA (D14b, 11/12/2026): "9 cx (100 un cada)" para 899 un
    /// de um item comprado em caixas de 100 — arredonda para CIMA, porque não se compra meia
    /// caixa. Null quando o item não tem embalagem de compra (fator 1 ou sem unidade de compra)
    /// ou não há o que comprar.
    /// </summary>
    public static string? SugestaoEmEmbalagens(SaldoItemEstoque s) => EmEmbalagens(s, SugestaoDeCompra(s));

    /// <summary>Uma quantidade de consumo na embalagem de compra do item (a mesma conta, para qualquer sugestão).</summary>
    public static string? EmEmbalagens(SaldoItemEstoque s, decimal quantidade)
    {
        if (quantidade <= 0 || s.FatorCompra <= 1 || string.IsNullOrWhiteSpace(s.UnidadeCompra)) return null;
        var embalagens = Math.Ceiling(quantidade / s.FatorCompra);
        return $"{Quantidade(embalagens)} {s.UnidadeCompra.Trim()} ({QuantidadeComUnidade(s.FatorCompra, s.Unidade)} cada)";
    }

    // ==================== Inventário ====================

    /// <summary>O acerto pede o LOTE quando o item exige lote ou validade, ou é medicamento.</summary>
    public static bool InventarioPedeLote(ItemEstoque item)
        => item.ExigirLote || item.ExigirValidade || item.Grupo == GrupoEstoque.Medicamento;

    /// <summary>E a VALIDADE quando exige validade ou é medicamento.</summary>
    public static bool InventarioPedeValidade(ItemEstoque item)
        => item.ExigirValidade || item.Grupo == GrupoEstoque.Medicamento;

    /// <summary>A confirmação do acerto, ou a frase de "bateu" quando nada foi registrado.</summary>
    public static string ResultadoDoInventario(MovimentoEstoque? movimento)
        => movimento is null
            ? "A contagem bateu com o sistema — nada a ajustar."
            : movimento.AjusteParaCima == true
                ? $"Ajuste para cima: {Quantidade(movimento.Quantidade)} a mais no saldo."
                : $"Ajuste para baixo: {Quantidade(movimento.Quantidade)} a menos no saldo.";

    // ==================== Extrato ====================

    /// <summary>
    /// O extrato do item. Recebe os movimentos do mais RECENTE para o mais antigo (como o
    /// repositório devolve), acumula na ordem CRONOLÓGICA e devolve do mais recente — a
    /// primeira linha TEM de bater com o saldo da lista, porque as duas usam
    /// <see cref="MovimentoEstoque.Delta"/>.
    /// </summary>
    public static ExtratoDoItem Extrato(IReadOnlyList<MovimentoEstoque> maisRecentePrimeiro)
    {
        var cronologica = maisRecentePrimeiro.Reverse().ToList();
        var saldo = 0m;
        var saldos = new decimal[cronologica.Count];
        for (var i = 0; i < cronologica.Count; i++)
        {
            saldo += cronologica[i].Delta;
            saldos[i] = saldo;
        }

        var linhas = new List<LinhaDoExtrato>(cronologica.Count);
        for (var i = cronologica.Count - 1; i >= 0; i--)
        {
            var m = cronologica[i];
            linhas.Add(new LinhaDoExtrato(
                m.Data,
                RotulosEnum.De(m.Tipo),
                m.Delta >= 0 ? $"+{Quantidade(m.Delta)}" : $"−{Quantidade(-m.Delta)}",
                m.Delta >= 0,
                Quantidade(saldos[i]),
                Detalhe(m),
                string.IsNullOrWhiteSpace(m.CriadoPor) ? "—" : m.CriadoPor!,
                m.Tipo == TipoMovimentoEstoque.Perda)
            {
                MovimentoId = m.Id,
                NoFuturo = m.Data > DateOnly.FromDateTime(DateTime.Today)
            });
        }

        var resumo = maisRecentePrimeiro.Count == 0
            ? "Nenhum movimento registrado."
            : $"{Plural.Contar(maisRecentePrimeiro.Count, "movimento", "movimentos")} · saldo atual {Quantidade(saldo)}";
        return new ExtratoDoItem(linhas, saldo, resumo);
    }

    /// <summary>
    /// O que a linha do extrato diz além do número: o MOTIVO da perda, o lote e a
    /// validade, a sessão que consumiu, o setor da rotina, fornecedor, documento, a
    /// conversão de embalagem, a compra vinculada e a direção do acerto.
    /// </summary>
    public static string Detalhe(MovimentoEstoque m)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.Observacao)) partes.Add(m.Observacao!);
        if (!string.IsNullOrWhiteSpace(m.Lote)) partes.Add($"lote {m.Lote}");
        if (m.Validade is { } v) partes.Add($"validade {v.ToString("dd/MM/yyyy", PtBr)}");
        if (m.AtendimentoId is not null) partes.Add($"consumo do atendimento #{m.AtendimentoId}");
        if (m.DestinoConsumo == DestinoConsumoEstoque.Rotina) partes.Add($"rotina · setor {m.SetorDestino}");
        if (!string.IsNullOrWhiteSpace(m.Fornecedor)) partes.Add($"fornecedor {m.Fornecedor}");
        if (!string.IsNullOrWhiteSpace(m.DocumentoEntrada)) partes.Add($"documento {m.DocumentoEntrada}");
        if (m.FatorConversao is > 1 or < 1)
            partes.Add($"{Quantidade(m.QuantidadeInformada ?? 0m)} {m.UnidadeInformada} × {Quantidade(m.FatorConversao.Value)} unidades");
        if (m.LancamentoFinanceiroId is { } conta) partes.Add($"compra vinculada à conta #{conta}");
        if (m.Tipo == TipoMovimentoEstoque.Ajuste && !EhEstorno(m))
            partes.Add(m.AjusteParaCima == true ? "contagem achou a mais" : "contagem achou a menos");
        return partes.Count == 0 ? "—" : string.Join(" · ", partes);
    }

    // ==================== Recortes do setor Estoque e compras (21/12/2026) ====================
    //
    // Lucas, 21/12/2026: "Estoque e compras melhorar também e diminuir sub abas, no máximo 3". As seis abas
    // (Saldos, Abaixo do mínimo, Validades, Movimentos, Inventário, Compras) viraram três: ESTOQUE (os saldos, com
    // o que está abaixo do mínimo e o que vence como filtro na mesma tela), MOVIMENTOS (entradas, saídas, perdas
    // e contagens de inventário num registro só) e COMPRAS. O filtro é chip, nunca aba dentro de aba. As chaves
    // antigas seguem abrindo, cada uma já no recorte certo (<see cref="RecorteDaChave"/>).

    /// <summary>
    /// O recorte em que cada chave antiga abre. Só as do setor; o que não é dele (null, "compras", "materiais",
    /// "custo") devolve nulo para os dois recortes.
    /// </summary>
    public static (RecorteDoEstoque? Estoque, RecorteDosMovimentos? Movimentos) RecorteDaChave(string? foco) => foco switch
    {
        "saldos" => (RecorteDoEstoque.Todos, null),
        "minimo" => (RecorteDoEstoque.AbaixoDoMinimo, null),
        "validades" => (RecorteDoEstoque.Vencendo, null),
        "movimentos" => (null, RecorteDosMovimentos.Todos),
        "inventario" => (null, RecorteDosMovimentos.Inventario),
        _ => (null, null)
    };

    /// <summary>
    /// Os itens que o chip mostra. "Abaixo do mínimo" é a mesma regra do cartão (<see cref="SaldoItemEstoque.AbaixoDoMinimo"/>,
    /// que já deixa o inativo de fora); "Vence logo" é o item com algum lote vencido ou a vencer na janela, com saldo.
    /// </summary>
    public static IReadOnlyList<SaldoItemEstoque> ItensDoRecorte(IReadOnlyList<SaldoItemEstoque> saldos,
        IReadOnlyList<ValidadeProxima> validades, RecorteDoEstoque recorte, string? busca)
    {
        var vencendo = validades.Select(v => v.ItemId).ToHashSet();
        return saldos.Where(s => CasaBusca(s, busca) && recorte switch
        {
            RecorteDoEstoque.AbaixoDoMinimo => s.AbaixoDoMinimo,
            RecorteDoEstoque.Vencendo => vencendo.Contains(s.ItemId),
            _ => true
        }).ToList();
    }

    /// <summary>Quantos itens cada chip tem, para a contagem aparecer ANTES do clique.</summary>
    public static int ContarItens(IReadOnlyList<SaldoItemEstoque> saldos, IReadOnlyList<ValidadeProxima> validades,
        RecorteDoEstoque recorte) => ItensDoRecorte(saldos, validades, recorte, null).Count;

    /// <summary>Os lotes que vencem de um item, do que vence primeiro (o selo da linha no chip "Vence logo").</summary>
    public static IReadOnlyList<ValidadeProxima> LotesDoItem(IReadOnlyList<ValidadeProxima> validades, int itemId)
        => validades.Where(v => v.ItemId == itemId).OrderBy(v => v.Validade).ToList();

    /// <summary>
    /// "lote AL-0425 · 8 un · vence em 20 dias": o que o item tem na prateleira para descartar ou usar primeiro. A
    /// unidade vai junto (homologação 21/12/2026: "lote AL-0425 · 5" não dizia 5 o quê).
    /// </summary>
    public static string DescricaoDoLote(ValidadeProxima v, DateOnly hoje, string? unidade = null)
        => string.Join(" · ", new[]
        {
            string.IsNullOrWhiteSpace(v.Lote) ? "sem nº de lote" : $"lote {v.Lote}",
            string.IsNullOrWhiteSpace(unidade) ? Quantidade(v.Quantidade) : QuantidadeComUnidade(v.Quantidade, unidade),
            SituacaoDoLote(v, hoje)
        });

    /// <summary>
    /// Os lotes que vencem logo de um item, e quanto do saldo fica de fora deles (homologação 21/12/2026: "sem lote · 7"
    /// num item com saldo 9 parecia conta errada). O chip "Vence logo" mostra só os lotes vencidos ou a vencer em
    /// <see cref="EstoqueService.DiasAlertaValidade"/> dias; o resto do saldo está em lotes que vencem depois ou que
    /// entraram sem validade — e a linha agora diz isso.
    /// </summary>
    public static string DescricaoDosLotes(IReadOnlyList<ValidadeProxima> lotes, SaldoItemEstoque s, DateOnly hoje)
    {
        var texto = string.Join(" | ", lotes.Select(v => DescricaoDoLote(v, hoje, s.Unidade)));
        var fora = s.Saldo - lotes.Sum(v => v.Quantidade);
        return fora > 0
            ? $"{texto} | outros {QuantidadeComUnidade(fora, s.Unidade)} vencem depois de {EstoqueService.DiasAlertaValidade} dias ou não têm validade"
            : texto;
    }

    // ==================== Formulário de movimento ====================

    /// <summary>
    /// Por que o formulário não oferece este tipo de movimento para o item (nulo quando oferece). O item inativo
    /// não se movimenta (o serviço recusa: "Reative o item antes…"); a saída de ROTINA de item só de procedimentos
    /// também não (<see cref="EstoqueService.RecusaDaSaidaDeRotina"/>). O formulário desliga o tipo com a frase,
    /// em vez de deixá-la para depois do Registrar (homologação 21/12/2026).
    /// </summary>
    public static string? RecusaDoTipo(ItemEstoque item, TipoMovimentoEstoque tipo)
        => !item.Ativo ? "Item inativo: reative-o no cadastro (Editar) antes de movimentar."
            : tipo == TipoMovimentoEstoque.Saida ? EstoqueService.RecusaDaSaidaDeRotina(item)
            : null;

    /// <summary>A sugestão do campo de lote: "AL-0425 — 5 un, vence 01/02/2027" (ou "sem validade").</summary>
    public static string DescricaoDoLoteComSaldo(LoteComSaldo l, string unidade)
        => $"{(string.IsNullOrWhiteSpace(l.Lote) ? "sem nº de lote" : l.Lote)} — {QuantidadeComUnidade(l.Quantidade, unidade)}, "
           + (l.Validade is { } v ? $"vence {v.ToString("dd/MM/yyyy", PtBr)}" : "sem validade");

    // ==================== Contagem (inventário) ====================

    /// <summary>
    /// A diferença que a contagem digitada dá, ANTES de gravar (homologação 21/12/2026: o formulário só dizia o saldo
    /// do sistema, e quem contava não via se a conta batia). Nula enquanto não há número legível ou ele é negativo.
    /// </summary>
    public static ContagemNaTela Contagem(string? contado, decimal saldo, string unidade)
    {
        if (string.IsNullOrWhiteSpace(contado) || !LeituraDeValores.TentarLerNumero(contado, out var q))
            return new(null, null);
        if (q < 0m) return new(null, "A contagem não pode ser negativa.");
        var d = q - saldo;
        return d == 0m
            ? new(0m, "Bate com o sistema: nada será registrado.")
            : d > 0m
                ? new(d, $"Diferença: +{QuantidadeComUnidade(d, unidade)} — a contagem achou a mais, e o acerto soma ao saldo.")
                : new(d, $"Diferença: −{QuantidadeComUnidade(-d, unidade)} — a contagem achou a menos, e o acerto tira do saldo.");
    }

    /// <summary>O teto do período da aba Movimentos: um ano. Mais que isso é exportação, não consulta.</summary>
    public const int MaximoDiasMovimentos = 366;

    /// <summary>A recusa do período da aba Movimentos, dita ao lado das datas; nulo quando o período vale.</summary>
    public static string? RecusaDoPeriodoMovimentos(DateOnly de, DateOnly ate)
        => ate < de ? "A data final é anterior à inicial."
            : ate.DayNumber - de.DayNumber + 1 > MaximoDiasMovimentos ? $"Escolha um período de até {MaximoDiasMovimentos} dias."
            : null;

    /// <summary>Se o movimento pertence ao chip. "Inventário" é o acerto pela contagem (<see cref="TipoMovimentoEstoque.Ajuste"/>).</summary>
    public static bool CasaRecorte(MovimentoEstoque m, RecorteDosMovimentos recorte) => recorte switch
    {
        RecorteDosMovimentos.Entradas => m.Tipo == TipoMovimentoEstoque.Entrada,
        RecorteDosMovimentos.Saidas => m.Tipo == TipoMovimentoEstoque.Saida,
        RecorteDosMovimentos.Perdas => m.Tipo == TipoMovimentoEstoque.Perda,
        RecorteDosMovimentos.Inventario => m.Tipo == TipoMovimentoEstoque.Ajuste,
        _ => true
    };

    /// <summary>Quantos movimentos do período cada chip tem.</summary>
    public static int ContarMovimentos(IReadOnlyList<MovimentoEstoque> movimentos, RecorteDosMovimentos recorte)
        => movimentos.Count(m => CasaRecorte(m, recorte));

    /// <summary>
    /// As linhas do registro de movimentos, na ordem que o repositório devolve (mais recente primeiro). O número
    /// leva o sinal de <see cref="MovimentoEstoque.Delta"/> (a mesma conta do saldo e do Extrato) e a unidade do
    /// item; o detalhe é o do Extrato. A busca casa o nome do item e o detalhe (lote, fornecedor, motivo).
    /// </summary>
    public static IReadOnlyList<LinhaDoMovimento> Movimentos(IReadOnlyList<MovimentoEstoque> movimentos,
        RecorteDosMovimentos recorte, string? busca)
    {
        var linhas = new List<LinhaDoMovimento>();
        // Só os estornos interessam à recusa: comparar cada linha com o período inteiro pesava a cada tecla da busca.
        var estornos = movimentos.Where(EhEstorno).ToList();
        foreach (var m in movimentos)
        {
            if (!CasaRecorte(m, recorte)) continue;
            var item = string.IsNullOrWhiteSpace(m.Item?.Nome) ? $"Item #{m.ItemEstoqueId}" : m.Item!.Nome;
            var detalhe = Detalhe(m);
            if (!Busca.CasaPalavras(item + " " + detalhe, busca)) continue;
            var unidade = m.Item?.Unidade;
            var numero = m.Delta >= 0 ? $"+{Quantidade(m.Delta)}" : $"−{Quantidade(-m.Delta)}";
            linhas.Add(new LinhaDoMovimento(
                m.Id, m.ItemEstoqueId, m.Data, item,
                EhEstorno(m) ? "Estorno" : m.Tipo == TipoMovimentoEstoque.Ajuste ? "Inventário" : RotulosEnum.De(m.Tipo),
                string.IsNullOrWhiteSpace(unidade) ? numero : $"{numero} {unidade}",
                m.Delta >= 0, detalhe,
                string.IsNullOrWhiteSpace(m.CriadoPor) ? "—" : m.CriadoPor!,
                m.Tipo == TipoMovimentoEstoque.Perda) { RecusaDoEstorno = RecusaDoEstorno(m, estornos) });
        }
        return linhas;
    }

    // ==================== Estorno e compras recebidas (21/12/2026) ====================

    /// <summary>
    /// O começo da observação do estorno: é ele que liga o acerto ao movimento desfeito (não há coluna para isso). Os
    /// dois-pontos separam o #1 do #12.
    /// </summary>
    public static string InicioDoEstorno(int movimentoId) => $"{PrefixoDoEstorno}{movimentoId}:";
    private const string PrefixoDoEstorno = "Estorno do movimento #";

    public static bool EhEstorno(MovimentoEstoque m)
        => m.Tipo == TipoMovimentoEstoque.Ajuste && m.Observacao?.StartsWith(PrefixoDoEstorno, StringComparison.Ordinal) == true;

    /// <summary>O número do movimento que este estorno desfez; nulo quando não é estorno.</summary>
    public static int? MovimentoEstornado(MovimentoEstoque m)
    {
        if (!EhEstorno(m)) return null;
        var numero = m.Observacao![PrefixoDoEstorno.Length..].Split(':', 2)[0];
        return int.TryParse(numero, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>
    /// Por que este movimento não se estorna (nulo quando pode), com a saída de cada caso. <paramref name="outros"/> são os
    /// movimentos conhecidos do item: a tela passa os do período, e o serviço, todos.
    /// </summary>
    public static string? RecusaDoEstorno(MovimentoEstoque m, IEnumerable<MovimentoEstoque> outros)
    {
        if (EhEstorno(m)) return "Este já é um estorno. Se ele está errado, lance o movimento certo ou conte o estoque.";
        if (m.LancamentoFinanceiroId is not null)
            return "Esta entrada veio de uma compra com conta a pagar. Acerte a quantidade em Contar estoque e o valor em Contas a pagar.";
        if (m.AtendimentoId is not null)
            return "Este consumo é de uma sessão e entra no custo dela. Se a quantidade está errada, use Contar estoque.";
        if (m.Data > DateOnly.FromDateTime(DateTime.Today)) return "Este movimento está com data futura. Corrija a data no Extrato do item.";
        var inicio = InicioDoEstorno(m.Id);
        return outros.Any(o => o.ItemEstoqueId == m.ItemEstoqueId && o.Observacao?.StartsWith(inicio, StringComparison.Ordinal) == true)
            ? "Este movimento já foi estornado."
            : null;
    }

    /// <summary>
    /// As compras do período: as entradas que apontam para a mesma conta são UMA compra. O valor é o informado na nota
    /// (quantidade × custo na embalagem digitada), o mesmo que virou a conta.
    /// </summary>
    public static IReadOnlyList<CompraRecebida> Compras(IEnumerable<MovimentoEstoque> movimentos)
        => movimentos.Where(m => m.Tipo == TipoMovimentoEstoque.Entrada && m.LancamentoFinanceiroId is not null)
            .GroupBy(m => m.LancamentoFinanceiroId!.Value)
            .Select(g =>
            {
                var linhas = g.OrderBy(m => m.Id).ToList();
                return new CompraRecebida(g.Key, linhas[0].Data, linhas[0].Fornecedor ?? "—", linhas[0].DocumentoEntrada,
                    linhas.Select(m => $"{m.Item?.Nome ?? $"Item #{m.ItemEstoqueId}"} ({QuantidadeComUnidade(m.QuantidadeInformada ?? m.Quantidade, m.UnidadeInformada ?? m.Item?.Unidade ?? "un")})").ToList(),
                    linhas.Sum(m => Math.Round((m.QuantidadeInformada ?? m.Quantidade) * (m.CustoInformado ?? m.CustoUnitario ?? 0m), 2, MidpointRounding.AwayFromZero)),
                    string.IsNullOrWhiteSpace(linhas[0].CriadoPor) ? "—" : linhas[0].CriadoPor!);
            })
            .OrderByDescending(c => c.Data).ThenByDescending(c => c.ContaId).ToList();

    // ==================== Custo por sessão ====================

    /// <summary>
    /// Os três números e a frase do custo por sessão. "(parcial)" quando alguma sessão tem
    /// custo incompleto; média "—" quando não há base — período sem baixa por sessão não
    /// tem média zero, tem média NENHUMA.
    /// </summary>
    public static ResumoDoCusto ResumoDeCusto(ResumoCustoSessoes r)
    {
        var sem = r.Sessoes == 0;
        var total = r.SessoesComCustoIncompleto == 0 ? Dinheiro(r.Total) : $"{Dinheiro(r.Total)} (parcial)";
        var medio = r.MedioPorSessao is { } m ? Dinheiro(m) : "—";
        var frase = sem
            ? "Nenhuma sessão baixou insumo neste período. " + OndeSeRegistraABaixa
            : r.SessoesComCustoIncompleto > 0
                ? $"{Plural.Contar(r.SessoesComCustoIncompleto, "sessão", "sessões")} com custo incompleto. O total soma apenas os custos conhecidos; média e comparação aguardam custos completos."
                : $"{Plural.Contar(r.Sessoes, "sessão", "sessões")} com insumo · mais cara: {Dinheiro(r.MaisCara!.Custo)} em {r.MaisCara.Data.ToString("dd/MM/yyyy", PtBr)}.";
        return new ResumoDoCusto(r.Sessoes.ToString(PtBr), medio, total, frase, sem);
    }

    public static string PacienteDaSessao(CustoDeSessao s)
        => string.IsNullOrWhiteSpace(s.Paciente) ? "(paciente não informado)" : s.Paciente!;

    public static string CustoDaSessao(CustoDeSessao s)
        => s.Completo ? Dinheiro(s.Custo) : $"{Dinheiro(s.Custo)} (parcial)";

    public static string ItensDaSessao(CustoDeSessao s) => s.Itens.Count == 0 ? "—" : string.Join(" · ", s.Itens);

    // ==================== Materiais dos atendimentos ====================

    /// <summary>O mesmo teto de <c>EstoqueService.MateriaisDosAtendimentosAsync</c>.</summary>
    public const int MaximoDiasMateriais = 93;

    /// <summary>
    /// D58 (homologação 11/12/2026): o período dos materiais é conferido ANTES da leitura —
    /// as mesmas regras de todo período digitado (<see cref="DatasDigitadas.ConferirPeriodo"/>)
    /// e o teto de 93 dias do serviço. Sem isso, "Até" antes de "De" virava "Não foi possível
    /// verificar os materiais" com botão de tentar de novo, como se o banco tivesse falhado.
    /// </summary>
    public static string? RecusaDoPeriodoMateriais(DateOnly? de, DateOnly? ate, DateOnly hoje)
        => DatasDigitadas.ConferirPeriodo(de, ate, hoje)
           ?? (ate!.Value.DayNumber - de!.Value.DayNumber + 1 > MaximoDiasMateriais
               ? $"Escolha um período de até {MaximoDiasMateriais} dias (o escolhido tem {ate.Value.DayNumber - de.Value.DayNumber + 1})."
               : null);

    /// <summary>A frase da aba de materiais: desativado, ou desde quando e quantas baixas pendentes.</summary>
    public static string ResumoMateriais(PoliticaMateriais politica, IReadOnlyList<MateriaisDoAtendimento> lista)
        => politica.Modo == ModoMateriais.Desativado
            ? "Desativado. A rotina do atendimento continua como antes."
            : $"Ativo desde {politica.AtivadaEm?.ToString("dd/MM/yyyy HH:mm", PtBr)}. {Plural.Contar(lista.Count, "atendimento", "atendimentos")} no período; "
              + $"{Plural.Contar(lista.Count(a => a.Situacao == "Baixa pendente"), "baixa pendente", "baixas pendentes")}.";

    /// <summary>
    /// As linhas do registro de materiais de UMA sessão: os itens ativos de uso clínico
    /// (rotina fica de fora), por nome, e o que já foi registrado — pela conferência ou
    /// pelas baixas antigas — preenchido para conferência. Registrado de item que saiu da
    /// lista (inativo, de rotina) ganha linha própria com o nome que <paramref name="nomes"/>
    /// traz, para não sumir do que se confere.
    /// </summary>
    public static List<LinhaMaterialDaSessao> LinhasDosMateriais(
        IReadOnlyList<SaldoItemEstoque> saldosAtivos,
        IReadOnlyList<MaterialConsumidoProcedimento> registrados,
        IReadOnlyDictionary<int, string> nomes)
    {
        var linhas = saldosAtivos.Where(s => s.Uso != UsoEstoque.Rotina).OrderBy(s => s.Nome)
            .Select(s => new LinhaMaterialDaSessao
            {
                ItemId = s.ItemId,
                Nome = string.IsNullOrWhiteSpace(s.CodigoInterno) ? s.Nome : $"{s.CodigoInterno} · {s.Nome}",
                Saldo = $"Disponível: {QuantidadeComUnidade(s.Saldo, s.Unidade)}"
            }).ToList();

        foreach (var grupo in registrados.GroupBy(m => (m.ItemId, m.Lote)))
        {
            var linha = linhas.FirstOrDefault(l => l.ItemId == grupo.Key.ItemId && l.Quantidade is null);
            if (linha is null)
            {
                linha = new LinhaMaterialDaSessao
                {
                    ItemId = grupo.Key.ItemId,
                    Nome = nomes.TryGetValue(grupo.Key.ItemId, out var n) ? n : $"Item #{grupo.Key.ItemId}",
                    Saldo = "Já registrado nesta sessão"
                };
                linhas.Add(linha);
            }
            linha.Quantidade = Quantidade(grupo.Sum(m => m.Quantidade));
            linha.Lote = grupo.Key.Lote;
        }
        return linhas;
    }

    /// <summary>
    /// O pedido a gravar. Quantidade em branco = não usou; preenchida tem de ser positiva e
    /// com até três casas. Ou há material, ou a declaração explícita de que não houve
    /// consumo — nunca os dois, nunca nenhum.
    /// </summary>
    public static PedidoConsumoProcedimento PedidoDosMateriais(IEnumerable<LinhaMaterialDaSessao> linhas, bool semConsumo)
    {
        var materiais = new List<MaterialConsumidoProcedimento>();
        foreach (var l in linhas.Where(i => !string.IsNullOrWhiteSpace(i.Quantidade)))
        {
            if (!LeituraDeValores.TentarLerQuantidade(l.Quantidade, out var q) || q <= 0 || decimal.Round(q, 3) != q)
                throw new InvalidOperationException($"{l.Nome}: informe quantidade positiva com até três casas decimais, ou deixe em branco.");
            materiais.Add(new MaterialConsumidoProcedimento(l.ItemId, q, string.IsNullOrWhiteSpace(l.Lote) ? null : l.Lote.Trim()));
        }
        // D16: os dois erros têm frases diferentes — a do formulário vazio não diz nada a quem
        // preencheu a quantidade E marcou que não houve consumo.
        if (materiais.Count == 0 && !semConsumo)
            throw new InvalidOperationException("Informe os materiais usados ou marque que não houve consumo.");
        if (materiais.Count > 0 && semConsumo)
            throw new InvalidOperationException(MensagemQuantidadeESemConsumo);
        return new PedidoConsumoProcedimento(materiais, semConsumo);
    }

    /// <summary>
    /// D241: a recusa do lote que nunca entrou no item, dizendo quais existem — quem digitou "L-2O" corrige na hora, em
    /// vez de gravar um registro que nenhuma baixa resolve. Até cinco lotes com saldo, do que vence antes para o que vence depois.
    /// </summary>
    public static string LoteInexistente(ItemEstoque item, string lote, RazaoEstoque razao)
    {
        const int maximo = 5;
        var inicio = $"O lote {lote} não existe em {item.Nome}. ";
        var comSaldo = razao.Lotes.Where(l => l.Quantidade > 0).ToList();
        var lotes = comSaldo.Where(l => !string.IsNullOrWhiteSpace(l.Entrada.Lote))
            .GroupBy(l => l.Entrada.Lote!.Trim())
            .Select(g => (Lote: g.Key, Saldo: g.Sum(l => l.Quantidade), Validade: g.Min(l => l.Entrada.Validade)))
            .OrderBy(l => l.Validade ?? DateOnly.MaxValue).ThenBy(l => l.Lote, StringComparer.Ordinal).ToList();
        if (lotes.Count == 0)
            return inicio + (comSaldo.Count > 0 && !(item.ExigirLote || item.Grupo == GrupoEstoque.Medicamento)
                ? "O saldo dele entrou sem lote: deixe o campo Lote em branco."
                : "Nenhum lote deste material tem saldo: registre a entrada antes.");
        var nomes = lotes.Take(maximo).Select(l =>
            $"{l.Lote} ({QuantidadeComUnidade(l.Saldo, item.Unidade)}{(l.Validade is { } v ? $", vence em {v.ToString("dd/MM/yyyy", PtBr)}" : "")})");
        var resto = lotes.Count > maximo ? $" e mais {Plural.Contar(lotes.Count - maximo, "lote", "lotes")}" : "";
        return inicio + $"{(lotes.Count == 1 ? "O lote com saldo é" : "Os lotes com saldo são")} {string.Join(", ", nomes)}{resto}. Se ele chegou agora, registre a entrada antes.";
    }

    /// <summary>D16: quantidade informada e "não houve consumo" marcado ao mesmo tempo.</summary>
    public const string MensagemQuantidadeESemConsumo =
        "Você informou quantidade e também marcou que não houve consumo. Apague as quantidades ou desmarque a caixa.";

    /// <summary>
    /// D16: onde a baixa por sessão se registra de verdade. A frase antiga mandava para o
    /// fechamento na Recepção, que não baixa material nenhum.
    /// </summary>
    public const string OndeSeRegistraABaixa =
        "A baixa por sessão se registra aqui no Estoque, na aba Materiais dos atendimentos, ou no botão Registrar materiais da sessão encerrada, na tela do paciente.";

    /// <summary>
    /// D16: o botão do registro já gravado. Só a baixa pendente tem o que tentar de novo;
    /// baixa feita (ou sem consumo declarado) não tem botão — "Tentar baixa novamente"
    /// sem falha nenhuma fazia pensar que algo deu errado.
    /// </summary>
    public static string? AcaoDoRegistro(ConferenciaConsumoProcedimento r)
        => r.BaixadoEm is null ? "Tentar baixa novamente" : null;

    /// <summary>D241: enquanto a baixa está pendente nada saiu do estoque, e o registro ainda se corrige.</summary>
    public static bool RegistroSeCorrige(ConferenciaConsumoProcedimento r) => r.BaixadoEm is null;

    /// <summary>A situação de um registro já gravado: pendente com motivo, sem consumo ou baixado.</summary>
    public static string SituacaoDoRegistro(ConferenciaConsumoProcedimento r)
        => r.MotivoPendencia is { } motivo ? "Consumo registrado; baixa pendente. " + motivo
            : r.SemConsumo ? "Sem consumo declarado." : "Materiais registrados e baixados do estoque.";
}

/// <summary>Uma linha do extrato, já formatada.</summary>
public sealed record LinhaDoExtrato(
    DateOnly Data, string Tipo, string Movimento, bool Acrescimo, string SaldoApos,
    string Detalhe, string Quem, bool EhPerda)
{
    public int MovimentoId { get; init; }
    /// <summary>Data digitada no futuro (B12): a linha oferece "Corrigir data".</summary>
    public bool NoFuturo { get; init; }
}

/// <summary>O extrato inteiro: as linhas (mais recente primeiro), o saldo final e a frase.</summary>
public sealed record ExtratoDoItem(IReadOnlyList<LinhaDoExtrato> Linhas, decimal SaldoFinal, string Resumo);

/// <summary>Os números do custo por sessão, prontos para a tela.</summary>
public sealed record ResumoDoCusto(string Sessoes, string Medio, string Total, string Frase, bool SemCusto);

/// <summary>Uma linha do registro de materiais da sessão (o que se edita na tela).</summary>
public sealed class LinhaMaterialDaSessao
{
    public int ItemId { get; init; }
    public string Nome { get; init; } = string.Empty;
    public string Saldo { get; init; } = string.Empty;
    public string? Quantidade { get; set; }
    public string? Lote { get; set; }
}

/// <summary>A contagem digitada no inventário: a diferença para o saldo (nula sem número legível) e a frase da tela.</summary>
public sealed record ContagemNaTela(decimal? Diferenca, string? Frase)
{
    /// <summary>Há diferença: o acerto pede motivo (e, achando a mais, o lote e a validade quando o item exige).</summary>
    public bool TemDiferenca => Diferenca is { } d && d != 0m;
}

/// <summary>Os chips da aba Estoque: todos os itens, os que pedem reposição e os que têm lote vencendo.</summary>
public enum RecorteDoEstoque { Todos, AbaixoDoMinimo, Vencendo }

/// <summary>Os chips da aba Movimentos: tudo, ou um tipo (Inventário é o acerto pela contagem).</summary>
public enum RecorteDosMovimentos { Todos, Entradas, Saidas, Perdas, Inventario }

/// <summary>Uma linha do registro de movimentos de todos os itens, já formatada.</summary>
public sealed record LinhaDoMovimento(
    int MovimentoId, int ItemId, DateOnly Data, string Item, string Tipo, string Movimento, bool Acrescimo,
    string Detalhe, string Quem, bool EhPerda)
{
    /// <summary>Por que o botão Estornar está desligado; nulo quando dá para estornar.</summary>
    public string? RecusaDoEstorno { get; init; }
}
