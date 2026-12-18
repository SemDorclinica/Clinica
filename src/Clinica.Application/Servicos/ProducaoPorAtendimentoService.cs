using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;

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
    bool ComGlosa);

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
    /// Os atendimentos de convênio realizados no período, pela data do ATENDIMENTO. Fica de
    /// fora o que não é realização de convênio: sem presença confirmada, estornado, atendido
    /// como particular ou sem nenhuma guia que conte (todas NaoAplicavel).
    /// </summary>
    public async Task<IReadOnlyList<AtendimentoDeConvenio>> LerAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
    {
        var atendimentos = await _repo.AtendimentosNoPeriodoAsync(inicio, fim, ct);
        var resultado = new List<AtendimentoDeConvenio>();

        foreach (var a in atendimentos)
        {
            if (a.RealizadoEm is null || a.Particular || a.Paciente is null) continue;

            var codigos = a.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel).ToList();
            if (codigos.Count == 0) continue;

            // Cada guia do atendimento tem o seu preço (consulta, preventivo…). Uma sem preço
            // na tabela deixa o atendimento marcado, sem inventar valor para ela.
            decimal valor = 0m;
            var semPreco = false;
            foreach (var c in codigos)
            {
                // A MESMA chave que agrupa o convênio (ChaveDoConvenio): paciente sem código
                // gravado, só com o enum, tem preço pela tabela do enum e não fica "sem preço".
                var preco = await _precos.ResolverAsync(
                    ChaveDoConvenio(a.Paciente), c.Tipo, a.Data, a.EspecialidadeConsulta, ct);
                if (preco is null) semPreco = true;
                else valor += preco.Valor;
            }

            resultado.Add(new AtendimentoDeConvenio(
                a.Id,
                a.Data,
                ChaveDoConvenio(a.Paciente),
                codigos.Select(c => c.Id).ToList(),
                valor,
                semPreco,
                codigos.Any(c => c.Glosa != StatusGlosa.SemGlosa)));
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

    private static readonly System.Globalization.CultureInfo PtBr =
        System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
}
