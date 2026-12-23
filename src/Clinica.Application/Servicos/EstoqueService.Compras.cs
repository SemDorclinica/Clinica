using Clinica.Application.Formatacao;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>Uma linha da compra: o item, quanto chegou e quanto custou cada unidade informada.</summary>
public sealed record ItemDaCompra(int ItemId, decimal Quantidade, decimal CustoUnitario, bool EmUnidadeCompra = false,
    string? Lote = null, DateOnly? Validade = null)
{
    /// <summary>O valor da linha, em centavos: é a soma destes que vira a conta.</summary>
    public decimal Total => Math.Round(Quantidade * CustoUnitario, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Uma compra já recebida, remontada pelos movimentos que apontam para a mesma conta.</summary>
public sealed record CompraRecebida(int ContaId, DateOnly Data, string Fornecedor, string? Documento,
    IReadOnlyList<string> Itens, decimal Valor, string Quem);

/// <summary>Uma linha do formulário Receber compra, como a pessoa a digitou.</summary>
public sealed class LinhaDaCompraDigitada
{
    public int? ItemId { get; set; }
    public string? Quantidade { get; set; }
    public string? Custo { get; set; }
    public bool Embalagem { get; set; }
    public string? Lote { get; set; }
    public DateOnly? Validade { get; set; }

    public bool Vazia => ItemId is null && string.IsNullOrWhiteSpace(Quantidade) && string.IsNullOrWhiteSpace(Custo) && string.IsNullOrWhiteSpace(Lote);

    /// <summary>Lê a linha; <paramref name="recusa"/> diz o que falta (nula quando a linha serve).</summary>
    public ItemDaCompra? Ler(out string? recusa)
    {
        recusa = null;
        if (ItemId is not { } id) recusa = "escolha o item";
        else if (!LeituraDeValores.TentarLerNumeroExato(Quantidade, out var q) || q <= 0) recusa = "informe a quantidade, maior que zero";
        else if (!LeituraDeValores.TentarLerNumeroExato(Custo, out var c) || c <= 0) recusa = "informe o custo unitário, como 12,50";
        else return new ItemDaCompra(id, q, c, Embalagem, string.IsNullOrWhiteSpace(Lote) ? null : Lote.Trim(), Validade);
        return null;
    }

    /// <summary>
    /// As linhas preenchidas, ou a primeira recusa com o número da linha. Linha em branco é ignorada: o formulário
    /// deixa sempre uma pronta para o próximo item.
    /// </summary>
    public static (IReadOnlyList<ItemDaCompra> Itens, string? Recusa) LerTodas(IReadOnlyList<LinhaDaCompraDigitada> linhas)
    {
        var itens = new List<ItemDaCompra>();
        for (var i = 0; i < linhas.Count; i++)
        {
            if (linhas[i].Vazia) continue;
            if (linhas[i].Ler(out var recusa) is not { } item) return ([], $"Linha {i + 1}: {recusa}.");
            itens.Add(item);
        }
        return itens.Count == 0 ? ([], "Inclua ao menos um item na compra.") : (itens, null);
    }
}

/// <summary>
/// COMPRAS E ESTORNO (21/12/2026). Uma nota tem vários itens e UMA conta a pagar: cada item vira a sua entrada, e todas
/// apontam para a mesma conta (o vínculo que já existia, sem tabela nova). O estorno é um movimento CONTRÁRIO, com o
/// motivo: nada se apaga do histórico.
/// </summary>
public sealed partial class EstoqueService
{
    /// <summary>Quantas linhas cabem numa compra.</summary>
    public const int MaximoDeItensDaCompra = 40;

    /// <summary>
    /// Recebe a compra inteira numa transação: todas as entradas e UMA conta, ou nada. A recusa de uma linha diz qual
    /// item a causou. O <paramref name="pedido"/> é o número que o formulário gera ao abrir: a mesma compra enviada de novo
    /// (a resposta caiu no caminho, a pessoa apertou outra vez) devolve a conta que já existe e não grava nada. É o par
    /// GrupoParcelamento/PedidoParcelamento do parcelamento, com uma parcela só, e o índice único dele.
    /// </summary>
    public Task<LancamentoFinanceiro> ReceberCompraAsync(IReadOnlyList<ItemDaCompra> itens, string fornecedor, string? documento,
        DateOnly data, DateOnly vencimento, bool pago = false, FormaPagamento? forma = null, string? observacao = null,
        string? operador = null, Guid pedido = default, CancellationToken ct = default)
        => _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            if (itens.Count == 0) throw new InvalidOperationException("Inclua ao menos um item na compra.");
            if (itens.Count > MaximoDeItensDaCompra)
                throw new InvalidOperationException($"Uma compra leva até {MaximoDeItensDaCompra} itens. Divida a nota em duas.");
            if (string.IsNullOrWhiteSpace(fornecedor) || fornecedor.Trim().Length > 100)
                throw new InvalidOperationException("Informe o fornecedor da compra (até 100 caracteres).");
            if (pago && (forma is null || !Enum.IsDefined(forma.Value) || forma == FormaPagamento.Convenio))
                throw new InvalidOperationException("Informe como a compra foi paga.");
            Domain.Regras.DatasDigitadas.Exigir(vencimento, "o vencimento", DateOnly.FromDateTime(DateTime.Today), aceitaFuturo: true);
            var quem = fornecedor.Trim();
            var nota = Limpar(documento);

            var conteudo = ConteudoDaCompra(itens, quem, nota, data, vencimento, pago, forma);
            if (pedido != Guid.Empty && (await _repo.ContasDoParcelamentoAsync(pedido, ct)).FirstOrDefault() is { } jaGravada)
                return jaGravada.PedidoParcelamento == conteudo
                    ? jaGravada
                    : throw new InvalidOperationException("Esta compra já foi gravada com outros dados. Feche o formulário e confira em Compras recebidas.");
            // O mesmo papel digitado de novo num formulário novo: mesma nota, mesmo dia e os mesmos itens.
            if (nota is not null && CompraIgual(await _repo.MovimentosNoPeriodoAsync(data, data, ct), itens, quem, nota))
                throw new InvalidOperationException($"A nota {nota} de {quem} já foi recebida em {data:dd/MM/yyyy} com estes mesmos itens. Confira em Compras recebidas.");

            var entradas = new List<MovimentoEstoque>();
            string? primeiro = null;
            foreach (var linha in itens)
            {
                var item = await _repo.ObterItemEstoqueAsync(linha.ItemId, ct)
                    ?? throw new InvalidOperationException("Item de estoque não encontrado.");
                primeiro ??= item.Nome;
                if (linha.CustoUnitario <= 0)
                    throw new InvalidOperationException($"{item.Nome}: informe o custo unitário, maior que zero.");
                try
                {
                    entradas.Add(await MovimentarAsync(new MovimentoEstoque
                    {
                        ItemEstoqueId = item.Id, Tipo = TipoMovimentoEstoque.Entrada, Quantidade = linha.Quantidade,
                        CustoUnitario = linha.CustoUnitario, Data = data, Lote = linha.Lote, Validade = linha.Validade,
                        Fornecedor = quem, DocumentoEntrada = nota, Observacao = observacao
                    }, operador, ct, linha.EmUnidadeCompra));
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException($"{item.Nome}: {ex.Message}", ex);
                }
            }

            var oQue = itens.Count == 1 ? primeiro! : $"{primeiro} e mais {itens.Count - 1}";
            var conta = await new FinanceiroService(_repo).LancarAsync(data, TipoLancamento.Saida,
                Cortar($"Compra de {oQue} — {quem}", 200), itens.Sum(i => i.Total),
                pago ? StatusLancamento.Realizado : StatusLancamento.Previsto,
                formaPagamento: pago ? forma : null, dataVencimento: vencimento,
                observacoes: Cortar($"Entradas de estoque {string.Join(", ", entradas.Select(e => $"#{e.Id}"))}. {observacao}".Trim(), 500),
                operador: operador, ct: ct);
            conta.Contraparte = quem;
            conta.DocumentoReferencia = nota;
            if (pedido != Guid.Empty)
            {
                conta.GrupoParcelamento = pedido;
                conta.NumeroParcelaConta = 1;
                conta.TotalParcelasConta = 1;
                conta.PedidoParcelamento = conteudo;
            }
            foreach (var e in entradas) e.LancamentoFinanceiroId = conta.Id;
            await _repo.SalvarAsync(ct);
            return conta;
        }, ct);

    private static string ConteudoDaCompra(IReadOnlyList<ItemDaCompra> itens, string fornecedor, string? nota,
        DateOnly data, DateOnly vencimento, bool pago, FormaPagamento? forma)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(new
            {
                itens = itens.Select(i => ChaveDaLinha(i)).ToArray(), fornecedor, nota,
                data = data.DayNumber, vencimento = vencimento.DayNumber, pago, forma = pago ? forma?.ToString() : null
            }))));

    private static string ChaveDaLinha(ItemDaCompra i)
        => ChaveDaLinha(i.ItemId, i.Quantidade, i.CustoUnitario, i.Lote);

    private static string ChaveDaLinha(int itemId, decimal quantidade, decimal custo, string? lote)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{itemId}|{quantidade:0.###}|{custo:0.####}|{Limpar(lote)}");

    /// <summary>Já há, nestes movimentos, uma compra deste fornecedor e desta nota com exatamente estas linhas?</summary>
    private static bool CompraIgual(IEnumerable<MovimentoEstoque> movimentos, IReadOnlyList<ItemDaCompra> itens, string fornecedor, string nota)
    {
        var novas = itens.Select(i => ChaveDaLinha(i)).Order(StringComparer.Ordinal).ToList();
        return movimentos
            .Where(m => m.Tipo == TipoMovimentoEstoque.Entrada && m.LancamentoFinanceiroId is not null
                && string.Equals(m.Fornecedor, fornecedor, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.DocumentoEntrada, nota, StringComparison.OrdinalIgnoreCase))
            .GroupBy(m => m.LancamentoFinanceiroId)
            .Any(g => g.Select(m => ChaveDaLinha(m.ItemEstoqueId, m.QuantidadeInformada ?? m.Quantidade, m.CustoInformado ?? m.CustoUnitario ?? 0m, m.Lote))
                .Order(StringComparer.Ordinal).SequenceEqual(novas));
    }

    /// <summary>As compras recebidas no período (entradas com conta), da mais nova para a mais antiga.</summary>
    public async Task<IReadOnlyList<CompraRecebida>> ComprasRecebidasAsync(DateOnly de, DateOnly ate, CancellationToken ct = default)
        => TelaDoEstoque.Compras(await MovimentosNoPeriodoAsync(de, ate, ct));

    /// <summary>
    /// Desfaz um movimento lançado errado com um acerto CONTRÁRIO, na data de hoje, com o motivo. As recusas são as de
    /// <see cref="TelaDoEstoque.RecusaDoEstorno"/>; saldo e lote insuficientes são recusados por <see cref="MovimentarAsync"/>.
    /// </summary>
    public Task<MovimentoEstoque> EstornarMovimentoAsync(int movimentoId, string? motivo, string? operador = null, CancellationToken ct = default)
        => _repo.ExecutarGestaoAtomicaAsync(async () =>
        {
            var m = await _repo.ObterMovimentoEstoqueParaCorrigirAsync(movimentoId, ct)
                ?? throw new InvalidOperationException("Movimento de estoque não encontrado.");
            if (string.IsNullOrWhiteSpace(motivo)) throw new InvalidOperationException("Escreva por que o movimento está sendo estornado.");
            ValidarTexto(motivo.Trim(), 200, "Motivo");
            var doItem = await _repo.MovimentosDoItemAsync(m.ItemEstoqueId, ct);
            if (TelaDoEstoque.RecusaDoEstorno(m, doItem) is { } recusa) throw new InvalidOperationException(recusa);

            var devolve = m.Delta < 0;
            if (devolve && string.IsNullOrWhiteSpace(m.Lote)
                && await _repo.ObterItemEstoqueAsync(m.ItemEstoqueId, ct) is { } item && ExigeLoteNaEntrada(item))
                throw new InvalidOperationException("Este movimento foi lançado sem lote, e o item pede lote para voltar à prateleira. Use Contar estoque e informe o lote.");
            return await MovimentarAsync(new MovimentoEstoque
            {
                ItemEstoqueId = m.ItemEstoqueId,
                Tipo = TipoMovimentoEstoque.Ajuste,
                AjusteParaCima = devolve,
                Quantidade = m.Quantidade,
                Data = DateOnly.FromDateTime(DateTime.Today),
                Lote = m.Lote,
                // Volta pelo custo com que saiu: com a prateleira zerada, o custo médio do momento é nulo.
                CustoUnitario = m.CustoUnitario,
                // O que volta à prateleira volta com a validade do lote de onde saiu.
                Validade = devolve
                    ? doItem.Where(x => x.Delta > 0 && x.Validade is not null && Limpar(x.Lote) == Limpar(m.Lote))
                        .OrderBy(x => x.Validade).Select(x => x.Validade).FirstOrDefault()
                    : null,
                Observacao = $"{TelaDoEstoque.InicioDoEstorno(m.Id)} {motivo.Trim()}"
            }, operador, ct);
        }, ct);

    private static string Cortar(string texto, int limite) => texto.Length <= limite ? texto : texto[..limite];
}
