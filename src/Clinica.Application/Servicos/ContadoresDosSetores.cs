using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;

namespace Clinica.Application.Servicos;

/// <summary>
/// O número ao lado de cada setor do Gerente v2 (dez/2026, #108, etapa B item 5). Regra fixa, sem IA:
/// cada contador reusa a regra que JÁ decide a pendência noutra tela, e nenhum prazo novo nasce aqui.
/// <list type="bullet">
/// <item><b>Convênios</b> ("preço ou prazo faltando"): os pares convênio × tipo sem preço vigente
/// (<see cref="AvisosDePrecoDoConvenio"/>) e as operadoras atendidas no mês e sem prazo de pagamento —
/// os MESMOS avisos da Previsão. Guia não conta aqui.</item>
/// <item><b>Contas a pagar/receber</b>: a conta a receber e a conta a pagar VENCIDAS, somadas. A regra é a
/// do próprio lançamento (<c>LancamentoFinanceiro.EstaVencido</c>: prevista, vencimento antes de hoje), a
/// mesma que pinta a linha na aba Em aberto. Vence hoje ainda não é atraso. Até 21/12/2026 eram dois setores
/// (Entradas e Saídas), cada um com o seu lado; Quem me deve, o Caixa do dia e as taxas nunca contaram aqui.</item>
/// <item><b>Estoque</b>: o item ativo no mínimo ou abaixo dele (<c>SaldoItemEstoque.AbaixoDoMinimo</c>)
/// e o lote com saldo e validade JÁ vencida. O lote que vence nos próximos 60 dias é aviso da aba
/// Validades, não pendência: não conta.</item>
/// </list>
/// O contador de guias paradas saiu com o setor Guias (21/12/2026, Lucas: "Guias não é baseamento para
/// nada"): o faturamento TISS e as pendências dele moram no app Faturamento.
/// </summary>
public sealed class ContadoresDosSetoresService(
    PrevisaoDeRecebimentoService previsao, ContasService contas, EstoqueService estoque, ILeituraParalela? paralela = null)
{
    /// <summary>A chave do setor Convênios no mapa v2 (<c>NavegacaoGerenteV2.Mapa</c>; o teste do mapa confere).</summary>
    public const string SetorConvenios = "v2-convenios";

    /// <summary>As chaves de Contas a pagar/receber e de Estoque no mapa v2.</summary>
    public const string SetorContas = "v2-contas", SetorEstoque = "v2-estoque";

    /// <summary>Todos os setores que podem ter contador (o teste do mapa confere que cada um existe).</summary>
    public static readonly IReadOnlyList<string> Setores = [SetorContas, SetorConvenios, SetorEstoque];

    /// <summary>
    /// Lê os contadores. São três blocos independentes (convênios, contas, estoque), poucas idas ao
    /// banco na abertura do Gerente e a cada cinco minutos de troca de tela. Com <see cref="ILeituraParalela"/>
    /// (o app) cada bloco corre no seu escopo e a espera é a do bloco mais lento; sem ela (os testes), em
    /// FILA no mesmo repositório. O resultado é o mesmo (<c>LeiturasDaGestaoTests</c> compara as duas formas).
    /// Setor sem nada a resolver fica fora do dicionário.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> LerAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var lerConvenios = Antecipar(s => s.ConveniosAsync(hoje, ct));
        var lerContas = Antecipar(s => s.ContasVencidasAsync(hoje, ct));
        var lerEstoque = Antecipar(s => s.EstoqueAsync(hoje, ct));

        var convenios = await lerConvenios();
        var (aReceber, aPagar) = await lerContas();
        var repor = await lerEstoque();
        return Montar(convenios, aReceber, aPagar, repor);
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

    // Os MESMOS avisos da Previsão, sem valorar os atendimentos: o contador só precisa dos convênios atendidos.
    private async Task<int> ConveniosAsync(DateOnly hoje, CancellationToken ct)
        => ContarConvenios(await previsao.AvisosDoMesAsync(hoje, ct));

    // A MESMA regra da aba Em aberto (ContasService.VencidasAsync), contada no banco.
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

    /// <summary>
    /// Só entra o setor que tem algo a resolver: contador zero não aparece. O setor Contas soma o que venceu a
    /// receber e o que venceu a pagar (as duas pedem ação na mesma aba).
    /// </summary>
    public static IReadOnlyDictionary<string, int> Montar(int convenios, int aReceber = 0, int aPagar = 0, int estoque = 0)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        var contas = Math.Max(aReceber, 0) + Math.Max(aPagar, 0);
        if (contas > 0) d[SetorContas] = contas;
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
