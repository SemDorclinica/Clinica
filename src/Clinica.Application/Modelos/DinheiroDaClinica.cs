using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>De quem é a conta: as pílulas da lista (os quatro primeiros entram, os quatro últimos saem).</summary>
public enum GrupoDaConta { Pacientes, Convenios, Cartao, OutrosAReceber, Fornecedores, Profissionais, Fixas, OutrosAPagar }

/// <summary>
/// O que há por trás de uma linha de convênio: um convênio e um mês de atendimento. O valor é o dos atendimentos pela
/// tabela (<see cref="LinhaDoDemonstrativo"/>, a mesma conta dos Demonstrativos, da Previsão e da Mesa).
/// <see cref="Lancadas"/> são as contas a receber que alguém lançou para o mesmo convênio e mês: elas aparecem no detalhe
/// e NÃO somam, porque a mesma sessão já está nos atendimentos.
/// </summary>
public sealed record ConvenioNoMes(
    string Codigo, DateOnly Mes,
    IReadOnlyList<AtendimentoNoDemonstrativo> Atendimentos,
    IReadOnlyList<PagamentoDoConvenio> Pagamentos,
    IReadOnlyList<GlosaDoConvenioNoMes> Glosas,
    IReadOnlyList<LancamentoFinanceiro> Lancadas)
{
    public string Nome => CatalogoConvenios.NomeOuCodigo(Codigo);
    public int SemPreco => Atendimentos.Count(a => a.SemPreco);
}

/// <summary>
/// UMA conta em aberto, do jeito que a Gestão enxerga: quem, o quê, quando, quanto vale, quanto já entrou (ou já foi
/// pago) e quanto falta. Pode ser um lançamento previsto, o convênio de um mês ou um depósito da maquininha; a tela não
/// precisa saber qual para desenhar a linha.
/// </summary>
public sealed record ContaDaClinica(
    string Chave, TipoLancamento Tipo, GrupoDaConta Grupo, string Quem, string OQue, DateOnly? Vence,
    decimal Valor, decimal JaPago, decimal Falta)
{
    public LancamentoFinanceiro? Lancamento { get; init; }
    public ConvenioNoMes? Convenio { get; init; }
    public DepositoEsperado? Deposito { get; init; }
    /// <summary>O que a clínica aceitou não receber desta conta (só convênio).</summary>
    public decimal Glosa { get; init; }

    /// <summary>
    /// Venceu e ainda falta. O convênio que já pagou uma parte não está "atrasado": ele pagou a menos, e a pergunta é
    /// outra (<see cref="PagouAMenos"/>).
    /// </summary>
    public bool Atrasada(DateOnly hoje) => Falta > 0m && !PagouAMenos && Vence is { } v && v < hoje;

    /// <summary>
    /// Convênio sem prazo cadastrado num mês que ainda não acabou: o pagamento parcial não é diferença, porque ninguém
    /// disse até quando ele paga (<see cref="ConveniosAReceberNaTela.AindaSemPrazo"/>).
    /// </summary>
    public bool AindaSemPrazo { get; init; }

    /// <summary>O depósito da maquininha com data prevista ainda por chegar: "Caiu" é possível, mas não é o esperado.</summary>
    public bool DepositoFuturo(DateOnly hoje) => Deposito is { } d && d.Previsao > hoje;

    /// <summary>O convênio pagou, mas menos do que os atendimentos valem pela tabela.</summary>
    public bool PagouAMenos => !AindaSemPrazo && Convenio is not null && JaPago > 0m && Falta > DemonstrativosDoMes.Tolerancia;

    /// <summary>De 0 a 1: quanto da conta já foi resolvido.</summary>
    public double Fracao => Valor > 0m ? Math.Clamp((double)((JaPago + Glosa) / Valor), 0, 1) : 0;
}

/// <summary>A conta fixa que ainda vai nascer dentro do período (o molde promete, ninguém gerou).</summary>
public sealed record FixaPorVir(TipoLancamento Tipo, string Descricao, DateOnly Vence, decimal Valor)
{
    /// <summary>"todo mês", "a cada 3 meses": de quanto em quanto tempo o molde promete a conta.</summary>
    public string? Periodicidade { get; init; }
}

/// <summary>Uma barra do gráfico: um dia (até 7 dias) ou uma semana.</summary>
public sealed record FaixaDoFluxo(DateOnly De, DateOnly Ate, decimal Entra, decimal Sai);

/// <summary>
/// O que entra e o que sai de hoje até <paramref name="Ate"/>. É fluxo: não há saldo, nem conta de banco, nem soma dos
/// dois lados. O que a clínica já devia ter pago conta como saída de hoje (vai sair assim que pagar); o que já deviam ter
/// pago à clínica fica FORA da entrada e aparece à parte, em <see cref="AtrasadoAReceber"/>: contar com ele seria
/// prometer dinheiro atrasado.
/// </summary>
public sealed record FluxoDosProximosDias(
    DateOnly De, DateOnly Ate,
    decimal EntraDePacientes, decimal EntraDeConvenios, decimal EntraDeCartao, decimal EntraDeOutros,
    decimal SaiVencido, decimal SaiAVencer,
    decimal AtrasadoAReceber, decimal ConvenioSemPrazo,
    IReadOnlyList<FaixaDoFluxo> Faixas)
{
    public decimal Entra => EntraDePacientes + EntraDeConvenios + EntraDeCartao + EntraDeOutros;
    public decimal Sai => SaiVencido + SaiAVencer;
}

/// <summary>O que já se moveu hoje. A venda no cartão só conta quando o depósito cai.</summary>
public sealed record MovimentoDeHoje(decimal Entrou, decimal Saiu, decimal AindaEntra, decimal AindaSai);

public enum TipoDeAcao { Pagar, ResolverDiferenca, FecharMes, InformarPrazo, VerContas }

/// <summary>Uma linha do "Pede você": o que é, quanto é e o verbo do botão.</summary>
public sealed record AcaoDoDinheiro(TipoDeAcao Tipo, string Titulo, string Detalhe, decimal? Valor, string Verbo, bool Urgente)
{
    public ContaDaClinica? Conta { get; init; }
}

/// <summary>Quem deve à clínica: o paciente (ou o convênio), quantas contas e desde quando.</summary>
public sealed record QuemDeve(string Nome, int Contas, decimal Total, DateOnly DesdeQuando, ContaDaClinica Primeira);

/// <summary>Tudo o que está em aberto, dos dois lados, lido de uma vez.</summary>
public sealed record DinheiroEmAberto(DateOnly Hoje, IReadOnlyList<ContaDaClinica> Contas, IReadOnlyList<FixaPorVir> FixasPorVir);

/// <summary>A aba Hoje inteira.</summary>
public sealed record DinheiroDeHoje(
    DinheiroEmAberto Aberto, FluxoDosProximosDias Fluxo, MovimentoDeHoje Movimento,
    IReadOnlyList<QuemDeve> PacientesAtrasados, IReadOnlyList<ContaDaClinica> ConveniosAtrasados, IReadOnlyList<ContaDaClinica> CartaoAtrasado,
    IReadOnlyList<AcaoDoDinheiro> PedeVoce);

/// <summary>O que o "⋯" de uma conta faz, além do botão da linha.</summary>
public enum AcaoNaConta { VerDetalhe, OutroPagamento, MarcarGlosa, Adiar, Historico, Cancelar }

/// <summary>Quais itens o "⋯" mostra para cada tipo de conta.</summary>
public static class MenuDaConta
{
    public const string SemAcesso = "Seu acesso não permite mexer nas contas.";

    public static IReadOnlyList<ItemDeMenu<AcaoNaConta>> Itens(ContaDaClinica c, bool podeEditar)
    {
        var motivo = podeEditar ? null : SemAcesso;
        var itens = new List<ItemDeMenu<AcaoNaConta>> { new(AcaoNaConta.VerDetalhe, "Ver detalhes", "lista") };
        if (c.Convenio is not null)
        {
            if (c.PagouAMenos) itens.Add(new(AcaoNaConta.OutroPagamento, "Registrar outro pagamento", "entrada", motivo));
            if (c.Falta > 0m) itens.Add(new(AcaoNaConta.MarcarGlosa, "Marcar glosa…", "percentual", motivo));
        }
        else if (c.Lancamento is not null)
        {
            itens.Add(new(AcaoNaConta.Adiar, "Adiar 7 dias", "relogio", motivo));
            itens.Add(new(AcaoNaConta.Historico, "Histórico da conta", "historico"));
            itens.Add(new(AcaoNaConta.Cancelar, "Cancelar conta…", "cancelar", motivo, Perigo: true, GrupoNovo: true));
        }
        return itens;
    }
}

/// <summary>
/// As regras do dinheiro da Gestão, puras (sem banco e sem tela). Quem lê o banco é o <see cref="ResumoDoDinheiro"/>.
/// </summary>
public static class DinheiroDaClinica
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Quantos meses de atendimento de convênio a lista olha: o atual e os onze anteriores, como em Convênios › A receber.</summary>
    public const int MesesDeConvenio = 12;

    /// <summary>Quantas linhas do mesmo tipo o "Pede você" mostra antes de virar "Mais N contas".</summary>
    public const int MaximoPorTipoDeAcao = 5;

    public static readonly IReadOnlyList<GrupoDaConta> GruposAReceber =
        [GrupoDaConta.Pacientes, GrupoDaConta.Convenios, GrupoDaConta.Cartao, GrupoDaConta.OutrosAReceber];
    public static readonly IReadOnlyList<GrupoDaConta> GruposAPagar =
        [GrupoDaConta.Fornecedores, GrupoDaConta.Profissionais, GrupoDaConta.Fixas, GrupoDaConta.OutrosAPagar];

    public static string Rotulo(GrupoDaConta g) => g switch
    {
        GrupoDaConta.Pacientes => "Pacientes",
        GrupoDaConta.Convenios => "Convênios",
        GrupoDaConta.Cartao => "Cartão",
        GrupoDaConta.Fornecedores => "Fornecedores",
        GrupoDaConta.Profissionais => "Profissionais",
        GrupoDaConta.Fixas => "Fixas",
        _ => "Outros"
    };

    // ---------------- Montagem ----------------

    /// <param name="hoje">O dia da leitura.</param>
    /// <param name="previstas">Os lançamentos previstos, com e sem vencimento.</param>
    /// <param name="convenios">Os meses de convênio com atendimento ou pagamento.</param>
    /// <param name="glosas">As glosas que valem, dos mesmos meses.</param>
    /// <param name="depositos">Os depósitos da maquininha que ainda não caíram.</param>
    /// <param name="prazos">O prazo de pagamento de cada convênio.</param>
    /// <param name="deRepasse">Quais dos lançamentos são repasse a profissional.</param>
    public static IReadOnlyList<ContaDaClinica> Montar(
        DateOnly hoje,
        IReadOnlyList<LancamentoFinanceiro> previstas,
        IReadOnlyList<(DateOnly Mes, LinhaDoDemonstrativo Linha)> convenios,
        IReadOnlyList<GlosaDoConvenioNoMes> glosas,
        IReadOnlyList<DepositoEsperado> depositos,
        IReadOnlyDictionary<string, PrazoDePagamento> prazos,
        IReadOnlySet<int> deRepasse)
    {
        var contas = new List<ContaDaClinica>();

        // Convênio: uma linha por convênio e mês, pelos atendimentos. A conta lançada do mesmo convênio e mês vai para
        // o detalhe; a que não tem mês correspondente continua sendo dinheiro a receber e ganha a própria linha.
        var doConvenio = previstas.Where(EhDeConvenio)
            .GroupBy(l => (Codigo: Normal(ContasDaTela.ConvenioDaConta(l) ?? "Convênio"), Mes: Mes(l.Data)))
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (mes, linha) in convenios)
        {
            doConvenio.Remove((Normal(linha.ConvenioCodigo), Mes(mes)), out var lancadas);
            if (linha.Atendimentos.Count == 0)
            {
                // Só pagamento, sem atendimento no mês: não há o que faltar, e as lançadas seguem com linha própria.
                if (lancadas is not null) doConvenio[(Normal(linha.ConvenioCodigo), Mes(mes))] = lancadas;
                continue;
            }
            var minhas = glosas.Where(g => g.Mes == Mes(mes) && Normal(g.ConvenioCodigo) == Normal(linha.ConvenioCodigo)).ToList();
            contas.Add(DoConvenio(new ConvenioNoMes(linha.ConvenioCodigo, Mes(mes), linha.Atendimentos, linha.Pagamentos, minhas,
                lancadas ?? []), prazos.GetValueOrDefault(linha.ConvenioCodigo), hoje));
        }
        foreach (var ((codigo, mes), lancadas) in doConvenio)
            contas.AddRange(DasLancadas(codigo, mes, lancadas));

        foreach (var l in previstas.Where(l => !EhDeConvenio(l)))
            contas.Add(DoLancamento(l, previstas, deRepasse));

        contas.AddRange(depositos.Select(d => DoDeposito(d)));

        return Ordenar(contas.Where(EmAberto));
    }

    /// <summary>
    /// O que segue na lista: falta dinheiro (a diferença de centavos do convênio não conta) ou o convênio tem
    /// atendimento sem preço e ainda não pagou nada — não dá para dizer quanto falta, e sumir com ele esconderia a conta.
    /// </summary>
    public static bool EmAberto(ContaDaClinica c) => c.Convenio is { } x
        ? c.Falta > DemonstrativosDoMes.Tolerancia || (c.JaPago <= 0m && c.Glosa <= 0m && x.SemPreco > 0)
        : c.Falta > 0m;

    /// <summary>
    /// Dinheiro que o CONVÊNIO deve. A conta de um paciente que só leva o convênio dele no cadastro (a coparticipação, a
    /// sessão particular) é do paciente: escondê-la atrás do mês do convênio sumiria com ela.
    /// </summary>
    public static bool EhDeConvenio(LancamentoFinanceiro l)
        => ContasDaTela.EhDeConvenio(l) || (l.Tipo == TipoLancamento.Entrada && l.PacienteId is null && EntradaDoMes.EhDeConvenio(l));

    private static string Normal(string codigo) => codigo.Trim().ToUpperInvariant();
    private static DateOnly Mes(DateOnly d) => new(d.Year, d.Month, 1);

    public static ContaDaClinica DoConvenio(ConvenioNoMes c, PrazoDePagamento? prazo, DateOnly hoje)
    {
        var valor = c.Atendimentos.Sum(a => a.Previsto);
        var pago = c.Atendimentos.Sum(a => a.RecebidoVinculado) + c.Pagamentos.Sum(p => p.Valor);
        var glosa = c.Glosas.Sum(g => g.Valor);
        // O prazo conta do último atendimento possível do mês: a cobrança do mês só está inteira quando ele acaba.
        var vence = PrevisaoDeRecebimentoDoMes.RecebimentoPrevisto(c.Mes.AddMonths(1).AddDays(-1), prazo);
        return new ContaDaClinica($"convenio:{Normal(c.Codigo)}:{c.Mes:yyyy-MM}", TipoLancamento.Entrada, GrupoDaConta.Convenios,
            c.Nome, $"{MesPorExtenso(c.Mes)} · {Atendimentos(c.Atendimentos.Count)}", vence,
            valor, pago, Math.Max(0m, valor - pago - glosa))
        {
            Convenio = c, Glosa = glosa, AindaSemPrazo = ConveniosAReceberNaTela.AindaSemPrazo(c.Mes, prazo, hoje)
        };
    }

    private static IEnumerable<ContaDaClinica> DasLancadas(string codigo, DateOnly mes, IReadOnlyList<LancamentoFinanceiro> lancadas)
        => lancadas.Select(l => new ContaDaClinica($"lancamento:{l.Id}", TipoLancamento.Entrada, GrupoDaConta.Convenios,
            ContasDaTela.NomeDoConvenio(l), $"{ContasDaTela.Descricao(l)} · {MesPorExtenso(mes)}", l.DataVencimento, l.Valor, 0m, l.Valor)
        {
            Lancamento = l
        });

    private static ContaDaClinica DoLancamento(LancamentoFinanceiro l, IReadOnlyList<LancamentoFinanceiro> previstas, IReadOnlySet<int> deRepasse)
    {
        // A conta que já teve baixa parcial: o saldo é um lançamento NOVO no mesmo grupo, com o valor original guardado.
        // Com mais de uma linha aberta no grupo (uma baixa estornada), cada linha vale o que ela é.
        var valor = l.Valor;
        if (l.GrupoObrigacao is { } grupo && l.ValorOriginalObrigacao is { } original && original > l.Valor
            && previstas.Count(p => p.GrupoObrigacao == grupo) == 1)
            valor = original;

        var descricao = ContasDaTela.Descricao(l);
        var quem = l.Contraparte ?? l.Paciente?.Nome;
        var grupoDaConta = l.Tipo == TipoLancamento.Entrada
            ? l.PacienteId is not null ? GrupoDaConta.Pacientes : GrupoDaConta.OutrosAReceber
            : deRepasse.Contains(l.Id) ? GrupoDaConta.Profissionais
            : ContasDaTela.DeContaFixa(l) ? GrupoDaConta.Fixas
            : string.IsNullOrWhiteSpace(l.Contraparte) ? GrupoDaConta.OutrosAPagar : GrupoDaConta.Fornecedores;
        return new ContaDaClinica($"lancamento:{l.Id}", l.Tipo, grupoDaConta,
            string.IsNullOrWhiteSpace(quem) ? descricao : quem.Trim(),
            string.IsNullOrWhiteSpace(quem) ? l.Categoria?.Nome ?? string.Empty : descricao,
            l.DataVencimento, valor, valor - l.Valor, l.Valor)
        {
            Lancamento = l
        };
    }

    // O "cai em 4 dias" é da coluna Situação: repetido aqui, a linha dizia a mesma coisa duas vezes.
    private static ContaDaClinica DoDeposito(DepositoEsperado d)
        => new($"deposito:{Normal(d.Adquirente)}:{d.Previsao:yyyy-MM-dd}", TipoLancamento.Entrada, GrupoDaConta.Cartao,
            d.Adquirente, RecebiveisNaTela.Vendas(d.Quantidade), d.Previsao, d.Liquido, 0m, d.Liquido)
        {
            Deposito = d
        };

    /// <summary>Do vencimento mais antigo para o mais novo; o que não tem data vai para o fim.</summary>
    public static IReadOnlyList<ContaDaClinica> Ordenar(IEnumerable<ContaDaClinica> contas) => contas
        .OrderBy(c => c.Vence ?? DateOnly.MaxValue)
        .ThenBy(c => c.Quem, StringComparer.Create(PtBr, ignoreCase: true))
        .ThenBy(c => c.Chave, StringComparer.Ordinal)
        .ToList();

    // ---------------- A lista (aba Contas) ----------------

    /// <summary>
    /// O recorte da lista: o lado, a pílula, a busca (quem, o quê, documento; sem diferença de acento nem maiúscula) e
    /// até quando vence. O atrasado e o que não tem data entram sempre: esconder a conta antiga seria esconder o problema.
    /// </summary>
    public static IReadOnlyList<ContaDaClinica> Filtrar(IEnumerable<ContaDaClinica> contas, TipoLancamento lado,
        GrupoDaConta? grupo = null, string? busca = null, DateOnly? ate = null)
    {
        var termo = SemAcento(busca);
        return contas.Where(c => c.Tipo == lado
                && (grupo is null || c.Grupo == grupo)
                && (ate is null || c.Vence is null || c.Vence <= ate)
                && (termo.Length == 0
                    || SemAcento(c.Quem).Contains(termo, StringComparison.Ordinal)
                    || SemAcento(c.OQue).Contains(termo, StringComparison.Ordinal)
                    || SemAcento(c.Lancamento?.DocumentoReferencia).Contains(termo, StringComparison.Ordinal)))
            .ToList();
    }

    private static string SemAcento(string? texto) => RecebiveisService.ChaveDaAdquirente(texto);

    /// <summary>A situação numa expressão curta e a cor dela. Perigo só para o que venceu; aviso para o que pede decisão.</summary>
    public static (string Texto, string Tom) Situacao(ContaDaClinica c, DateOnly hoje)
    {
        if (c.PagouAMenos) return ("Pagou a menos", "aviso");
        if (c.Convenio is { SemPreco: > 0 } && c.Falta <= DemonstrativosDoMes.Tolerancia) return ("Sem preço na tabela", "aviso");
        if (c.Vence is null) return (c.Convenio is not null ? "Sem prazo cadastrado" : "Sem vencimento", "neutro");
        var dias = c.Vence.Value.DayNumber - hoje.DayNumber;
        var texto = ContasDaTela.Prazo(dias);
        return (char.ToUpper(texto[0], PtBr) + texto[1..], dias < 0 ? "perigo" : dias == 0 ? "aviso" : "neutro");
    }

    /// <summary>O verbo do botão da linha.</summary>
    public static string Verbo(ContaDaClinica c) => c.Deposito is not null ? "Caiu" : c.PagouAMenos ? "Resolver" : c.Tipo == TipoLancamento.Saida ? "Pagar" : "Receber";

    /// <summary>
    /// A lista na ordem em que a pessoa a via: depois do "Adiar", a conta não pula para baixo do cursor (homologação
    /// 21/12/2026). O que é novo vai para o fim.
    /// </summary>
    public static IReadOnlyList<ContaDaClinica> ManterOrdem(IReadOnlyList<ContaDaClinica> contas, IReadOnlyList<string> chaves)
    {
        var posicao = chaves.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i, StringComparer.Ordinal);
        return contas.OrderBy(c => posicao.GetValueOrDefault(c.Chave, int.MaxValue)).ToList();
    }

    /// <summary>
    /// A mesma conta depois de reler: pela chave; e, na que teve baixa parcial, pelo saldo que nasceu dela (outro
    /// lançamento, mesma obrigação). Nula quando ela saiu da lista.
    /// </summary>
    public static ContaDaClinica? Reencontrar(IReadOnlyCollection<ContaDaClinica> contas, ContaDaClinica antes)
        => contas.FirstOrDefault(c => c.Chave == antes.Chave)
           ?? (antes.Lancamento is not { } l ? null
               : contas.FirstOrDefault(c => c.Lancamento is { } n
                   && (n.OrigemDesdobramentoId == l.Id || (l.GrupoObrigacao is { } g && n.GrupoObrigacao == g))));

    /// <summary>"12 contas · falta receber R$ 3.450,00 · 4 atrasadas, R$ 980,00".</summary>
    public static string Rodape(IReadOnlyList<ContaDaClinica> lista, TipoLancamento lado, DateOnly hoje)
    {
        if (lista.Count == 0) return lado == TipoLancamento.Entrada ? "Nada a receber neste recorte." : "Nada a pagar neste recorte.";
        var atrasadas = lista.Where(c => c.Atrasada(hoje)).ToList();
        var texto = $"{ContasDaTela.Quantas(lista.Count)} · falta {(lado == TipoLancamento.Entrada ? "receber" : "pagar")} {Reais(lista.Sum(c => c.Falta))}";
        return atrasadas.Count == 0 ? texto
            : $"{texto} · {(atrasadas.Count == 1 ? "1 atrasada" : $"{atrasadas.Count} atrasadas")}, {Reais(atrasadas.Sum(c => c.Falta))}";
    }

    /// <summary>
    /// Os atendimentos sem preço na história do convênio. Quando algum deles tem parte do valor na soma, a frase diz que só
    /// a parte sem preço ficou de fora, a mesma regra de Convênios › A receber (D294). Nula quando todos têm preço.
    /// </summary>
    public static string? NotaDoSemPreco(ConvenioNoMes c) => c.SemPreco == 0 ? null
        : c.Atendimentos.Any(a => a.ParteSemPreco)
            ? $"{Atendimentos(c.SemPreco)} {(c.SemPreco == 1 ? "tem" : "têm")} parte sem preço, que não entrou na soma"
            : $"{Atendimentos(c.SemPreco)} {(c.SemPreco == 1 ? "está sem preço na tabela e não entrou na soma" : "estão sem preço na tabela e não entraram na soma")}";

    /// <summary>
    /// As contas lançadas que o mês do convênio já cobre: dizer quantas são e por que não somam. Nula sem nenhuma.
    /// </summary>
    public static string? NotaDasLancadas(ConvenioNoMes c) => c.Lancadas.Count == 0 ? null
        : $"{ContasDaTela.Quantas(c.Lancadas.Count)} de {Reais(c.Lancadas.Sum(l => l.Valor))} {(c.Lancadas.Count == 1 ? "lançada" : "lançadas")} para este mês. "
          + "Não somam aqui: o valor já vem dos atendimentos.";

    // ---------------- Os próximos dias (aba Hoje) ----------------

    public static FluxoDosProximosDias Fluxo(DinheiroEmAberto aberto, int dias)
    {
        dias = Math.Max(1, dias);
        var hoje = aberto.Hoje;
        var ate = hoje.AddDays(dias - 1);
        bool NoPeriodo(DateOnly? d) => d is { } x && x >= hoje && x <= ate;

        var entram = aberto.Contas.Where(c => c.Tipo == TipoLancamento.Entrada && NoPeriodo(c.Vence)).ToList();
        var saem = aberto.Contas.Where(c => c.Tipo == TipoLancamento.Saida && c.Vence is { } v && v <= ate).ToList();
        var fixas = aberto.FixasPorVir.Where(f => NoPeriodo(f.Vence)).ToList();
        decimal Entra(GrupoDaConta g) => entram.Where(c => c.Grupo == g).Sum(c => c.Falta);

        // Até uma semana, uma barra por dia; mais que isso, uma por semana (a última pode ser mais curta).
        var passo = dias <= 7 ? 1 : 7;
        var faixas = new List<FaixaDoFluxo>();
        for (var de = hoje; de <= ate; de = de.AddDays(passo))
        {
            var ultimo = de.AddDays(passo - 1);
            var fim = ultimo > ate ? ate : ultimo;
            var inicio = de; // a variável do laço muda: as somas abaixo leem uma cópia
            bool Nela(DateOnly d) => d >= inicio && d <= fim;
            faixas.Add(new FaixaDoFluxo(inicio, fim,
                entram.Where(c => Nela(c.Vence!.Value)).Sum(c => c.Falta)
                    + fixas.Where(x => x.Tipo == TipoLancamento.Entrada && Nela(x.Vence)).Sum(x => x.Valor),
                // O que já venceu sai assim que a clínica pagar: entra na primeira barra.
                saem.Where(c => Nela(c.Vence!.Value < hoje ? hoje : c.Vence.Value)).Sum(c => c.Falta)
                    + fixas.Where(x => x.Tipo == TipoLancamento.Saida && Nela(x.Vence)).Sum(x => x.Valor)));
        }

        return new FluxoDosProximosDias(hoje, ate,
            Entra(GrupoDaConta.Pacientes), Entra(GrupoDaConta.Convenios), Entra(GrupoDaConta.Cartao),
            Entra(GrupoDaConta.OutrosAReceber) + fixas.Where(x => x.Tipo == TipoLancamento.Entrada).Sum(x => x.Valor),
            saem.Where(c => c.Vence < hoje).Sum(c => c.Falta),
            saem.Where(c => c.Vence >= hoje).Sum(c => c.Falta) + fixas.Where(x => x.Tipo == TipoLancamento.Saida).Sum(x => x.Valor),
            aberto.Contas.Where(c => c.Tipo == TipoLancamento.Entrada && c.Atrasada(hoje)).Sum(c => c.Falta),
            aberto.Contas.Where(c => c.Convenio is not null && c.Vence is null).Sum(c => c.Falta),
            faixas);
    }

    /// <summary>
    /// O que já se moveu hoje e o que ainda vence hoje. A venda no cartão com previsão de depósito não entrou: conta o
    /// depósito, no dia em que cai.
    /// </summary>
    public static MovimentoDeHoje Movimento(DinheiroEmAberto aberto, IEnumerable<LancamentoFinanceiro> doDia, IEnumerable<DepositoConfirmado> caiuHoje)
    {
        var hoje = aberto.Hoje;
        var realizados = doDia.Where(l => l.Status == StatusLancamento.Realizado && (l.DataPagamento ?? l.Data) == hoje).ToList();
        return new MovimentoDeHoje(
            realizados.Where(l => l.Tipo == TipoLancamento.Entrada && l.PrevisaoRecebimento is null).Sum(l => l.Valor)
                + caiuHoje.Where(d => d.Creditado == hoje).Sum(d => d.Liquido),
            realizados.Where(l => l.Tipo == TipoLancamento.Saida).Sum(l => l.Valor),
            aberto.Contas.Where(c => c.Tipo == TipoLancamento.Entrada && c.Vence == hoje).Sum(c => c.Falta)
                + aberto.FixasPorVir.Where(f => f.Tipo == TipoLancamento.Entrada && f.Vence == hoje).Sum(f => f.Valor),
            aberto.Contas.Where(c => c.Tipo == TipoLancamento.Saida && c.Vence == hoje).Sum(c => c.Falta)
                + aberto.FixasPorVir.Where(f => f.Tipo == TipoLancamento.Saida && f.Vence == hoje).Sum(f => f.Valor));
    }

    /// <summary>Os pacientes com conta vencida, um por linha, do maior valor para o menor.</summary>
    public static IReadOnlyList<QuemDeve> PacientesQueDevem(DinheiroEmAberto aberto) => aberto.Contas
        .Where(c => c.Grupo == GrupoDaConta.Pacientes && c.Atrasada(aberto.Hoje))
        // Pela ficha: dois pacientes com o mesmo nome são duas pessoas.
        .GroupBy(c => c.Lancamento!.PacienteId)
        .Select(g => new QuemDeve(g.First().Lancamento!.Paciente?.Nome ?? g.First().Quem, g.Count(), g.Sum(c => c.Falta), g.Min(c => c.Vence!.Value),
            g.OrderBy(c => c.Vence).First()))
        .OrderByDescending(q => q.Total).ThenBy(q => q.DesdeQuando).ToList();

    /// <summary>
    /// O que pede ação hoje, do mais urgente para o menos: o que a clínica deve e já venceu, o que vence hoje, o convênio
    /// que pagou a menos, o mês anterior ainda aberto e o convênio sem prazo. Quem está atrasado com a clínica (paciente,
    /// convênio, cartão) não se repete aqui: tem o próprio quadro, com o próprio botão.
    /// </summary>
    public static IReadOnlyList<AcaoDoDinheiro> PedeVoce(DinheiroEmAberto aberto, DateOnly? mesParaFechar)
    {
        var hoje = aberto.Hoje;
        var acoes = new List<AcaoDoDinheiro>();

        void Juntar(IReadOnlyList<ContaDaClinica> contas, string oResto, Func<ContaDaClinica, AcaoDoDinheiro> como)
        {
            acoes.AddRange(contas.Take(MaximoPorTipoDeAcao).Select(como));
            if (contas.Count > MaximoPorTipoDeAcao)
            {
                var resto = contas.Skip(MaximoPorTipoDeAcao).ToList();
                acoes.Add(new AcaoDoDinheiro(TipoDeAcao.VerContas, $"Mais {resto.Count} {oResto}", "Todas estão na aba Contas",
                    resto.Sum(c => c.Falta), "Ver", false) { Conta = resto[0] });
            }
        }

        var aPagar = aberto.Contas.Where(c => c.Tipo == TipoLancamento.Saida && c.Vence is { } v && v <= hoje).ToList();
        Juntar(aPagar, "a pagar", c => new AcaoDoDinheiro(TipoDeAcao.Pagar, c.Quem,
            Junto(c.OQue, Situacao(c, hoje).Texto.ToLower(PtBr)), c.Falta, "Pagar", c.Atrasada(hoje)) { Conta = c });

        Juntar(aberto.Contas.Where(c => c.PagouAMenos).ToList(), "convênios que pagaram a menos",
            c => new AcaoDoDinheiro(TipoDeAcao.ResolverDiferenca, $"{c.Quem} pagou a menos",
                $"{MesPorExtenso(c.Convenio!.Mes)} · pagou {Reais(c.JaPago)} de {Reais(c.Valor)}", c.Falta, "Resolver", false) { Conta = c });

        if (mesParaFechar is { } mes)
            acoes.Add(new AcaoDoDinheiro(TipoDeAcao.FecharMes, $"{MesPorExtenso(mes)} ainda está aberto",
                "Confira e feche o mês para ninguém mudar o que já passou", null, "Fechar", false));

        var semPrazo = aberto.Contas.Where(c => c.Convenio is not null && c.Vence is null)
            .Select(c => c.Quem).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (semPrazo.Count > 0)
            acoes.Add(new AcaoDoDinheiro(TipoDeAcao.InformarPrazo,
                semPrazo.Count == 1 ? $"{semPrazo[0]} está sem prazo de pagamento" : $"{semPrazo.Count} convênios estão sem prazo de pagamento",
                semPrazo.Count == 1 ? "Sem o prazo, não dá para dizer quando o dinheiro entra" : string.Join(", ", semPrazo), null, "Informar prazo", false));
        return acoes;
    }

    // ---------------- Palavras ----------------

    /// <summary>"Novembro/2026".</summary>
    public static string MesPorExtenso(DateOnly mes)
    {
        var t = MesNaFrase(mes);
        return char.ToUpper(t[0], PtBr) + t[1..];
    }

    /// <summary>"novembro/2026", no meio da frase.</summary>
    public static string MesNaFrase(DateOnly mes) => mes.ToString("MMMM'/'yyyy", PtBr);

    public static string Atendimentos(int n) => n == 1 ? "1 atendimento" : $"{n.ToString(PtBr)} atendimentos";
    public static string Reais(decimal valor) => valor.ToString("C", PtBr);
    private static string Junto(params string?[] partes) => string.Join(" · ", partes.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>
    /// A linha honesta do recibo de uma conta paga em partes: "Valor da conta R$ 220,00 · pago neste recibo R$ 100,00 ·
    /// falta R$ 120,00". Nula no pagamento único que quita: aí o valor do recibo já diz tudo.
    /// </summary>
    public static string? LinhaDoRecibo(decimal valorDaConta, decimal pagoAqui, decimal outrosPagamentos, decimal falta)
    {
        if (valorDaConta <= pagoAqui) return null;
        var fim = falta > 0m ? $" · falta {Reais(falta)}"
            : pagoAqui + outrosPagamentos >= valorDaConta ? " · conta quitada" : null; // o resto cancelado não foi pago
        return $"Valor da conta {Reais(valorDaConta)} · pago neste recibo {Reais(pagoAqui)}"
               + (outrosPagamentos > 0m ? $" · outros pagamentos {Reais(outrosPagamentos)}" : null) + fim;
    }
}
