using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Um horário da agenda do mês, só com o que o demonstrativo lê (nunca a ficha inteira).</summary>
public sealed record HorarioDoDemonstrativo(
    DateTime DataHora,
    StatusAgendamento Status,
    ModalidadeAtendimento Modalidade,
    string? ModalidadeCodigo,
    bool Particular,
    Convenio Convenio,
    string? ConvenioCodigo);

/// <summary>Uma guia de uma sessão do mês: o tipo, a especialidade e se já tem baixa.</summary>
public sealed record GuiaDoDemonstrativo(TipoCodigo Tipo, Especialidade? Especialidade, StatusCodigo Status);

/// <summary>Uma sessão LANÇADA no mês (atendimento não estornado), com as guias dela.</summary>
public sealed record SessaoDoDemonstrativo(
    int AtendimentoId,
    DateOnly Data,
    ModalidadeAtendimento Modalidade,
    string? ModalidadeCodigo,
    bool Particular,
    Especialidade? EspecialidadeConsulta,
    Convenio Convenio,
    string? ConvenioCodigo,
    IReadOnlyList<GuiaDoDemonstrativo> Guias);

/// <summary>
/// Uma linha do demonstrativo: um convênio (ou o particular), ou o total.
///
/// Dois blocos que NÃO são o mesmo dinheiro em estágios, e por isso nunca se somam:
/// a AGENDA (o que foi marcado e o que dela se perdeu — valores ESTIMADOS) e a PRODUÇÃO
/// (as sessões lançadas, a preço de tabela — valor exato onde há preço cadastrado).
/// </summary>
/// <param name="Marcados">Horários do mês, em qualquer situação.</param>
/// <param name="Aconteceram">Horários realizados ou encerrados por uma sessão lançada por fora.</param>
/// <param name="SemDesfecho">Horários que já passaram e continuam "Agendado".</param>
/// <param name="PorAcontecer">Horários "Agendado" que ainda não chegaram.</param>
/// <param name="PerdaEstimada">Cancelados + faltas, pelo valor médio das sessões do mesmo convênio e procedimento.</param>
/// <param name="SemBase">Horários não realizados que ficaram SEM estimativa (nenhuma sessão comparável no mês).</param>
/// <param name="Sessoes">Sessões lançadas no mês (não estornadas).</param>
/// <param name="Produzido">Soma da tabela de preços das guias que a operadora paga (em aberto ou baixadas).</param>
/// <param name="ComGuia">A parte do produzido cujas guias já têm baixa.</param>
/// <param name="SemGuia">A parte do produzido cujas guias continuam em aberto.</param>
/// <param name="GuiasSemPreco">Guias sem preço cadastrado — ficaram FORA do produzido.</param>
/// <param name="Recebido">Entradas realizadas no caixa ligadas a estas sessões (quando quer que tenham entrado).</param>
public sealed record LinhaDoDemonstrativo(
    string Grupo,
    bool Particular,
    int Marcados,
    int Aconteceram,
    int Cancelados,
    int Faltas,
    int SemDesfecho,
    int PorAcontecer,
    decimal PerdaEstimada,
    decimal SemDesfechoEstimado,
    decimal PrevistoEstimado,
    int SemBase,
    int Sessoes,
    decimal Produzido,
    decimal ComGuia,
    decimal SemGuia,
    int GuiasSemPreco,
    decimal Recebido)
{
    /// <summary>Cancelados + faltas: o que a agenda perdeu.</summary>
    public int Perdidos => Cancelados + Faltas;
}

/// <summary>O demonstrativo de um mês: uma linha por convênio (maior produção primeiro) e o total.</summary>
public sealed record DemonstrativoDoMes(DateOnly Mes, IReadOnlyList<LinhaDoDemonstrativo> Linhas, LinhaDoDemonstrativo Total)
{
    /// <summary>Nem horário nem sessão no mês: a tela mostra o estado vazio, não uma tabela de zeros.</summary>
    public bool Vazio => Total.Marcados == 0 && Total.Sessoes == 0;
}

/// <summary>
/// DEMONSTRATIVO DO MÊS (dez/2026, pedido da direção: "hoje não temos como saber o quanto a
/// clínica faturou, recebeu, abateu com os cancelados").
///
/// Responde, por convênio, quatro perguntas que antes pediam planilha:
/// quanto a agenda do mês perdeu (cancelados, faltas, horários sem desfecho), quanto a clínica
/// PRODUZIU a preço de tabela, quanto disso já tem guia baixada e quanto entrou no caixa.
///
/// Quatro decisões:
///
/// 1. <b>A produção vem dos ATENDIMENTOS, a perda vem da AGENDA.</b> Sessão lançada por fora da
///    agenda é produção do mesmo jeito; contar pelos horários a deixaria de fora em silêncio.
/// 2. <b>Produzido é preço de TABELA, não receita.</b> É a decisão da direção de dez/2026 (a
///    receita nasce no atendimento, como nas clínicas maiores) e a tela diz isso por extenso: o
///    que a operadora vai pagar de fato só aparece em "Recebido". Guia dispensada ou justificada
///    como não conformidade não vale nada, e guia sem preço cadastrado fica FORA e é CONTADA —
///    somar só as que têm preço afirmaria um total menor com cara de exato.
/// 3. <b>O valor da agenda perdida é ESTIMATIVA</b>: a média do que as sessões do mesmo convênio
///    e procedimento valeram no mês (sem sessão igual, a média do convênio). Simular a regra de
///    cada paciente daria três idas ao banco por horário. Sem sessão comparável não há valor: o
///    horário entra só na contagem (<see cref="LinhaDoDemonstrativo.SemBase"/>).
/// 4. <b>Sessão particular não tem valor de tabela aqui</b> — o que ela vale é o que entrou no
///    caixa, e é isso que a linha "Particular" mostra.
///
/// Só leitura, SEQUENCIAL no mesmo repositório.
/// </summary>
public sealed class DemonstrativoDoMesService(IClinicaRepositorio repo, PrecoConvenioService precos)
{
    public const string GrupoParticular = "Particular";
    public const string GrupoTotal = "Total";

    public async Task<DemonstrativoDoMes> GerarAsync(DateOnly mes, DateTime agora, CancellationToken ct = default)
    {
        var inicio = new DateOnly(mes.Year, mes.Month, 1);
        var fim = inicio.AddMonths(1).AddDays(-1);

        var horarios = await repo.HorariosDoDemonstrativoAsync(
            inicio.ToDateTime(TimeOnly.MinValue), inicio.AddMonths(1).ToDateTime(TimeOnly.MinValue), ct);
        var sessoes = await repo.SessoesDoDemonstrativoAsync(inicio, fim, ct);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        var recebidos = (await repo.LancamentosDosAtendimentosAsync(sessoes.Select(s => s.AtendimentoId).ToList(), ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null)
            .GroupBy(l => l.AtendimentoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));

        return Montar(inicio, agora, horarios, sessoes, tabela, recebidos);
    }

    /// <summary>A conta inteira, pura: o serviço só busca os quatro conjuntos.</summary>
    public static DemonstrativoDoMes Montar(
        DateOnly mes,
        DateTime agora,
        IReadOnlyList<HorarioDoDemonstrativo> horarios,
        IReadOnlyList<SessaoDoDemonstrativo> sessoes,
        IReadOnlyList<PrecoConvenio> tabela,
        IReadOnlyDictionary<int, decimal> recebidos)
    {
        var grupos = new Dictionary<string, Acumulado>(StringComparer.OrdinalIgnoreCase);
        Acumulado Do(string nome, bool particular)
        {
            if (!grupos.TryGetValue(nome, out var g)) grupos[nome] = g = new Acumulado(nome, particular);
            return g;
        }

        // ---- Produção: as sessões lançadas ----
        // O valor de cada sessão COMPLETA (todas as guias com preço) alimenta a média que estima
        // a agenda perdida; a sessão com guia sem preço não entra na média — puxaria para baixo.
        var porProcedimento = new Dictionary<(string Grupo, string Modalidade), (decimal Soma, int N)>();
        var porGrupo = new Dictionary<string, (decimal Soma, int N)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sessoes)
        {
            var codigo = CodigoDoConvenio(s.ConvenioCodigo, s.Convenio);
            var particular = s.Particular || !CatalogoConvenios.GeraGuia(codigo);
            var g = Do(particular ? GrupoParticular : CatalogoConvenios.Nome(s.ConvenioCodigo, s.Convenio), particular);
            g.Sessoes++;
            g.Recebido += recebidos.GetValueOrDefault(s.AtendimentoId);
            if (particular) continue;

            var valorDaSessao = 0m;
            var completa = true;
            foreach (var guia in s.Guias.Where(c => c.Status is StatusCodigo.Aberto or StatusCodigo.Baixado))
            {
                var preco = PrecoConvenioService.Escolher(tabela, codigo, guia.Tipo, s.Data,
                    guia.Especialidade ?? s.EspecialidadeConsulta);
                if (preco is null)
                {
                    g.GuiasSemPreco++;
                    completa = false;
                    continue;
                }
                valorDaSessao += preco.Valor;
                g.Produzido += preco.Valor;
                if (guia.Status == StatusCodigo.Baixado) g.ComGuia += preco.Valor;
                else g.SemGuia += preco.Valor;
            }

            if (!completa || valorDaSessao <= 0m) continue;
            var chave = (g.Nome, Modalidade(s.ModalidadeCodigo, s.Modalidade));
            var p = porProcedimento.GetValueOrDefault(chave);
            porProcedimento[chave] = (p.Soma + valorDaSessao, p.N + 1);
            var t = porGrupo.GetValueOrDefault(g.Nome);
            porGrupo[g.Nome] = (t.Soma + valorDaSessao, t.N + 1);
        }

        // ---- Agenda: o que foi marcado e o que dela se perdeu ----
        foreach (var h in horarios)
        {
            var codigo = CodigoDoConvenio(h.ConvenioCodigo, h.Convenio);
            var particular = h.Particular || !CatalogoConvenios.GeraGuia(codigo);
            var g = Do(particular ? GrupoParticular : CatalogoConvenios.Nome(h.ConvenioCodigo, h.Convenio), particular);
            g.Marcados++;

            if (h.Status is StatusAgendamento.Realizado or StatusAgendamento.Substituido)
            {
                g.Aconteceram++;
                continue;
            }

            decimal? estimado = null;
            if (!particular)
            {
                if (porProcedimento.TryGetValue((g.Nome, Modalidade(h.ModalidadeCodigo, h.Modalidade)), out var p)) estimado = p.Soma / p.N;
                else if (porGrupo.TryGetValue(g.Nome, out var t)) estimado = t.Soma / t.N;
            }
            if (estimado is null) g.SemBase++;
            var valor = estimado ?? 0m;

            switch (h.Status)
            {
                case StatusAgendamento.Cancelado: g.Cancelados++; g.PerdaEstimada += valor; break;
                case StatusAgendamento.Faltou: g.Faltas++; g.PerdaEstimada += valor; break;
                // "Agendado": o que já passou está sem desfecho; o que não chegou é previsão.
                default:
                    if (h.DataHora < agora) { g.SemDesfecho++; g.SemDesfechoEstimado += valor; }
                    else { g.PorAcontecer++; g.PrevistoEstimado += valor; }
                    break;
            }
        }

        var linhas = grupos.Values
            .Select(g => g.Linha())
            // O particular por último: não tem valor de tabela e ficaria no pé de qualquer forma.
            .OrderBy(l => l.Particular)
            .ThenByDescending(l => l.Produzido)
            .ThenBy(l => l.Grupo, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), true))
            .ToList();
        return new DemonstrativoDoMes(mes, linhas, Somar(linhas));
    }

    private static LinhaDoDemonstrativo Somar(IReadOnlyList<LinhaDoDemonstrativo> l) => new(
        GrupoTotal, false,
        l.Sum(x => x.Marcados), l.Sum(x => x.Aconteceram), l.Sum(x => x.Cancelados), l.Sum(x => x.Faltas),
        l.Sum(x => x.SemDesfecho), l.Sum(x => x.PorAcontecer),
        l.Sum(x => x.PerdaEstimada), l.Sum(x => x.SemDesfechoEstimado), l.Sum(x => x.PrevistoEstimado), l.Sum(x => x.SemBase),
        l.Sum(x => x.Sessoes), l.Sum(x => x.Produzido), l.Sum(x => x.ComGuia), l.Sum(x => x.SemGuia),
        l.Sum(x => x.GuiasSemPreco), l.Sum(x => x.Recebido));

    /// <summary>O código pelo qual o catálogo e a tabela de preços conhecem o convênio da ficha.</summary>
    private static string CodigoDoConvenio(string? codigo, Convenio familia)
        => string.IsNullOrWhiteSpace(codigo) ? familia.ToString() : codigo;

    private static string Modalidade(string? codigo, ModalidadeAtendimento familia)
        => string.IsNullOrWhiteSpace(codigo) ? familia.ToString() : codigo;

    private sealed class Acumulado(string nome, bool particular)
    {
        public string Nome { get; } = nome;
        public int Marcados, Aconteceram, Cancelados, Faltas, SemDesfecho, PorAcontecer, SemBase, Sessoes, GuiasSemPreco;
        public decimal PerdaEstimada, SemDesfechoEstimado, PrevistoEstimado, Produzido, ComGuia, SemGuia, Recebido;

        public LinhaDoDemonstrativo Linha() => new(
            Nome, particular, Marcados, Aconteceram, Cancelados, Faltas, SemDesfecho, PorAcontecer,
            Math.Round(PerdaEstimada, 2), Math.Round(SemDesfechoEstimado, 2), Math.Round(PrevistoEstimado, 2), SemBase,
            Sessoes, Produzido, ComGuia, SemGuia, GuiasSemPreco, Recebido);
    }
}

/// <summary>
/// O que a aba "Demonstrativo do mês" AFIRMA: as frases e os "—" moram aqui, com teste, e a
/// tela só desenha. pt-BR fixo (a prévia roda em cultura invariante).
/// </summary>
public static class LeituraDoDemonstrativo
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public const string Subtitulo =
        "Do agendado ao recebido, por convênio. Produzido é preço de tabela, não é receita recebida.";

    /// <summary>
    /// O valor ESTIMADO de um grupo de horários não realizados: "≈ R$ 1.300,00", ou "—" quando
    /// não há horário ou quando NENHUM deles tem sessão comparável (zero seria afirmar que não valiam nada).
    /// </summary>
    public static string Estimativa(decimal valor, int horarios)
        => horarios == 0 || valor <= 0m ? "—" : $"≈ {valor.ToString("C2", PtBr)}";

    /// <summary>Valor de tabela de uma linha: o particular não tem ("—"), o convênio mostra até o zero.</summary>
    public static string Tabela(LinhaDoDemonstrativo l, decimal valor)
        => l.Particular ? "—" : valor.ToString("C2", PtBr);

    /// <summary>"62% do produzido" — ou vazio sem produção (não há do que tirar percentual).</summary>
    public static string ParteDoProduzido(decimal parte, decimal produzido)
        => produzido <= 0m ? string.Empty : $"{(parte / produzido).ToString("P0", PtBr)} do produzido";

    /// <summary>A nota do cartão "Produzido": quantas sessões, e o que ficou de fora por falta de preço.</summary>
    public static string NotaDoProduzido(LinhaDoDemonstrativo total)
    {
        var sessoes = total.Sessoes == 1 ? "1 sessão lançada" : $"{total.Sessoes.ToString("N0", PtBr)} sessões lançadas";
        return total.GuiasSemPreco switch
        {
            0 => $"{sessoes}, a preço de tabela",
            1 => $"{sessoes} · 1 guia sem preço cadastrado ficou de fora",
            var n => $"{sessoes} · {n.ToString("N0", PtBr)} guias sem preço cadastrado ficaram de fora"
        };
    }

    /// <summary>O aviso do que a estimativa NÃO alcançou; nulo quando alcançou tudo.</summary>
    public static string? AvisoSemBase(LinhaDoDemonstrativo total) => total.SemBase switch
    {
        0 => null,
        1 => "1 horário não realizado ficou sem valor estimado: é particular ou não houve sessão do mesmo convênio no mês.",
        var n => $"{n.ToString("N0", PtBr)} horários não realizados ficaram sem valor estimado: são particulares ou não houve sessão do mesmo convênio no mês."
    };

    /// <summary>"8 cancelados · 4 faltas" — o que compõe a linha da agenda perdida.</summary>
    public static string DetalheDosPerdidos(LinhaDoDemonstrativo l)
        => $"{(l.Cancelados == 1 ? "1 cancelado" : $"{l.Cancelados.ToString("N0", PtBr)} cancelados")} · {(l.Faltas == 1 ? "1 falta" : $"{l.Faltas.ToString("N0", PtBr)} faltas")}";

    /// <summary>"12 · ≈ R$ 1.560,00" na coluna da agenda perdida; "—" sem perda.</summary>
    public static string Perdidos(LinhaDoDemonstrativo l)
        => l.Perdidos == 0 ? "—"
            : l.PerdaEstimada <= 0m ? l.Perdidos.ToString("N0", PtBr)
            : $"{l.Perdidos.ToString("N0", PtBr)} · ≈ {l.PerdaEstimada.ToString("C2", PtBr)}";
}
