using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Um atendimento de convênio REALIZADO (a presença foi confirmada), com o que ele vale pela
/// TABELA de preço — não pelo que a baixa da guia ou o caixa mostram.
///
/// <paramref name="CodigoIds"/> são as guias do atendimento: aqui só servem para ligar o
/// dinheiro recebido ao atendimento que o gerou. Nenhuma contagem daqui depende da guia.
/// </summary>
public sealed record AtendimentoDeConvenio(
    int AtendimentoId,
    DateOnly Data,
    string ConvenioChave,
    IReadOnlyList<int> CodigoIds,
    decimal ValorTabela,
    bool SemPreco,
    bool ComGlosa)
{
    /// <summary>
    /// As guias deste atendimento que não acharam preço na tabela — o que falta CADASTRAR
    /// (<see cref="ProducaoPorAtendimentoService.PrecosQueFaltam"/>). Vazia quando <see cref="SemPreco"/> é falso.
    /// </summary>
    public IReadOnlyList<(TipoCodigo Tipo, Especialidade? Especialidade)> TiposSemPreco { get; init; } = [];
}

/// <summary>
/// Um preço que falta na tabela de convênio: atendimentos REALIZADOS no período cuja guia daquele
/// tipo (e, na consulta, daquela especialidade) não achou preço vigente na data. É a lista do que
/// a direção precisa cadastrar para a previsão e a rentabilidade deixarem de ter "sem preço".
/// </summary>
public sealed record PrecoQueFalta(
    string ConvenioCodigo,
    string Convenio,
    TipoCodigo Tipo,
    Especialidade? Especialidade,
    int Atendimentos,
    DateOnly UltimoAtendimento,
    DateOnly PrimeiroAtendimento)
{
    public string Descricao => PrecosConvenioNaTela.Descricao(Tipo, Especialidade);
}

/// <summary>
/// A produção de um mês da Gestão: quantos atendimentos de convênio foram realizados e quanto
/// eles valem pela tabela. <paramref name="SemPreco"/> conta os atendimentos com alguma sessão
/// sem preço cadastrado — o valor deles NÃO entra em <paramref name="Valor"/>, e a tela diz isso.
/// </summary>
public sealed record ProducaoDoMes(
    int Ano,
    int Mes,
    string Rotulo,
    int Atendimentos,
    int SemPreco,
    decimal Valor)
{
    /// <summary>Atendimentos cujo valor está inteiro na tabela.</summary>
    public int ComPreco => Atendimentos - SemPreco;

    /// <summary>Média por atendimento com preço; null sem nenhum, que não é zero.</summary>
    public decimal? ValorMedio => ComPreco > 0 ? Math.Round(Valor / ComPreco, 2) : null;
}

/// <summary>
/// Produção de convênio pela ATENDIMENTO (gestão, dez/2026): a regra da Gestão é que
/// tudo se conta pelo atendimento e pelo preço da tabela (<see cref="PrecoConvenioService"/>),
/// nunca pela guia. A baixa é do portal do convênio; a guia só lembra de pedir ao paciente.
///
/// A tela de Produção do faturamento (<see cref="RelatorioService"/>) continua contando guias
/// baixadas; esta é a VARIANTE da Gestão e não a substitui.
/// </summary>
public sealed class ProducaoPorAtendimentoService
{
    private readonly IClinicaRepositorio _repo;
    private readonly PrecoConvenioService _precos;

    public ProducaoPorAtendimentoService(IClinicaRepositorio repo, PrecoConvenioService precos)
    {
        _repo = repo;
        _precos = precos;
    }

    /// <summary>
    /// A identidade do convênio: o código do catálogo, caindo na família para o paciente
    /// antigo que não tem código — a mesma resolução do resto do sistema.
    /// </summary>
    public static string ChaveDoConvenio(Paciente p) => p.ConvenioCodigo ?? p.Convenio.ToString();

    /// <summary>
    /// O atendimento entra na produção de convênio? Realizado (presença confirmada), não estornado,
    /// não particular (<see cref="SessaoParticular"/>) e com alguma sessão que conte (nem todas
    /// NaoAplicavel). A pergunta num lugar só: quem só CONTA (os avisos da Mesa, o "sem valor" do
    /// Resultado do mês) usa a mesma resposta que <see cref="DeConvenioAsync"/> valora.
    /// </summary>
    public static bool ContaComoConvenio(Atendimento a)
        => a.RealizadoEm is not null && a.EstornadoEm is null && a.Paciente is not null
           && !SessaoParticular.Eh(a.Paciente, a.Particular)
           && a.Codigos.Any(c => c.Status != StatusCodigo.NaoAplicavel);

    /// <summary>
    /// Os atendimentos de convênio realizados no período, pela data do ATENDIMENTO. Fica de
    /// fora o que não é realização de convênio: sem presença confirmada, estornado, atendido
    /// como particular ou sem nenhuma guia que conte (todas NaoAplicavel).
    /// </summary>
    public async Task<IReadOnlyList<AtendimentoDeConvenio>> LerAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => await DeConvenioAsync(await _repo.AtendimentosNoPeriodoAsync(inicio, fim, ct), ct);

    /// <summary>
    /// A mesma regra sobre atendimentos JÁ LIDOS (com códigos e paciente): quem precisa do valor de
    /// convênio ao lado de outra coisa — a meta de produção e a DRE (<see cref="ProducaoPeloAtendimento"/>) —
    /// não lê o mês duas vezes, e o número sai igual ao desta aba.
    /// </summary>
    public async Task<IReadOnlyList<AtendimentoDeConvenio>> DeConvenioAsync(
        IEnumerable<Atendimento> atendimentos, CancellationToken ct = default)
    {
        var resultado = new List<AtendimentoDeConvenio>();

        foreach (var a in atendimentos)
        {
            // Particular é a pergunta de SessaoParticular: a sessão marcada assim OU a ficha cujo
            // convênio não gera guia (o PARTICULAR do catálogo). Só olhar a marca deixava a ficha
            // particular com guia antiga contar como "convênio Particular, sem preço na tabela".
            if (!ContaComoConvenio(a)) continue;
            var codigos = a.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel).ToList();

            // Cada guia do atendimento tem o seu preço (consulta, preventivo…). Uma sem preço
            // na tabela deixa o atendimento marcado, sem inventar valor para ela.
            decimal valor = 0m;
            var semPreco = false;
            var tiposSemPreco = new List<(TipoCodigo, Especialidade?)>();
            foreach (var c in codigos)
            {
                // A MESMA chave que agrupa o convênio (ChaveDoConvenio): paciente sem código
                // gravado, só com o enum, tem preço pela tabela do enum e não fica "sem preço".
                var preco = await _precos.ResolverAsync(
                    ChaveDoConvenio(a.Paciente), c.Tipo, a.Data, a.EspecialidadeConsulta, ct);
                if (preco is null)
                {
                    semPreco = true;
                    // A especialidade só distingue a CONSULTA: é nela que o preço pode ser por especialidade.
                    var esp = c.Tipo is TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade ? a.EspecialidadeConsulta : null;
                    if (!tiposSemPreco.Contains((c.Tipo, esp))) tiposSemPreco.Add((c.Tipo, esp));
                }
                else valor += preco.Valor;
            }

            resultado.Add(new AtendimentoDeConvenio(
                a.Id,
                a.Data,
                ChaveDoConvenio(a.Paciente),
                codigos.Select(c => c.Id).ToList(),
                valor,
                semPreco,
                codigos.Any(c => c.Glosa != StatusGlosa.SemGlosa)) { TiposSemPreco = tiposSemPreco });
        }

        return resultado;
    }

    /// <summary>
    /// Produção dos últimos <paramref name="meses"/> meses, terminando no mês de
    /// <paramref name="referencia"/>, do mais antigo ao mais recente. Mês sem atendimento sai
    /// com zero — a tela mostra a ausência em vez de pular o mês.
    /// </summary>
    public async Task<IReadOnlyList<ProducaoDoMes>> ComparativoMensalAsync(
        DateOnly referencia, int meses = 6, CancellationToken ct = default)
    {
        meses = Math.Max(1, meses);
        var primeiro = new DateOnly(referencia.Year, referencia.Month, 1).AddMonths(-(meses - 1));
        var ultimoDia = new DateOnly(referencia.Year, referencia.Month, 1).AddMonths(1).AddDays(-1);

        var atendimentos = await LerAsync(primeiro, ultimoDia, ct);
        var porMes = atendimentos.GroupBy(a => (a.Data.Year, a.Data.Month))
            .ToDictionary(g => g.Key, g => g.ToList());

        var lista = new List<ProducaoDoMes>(meses);
        for (var i = 0; i < meses; i++)
        {
            var mes = primeiro.AddMonths(i);
            var doMes = porMes.GetValueOrDefault((mes.Year, mes.Month)) ?? [];
            lista.Add(new ProducaoDoMes(
                mes.Year,
                mes.Month,
                mes.ToDateTime(TimeOnly.MinValue).ToString("MMM/yyyy", PtBr),
                doMes.Count,
                doMes.Count(a => a.SemPreco),
                doMes.Sum(a => a.ValorTabela)));
        }

        return lista;
    }

    /// <summary>
    /// O que falta cadastrar na tabela de convênio, pelos atendimentos REALIZADOS do período: uma
    /// linha por convênio e tipo de guia (na consulta, também pela especialidade), com quantos
    /// atendimentos ficaram sem preço e o mais recente. Do que mais aparece para o que menos.
    /// </summary>
    public async Task<IReadOnlyList<PrecoQueFalta>> PrecosQueFaltamAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => PrecosQueFaltam(await LerAsync(inicio, fim, ct));

    /// <summary>A regra de agrupar, pura: o mesmo atendimento conta uma vez por tipo que lhe falta.</summary>
    public static IReadOnlyList<PrecoQueFalta> PrecosQueFaltam(IEnumerable<AtendimentoDeConvenio> atendimentos)
        => atendimentos
            .SelectMany(a => a.TiposSemPreco.Select(t => (a.ConvenioChave, t.Tipo, t.Especialidade, a.Data)))
            .GroupBy(x => (Chave: x.ConvenioChave.ToUpperInvariant(), x.Tipo, x.Especialidade))
            .Select(g => new PrecoQueFalta(
                g.First().ConvenioChave,
                CatalogoConvenios.Nome(g.First().ConvenioChave),
                g.Key.Tipo,
                g.Key.Especialidade,
                g.Count(),
                g.Max(x => x.Data),
                g.Min(x => x.Data)))
            .OrderByDescending(f => f.Atendimentos)
            .ThenBy(f => f.Convenio)
            .ThenBy(f => f.Descricao)
            .ToList();

    private static readonly System.Globalization.CultureInfo PtBr =
        System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
}
