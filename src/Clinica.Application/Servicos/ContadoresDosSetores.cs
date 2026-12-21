using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;

namespace Clinica.Application.Servicos;

/// <summary>
/// O número ao lado de cada setor do Gerente v2 (dez/2026, #108, etapa B item 5). Regra fixa, sem IA:
/// cada contador reusa a regra que JÁ decide a pendência noutra tela, e nenhum prazo novo nasce aqui.
/// <list type="bullet">
/// <item><b>Guias</b> ("guias paradas"): o código aberto cujo prazo da rodada venceu (data prevista +
/// intervalo da rodada, padrão 10 dias, com a carência da ativação), a glosa com recurso que aperta
/// (amarela ou vermelha) e a consulta a vencer na janela do alerta. A soma é a de
/// <see cref="PendenciaService.TotalParaBadge"/>. Não conformidade NÃO conta: ela está documentada.</item>
/// <item><b>Convênios</b> ("preço ou prazo faltando"): os pares convênio × tipo sem preço vigente
/// (<see cref="AvisosDePrecoDoConvenio"/>) e as operadoras com guia no mês e sem prazo de pagamento —
/// os MESMOS avisos da Previsão. Guia não conta aqui.</item>
/// <item><b>Entradas</b> e <b>Saídas</b>: a conta a receber e a conta a pagar VENCIDAS — a regra é a do
/// próprio lançamento (<c>LancamentoFinanceiro.EstaVencido</c>: prevista, vencimento antes de hoje), a
/// mesma que pinta a linha em A receber e A pagar. Vence hoje ainda não é atraso.</item>
/// <item><b>Estoque</b>: o item ativo no mínimo ou abaixo dele (<c>SaldoItemEstoque.AbaixoDoMinimo</c>)
/// e o lote com saldo e validade JÁ vencida. O lote que vence nos próximos 60 dias é aviso da aba
/// Validades, não pendência: não conta.</item>
/// </list>
/// "Lote enviado sem retorno" e "guia baixada fora de lote" não têm regra de prazo no sistema, e por
/// isso não entram: inventar o prazo seria uma garantia aparente.
/// </summary>
public sealed class ContadoresDosSetoresService(
    PendenciaService pendencias, ParametrosService parametros, PrevisaoDeRecebimentoService previsao,
    ContasService contas, EstoqueService estoque, ILeituraParalela? paralela = null)
{
    /// <summary>A chave do setor Guias no mapa v2 (<c>NavegacaoGerenteV2.Mapa</c>; o teste do mapa confere).</summary>
    public const string SetorGuias = "v2-guias";

    /// <summary>A chave do setor Convênios no mapa v2.</summary>
    public const string SetorConvenios = "v2-convenios";

    /// <summary>As chaves de Entradas, Saídas e Estoque no mapa v2.</summary>
    public const string SetorEntradas = "v2-entradas", SetorSaidas = "v2-saidas", SetorEstoque = "v2-estoque";

    /// <summary>Todos os setores que podem ter contador (o teste do mapa confere que cada um existe).</summary>
    public static readonly IReadOnlyList<string> Setores = [SetorEntradas, SetorSaidas, SetorGuias, SetorConvenios, SetorEstoque];

    /// <summary>
    /// Lê os contadores. São quatro blocos independentes (guias, convênios, contas, estoque), ~12 idas ao
    /// banco na abertura do Gerente e a cada cinco minutos de troca de tela. Com <see cref="ILeituraParalela"/>
    /// (o app) cada bloco corre no seu escopo e a espera é a do bloco mais lento; sem ela (os testes), em
    /// FILA no mesmo repositório. O resultado é o mesmo (<c>LeiturasDaGestaoTests</c> compara as duas formas).
    /// Setor sem nada a resolver fica fora do dicionário.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> LerAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var lerGuias = Antecipar(s => s.GuiasParadasAsync(hoje, ct));
        var lerConvenios = Antecipar(s => s.ConveniosAsync(hoje, ct));
        var lerContas = Antecipar(s => s.ContasVencidasAsync(hoje, ct));
        var lerEstoque = Antecipar(s => s.EstoqueAsync(hoje, ct));

        var guias = await lerGuias();
        var convenios = await lerConvenios();
        var (aReceber, aPagar) = await lerContas();
        var repor = await lerEstoque();
        return Montar(guias, convenios, aReceber, aPagar, repor);
    }

    /// <summary>
    /// Com <see cref="ILeituraParalela"/> a leitura do bloco COMEÇA agora, num escopo próprio (o serviço é
    /// resolvido de novo lá dentro), e só é esperada na vez dele; sem ela, roda na vez do bloco, em fila.
    /// </summary>
    private Func<Task<T>> Antecipar<T>(Func<ContadoresDosSetoresService, Task<T>> leitura)
    {
        if (paralela is null) return () => leitura(this);
        var tarefa = paralela.LerAsync(leitura);
        // A falha é de quem espera o bloco; isto só evita exceção "não observada" se um bloco anterior falhar.
        _ = tarefa.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return () => tarefa;
    }

    private async Task<int> GuiasParadasAsync(DateOnly hoje, CancellationToken ct)
    {
        var prazo = await parametros.ObterIntervaloRodadaPendenciasAsync(ct);
        var ativacao = await parametros.ObterInicioRodadaPrazoAsync(ct);
        var paradas = await pendencias.CodigosVencidosParaDecisaoAsync(hoje, prazo, ativacao, ct);
        var consultas = await pendencias.ConsultasAVencerAsync(hoje, ct);
        var recursos = await pendencias.GlosasARecorrerAsync(hoje, ct);
        return PendenciaService.TotalParaBadge(paradas.Count, consultas.Count, recursos.Select(r => r.Urgencia));
    }

    // Os MESMOS avisos da Previsão, sem ler o dinheiro de cada guia: o contador só precisa dos convênios atendidos.
    private async Task<int> ConveniosAsync(DateOnly hoje, CancellationToken ct)
        => ContarConvenios(await previsao.AvisosDoMesAsync(hoje, ct));

    // A MESMA regra de A receber e A pagar (ContasService.VencidasAsync), contada no banco.
    private async Task<(int AReceber, int APagar)> ContasVencidasAsync(DateOnly hoje, CancellationToken ct)
    {
        var vencidas = await contas.ContarVencidasAsync(hoje, ct);
        return (vencidas.GetValueOrDefault(Clinica.Domain.Entities.TipoLancamento.Entrada),
            vencidas.GetValueOrDefault(Clinica.Domain.Entities.TipoLancamento.Saida));
    }

    private async Task<int> EstoqueAsync(DateOnly hoje, CancellationToken ct)
    {
        var repor = (await estoque.AbaixoDoMinimoAsync(ct)).Count;
        var lotesVencidos = (await estoque.ValidadesAsync(hoje, ct: ct)).Count(v => v.Vencido(hoje));
        return repor + lotesVencidos;
    }

    /// <summary>
    /// Preço faltando (um por convênio × tipo) mais operadora sem prazo: a conta de
    /// <see cref="AvisosDaPrevisao.Pendencias"/>, a mesma da frase da Previsão por convênio e faixa (D45).
    /// </summary>
    public static int ContarConvenios(AvisosDaPrevisao avisos) => avisos.Pendencias;

    /// <summary>Só entra o setor que tem algo a resolver: contador zero não aparece.</summary>
    public static IReadOnlyDictionary<string, int> Montar(int guias, int convenios, int entradas = 0, int saidas = 0, int estoque = 0)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        if (entradas > 0) d[SetorEntradas] = entradas;
        if (saidas > 0) d[SetorSaidas] = saidas;
        if (guias > 0) d[SetorGuias] = guias;
        if (convenios > 0) d[SetorConvenios] = convenios;
        if (estoque > 0) d[SetorEstoque] = estoque;
        return d;
    }

    /// <summary>O texto do contador: nada quando zero; "99+" acima de 99.</summary>
    public static string? Rotulo(int n) => n <= 0 ? null : n > 99 ? "99+" : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// O número do GRUPO: a soma dos setores dele (com o teto de "99+"). Um contador que não é número
    /// (o "!" de falha, o "…" de leitura) não entra na soma; se só houver desses, vale o primeiro.
    /// </summary>
    public static string? SomaDoGrupo(IEnumerable<string?> contadores)
    {
        var lista = contadores.Where(c => !string.IsNullOrEmpty(c)).ToList();
        if (lista.Count == 0) return null;
        var soma = 0;
        var algumNumero = false;
        foreach (var c in lista)
        {
            if (c == "99+") { soma += 100; algumNumero = true; }
            else if (int.TryParse(c, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n))
            { soma += n; algumNumero = true; }
        }
        return algumNumero ? Rotulo(soma) : lista[0];
    }
}
