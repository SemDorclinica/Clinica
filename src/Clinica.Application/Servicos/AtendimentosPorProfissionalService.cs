using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Application.Formatacao;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Um atendimento realizado, na linha do relatório por profissional.</summary>
/// <param name="ValorTabela">
/// O atendimento × TABELA DE PREÇO POR CONVÊNIO, a MESMA conta da aba Produção pela tabela
/// (<see cref="ProducaoPorAtendimentoService.DeConvenioAsync"/>, dez/2026): o que tem preço entra e
/// <paramref name="GuiasSemPreco"/> diz quantos itens ficaram sem preço. Nulo quando o atendimento é
/// particular, quando nada dele tem preço ou quando ele não entra na produção (sem presença confirmada).
/// </param>
/// <param name="Recebido">O que ENTROU no caixa ligado a este atendimento (lançamentos de entrada realizados).</param>
public sealed record AtendimentoDoProfissional(
    DateTime DataHora,
    int AtendimentoId,
    string? NumeroAtendimento,
    int PacienteId,
    string Paciente,
    string Convenio,
    bool Particular,
    string Procedimento,
    IReadOnlyList<string> Guias,
    decimal? ValorTabela,
    int GuiasSemPreco,
    decimal Recebido)
{
    /// <summary>
    /// O TIPO DE ATENDIMENTO da consulta — "Infertilidade", "Ginecologia", "Suplementação para
    /// gestante"… (nov/2026, a direção: "fica mais caracterizado o tipo de atendimento"). Vazio
    /// quando não é consulta: acupuntura e BSV já se dizem pelo procedimento.
    /// </summary>
    public string TipoDeAtendimento { get; init; } = string.Empty;

    /// <summary>
    /// O atendimento de convênio que NÃO entra na Produção pela tabela (a presença não foi confirmada
    /// no atendimento, ou todos os itens foram dispensados): ele aparece, sem valor e dizendo por quê.
    /// </summary>
    public bool ForaDaProducao { get; init; }

    /// <summary>
    /// A GUIA INTERNA em que o atendimento de infertilidade foi lançado ("Geriatria",
    /// "Psiquiatria"); nulo quando não é. Controle interno — vem do horário, não de guia do convênio.
    /// </summary>
    public string? GuiaInterna { get; init; }
}

/// <summary>Uma linha do resumo "por tipo de atendimento" ou "por classificação" da infertilidade.</summary>
public sealed record ContagemDoRelatorio(string Nome, int Quantidade, int Particulares, decimal Recebido);

/// <summary>Os atendimentos de UM profissional no período, com os totais.</summary>
public sealed record ProfissionalNoRelatorio(int ProfissionalId, string Profissional, IReadOnlyList<AtendimentoDoProfissional> Atendimentos)
{
    public int Quantidade => Atendimentos.Count;
    public int PacientesDistintos => Atendimentos.Select(a => a.PacienteId).Distinct().Count();
    /// <summary>
    /// Quantos foram PARTICULARES — pela ficha ou pela marca do horário (nov/2026, o pedido
    /// das médicas: "para a gente ter um relatório de quantas consultas particulares têm").
    /// </summary>
    public int Particulares => Atendimentos.Count(a => a.Particular);
    public decimal TotalTabela => Atendimentos.Sum(a => a.ValorTabela ?? 0m);
    public decimal TotalRecebido => Atendimentos.Sum(a => a.Recebido);
    /// <summary>Atendimentos de convênio com alguma parte sem preço cadastrado (o que tem preço já está no total).</summary>
    public int SemPreco => Atendimentos.Count(a => a.GuiasSemPreco > 0);

    /// <summary>As consultas deste profissional por TIPO de atendimento (nov/2026).</summary>
    public IReadOnlyList<ContagemDoRelatorio> PorTipo => AtendimentosPorProfissionalService.ContarPorTipo(Atendimentos);

    /// <summary>Os atendimentos de infertilidade por GUIA INTERNA em que foram lançados (nov/2026).</summary>
    public IReadOnlyList<ContagemDoRelatorio> PorGuiaInterna => AtendimentosPorProfissionalService.ContarPorGuiaInterna(Atendimentos);
}

/// <summary>O relatório inteiro: período e um bloco por profissional.</summary>
public sealed record RelatorioAtendimentosPorProfissional(DateOnly Inicio, DateOnly Fim, IReadOnlyList<ProfissionalNoRelatorio> Profissionais)
{
    public int Quantidade => Profissionais.Sum(p => p.Quantidade);
    public int Particulares => Profissionais.Sum(p => p.Particulares);
    public decimal TotalTabela => Profissionais.Sum(p => p.TotalTabela);
    public decimal TotalRecebido => Profissionais.Sum(p => p.TotalRecebido);
    public int SemPreco => Profissionais.Sum(p => p.SemPreco);

    /// <summary>A clínica inteira por tipo de atendimento e por guia interna da infertilidade.</summary>
    public IReadOnlyList<ContagemDoRelatorio> PorTipo
        => AtendimentosPorProfissionalService.ContarPorTipo(Profissionais.SelectMany(p => p.Atendimentos));
    public IReadOnlyList<ContagemDoRelatorio> PorGuiaInterna
        => AtendimentosPorProfissionalService.ContarPorGuiaInterna(Profissionais.SelectMany(p => p.Atendimentos));
}

/// <summary>
/// RELATÓRIO DE ATENDIMENTOS POR MÉDICO, COM VALORES (nov/2026, pedido da gerência: "para
/// auxiliar na elaboração da folha de pagamento e dos repasses").
///
/// O Repasse do mês responde "quanto pagar" segundo a regra cadastrada; este responde "o que cada
/// um atendeu, atendimento por atendimento, e quanto aquilo vale" — a conferência nominal
/// que a folha precisa e que o total do Repasse do mês não mostra.
///
/// Três decisões, todas herdadas de onde a regra já mora:
///
/// 1. <b>Quem atendeu vem do AGENDAMENTO REALIZADO</b> (<see cref="IClinicaRepositorio.AgendamentosComAtendimentoAsync"/>,
///    o mesmo alimentador do <see cref="RepasseService"/>): o atendimento não guarda profissional,
///    e o horário cancelado que manteve o atendimento não é sessão dada.
/// 2. <b>Dois valores, lado a lado, nunca misturados.</b> O VALOR DE TABELA é o atendimento ×
///    preço da tabela, a MESMA conta da aba Produção pela tabela (dez/2026 — "nada se baseia por
///    guia"): o total de convênio do relatório é o número de lá, com os atendimentos realizados sem
///    horário na agenda num bloco próprio; o RECEBIDO é o que entrou no caixa ligado ao atendimento
///    (o particular, o pacote). Somar os dois contaria duas vezes a mesma sessão.
/// 3. <b>Sem preço cadastrado não se inventa valor</b> — o atendimento com parte sem preço entra
///    com o que tem preço (como na Produção) e o total diz quantos ficaram incompletos.
/// </summary>
public sealed class AtendimentosPorProfissionalService
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>O mesmo teto da conferência de lançamentos: um ano de atendimentos numa leitura.</summary>
    public const int MaximoDias = 366;

    private readonly IClinicaRepositorio _repo;
    private readonly PrecoConvenioService _precos;

    public AtendimentosPorProfissionalService(IClinicaRepositorio repo, PrecoConvenioService precos)
    {
        _repo = repo;
        _precos = precos;
    }

    /// <summary>
    /// Lê o período — SEQUENCIAL no mesmo repositório (o mesmo DbContext não aceita duas
    /// operações ao mesmo tempo) — e monta o relatório. <paramref name="profissionalId"/> nulo = todos.
    /// </summary>
    public async Task<RelatorioAtendimentosPorProfissional> GerarAsync(
        DateOnly inicio, DateOnly fim, int? profissionalId = null, CancellationToken ct = default)
    {
        if (fim < inicio) throw new InvalidOperationException("A data final está antes da inicial.");
        if (fim.DayNumber - inicio.DayNumber + 1 > MaximoDias)
            throw new InvalidOperationException($"Escolha um período de até {MaximoDias} dias.");

        var todosOsHorarios = await _repo.AgendamentosComAtendimentoAsync(inicio, fim, ct);
        var agendamentos = todosOsHorarios
            .Where(a => profissionalId is null || a.ProfissionalId == profissionalId)
            .ToList();
        if (agendamentos.Count == 0 && profissionalId is not null) return new(inicio, fim, []);

        // O atendimento pode ter a data diferente da do horário (lançado no dia seguinte); a
        // janela de leitura dos atendimentos ganha um dia de folga em cada ponta.
        var atendimentos = (await _repo.AtendimentosNoPeriodoAsync(inicio.AddDays(-1), fim.AddDays(1), ct))
            .ToDictionary(a => a.Id);
        var ids = agendamentos.Select(a => a.AtendimentoId!.Value).Distinct().ToList();
        // O atendimento acompanha a data do horário na remarcação, mas o lançado à mão antes
        // de o horário existir (e o histórico de antes da regra) pode ter outra data. Sem esta
        // volta ele sairia do relatório EM SILÊNCIO — e a folha sairia menor com cara de
        // conferida. Normalmente não falta nenhum, e não há ida ao banco a mais.
        foreach (var id in ids.Where(id => !atendimentos.ContainsKey(id)).ToList())
            if (await _repo.ObterAtendimentoAsync(id, ct) is { Estornado: false } avulso)
                atendimentos[id] = avulso;
        // O atendimento REALIZADO que não tem horário realizado na agenda (lançado avulso) também é
        // produção: sem ele o total de convênio sairia menor que o da aba Produção pela tabela. Ele
        // aparece num bloco próprio, só no relatório de todos os profissionais.
        var comHorario = todosOsHorarios.Select(a => a.AtendimentoId!.Value).ToHashSet();
        var semHorario = profissionalId is not null ? new List<Atendimento>() : atendimentos.Values
            .Where(a => a.Data >= inicio && a.Data <= fim && a.RealizadoEm is not null && a.EstornadoEm is null
                        && a.Paciente is not null && !comHorario.Contains(a.Id))
            .ToList();
        ids = ids.Concat(semHorario.Select(a => a.Id)).Distinct().ToList();

        // O valor de convênio é o da Produção pela tabela: a mesma regra, sobre os mesmos atendimentos.
        var producao = (await new ProducaoPorAtendimentoService(_repo, _precos).DeConvenioAsync(atendimentos.Values, ct))
            .ToDictionary(c => c.AtendimentoId);
        var recebidos = (await _repo.LancamentosDosAtendimentosAsync(ids, ct))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado && l.AtendimentoId is not null)
            .GroupBy(l => l.AtendimentoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Valor));

        var linhasPorProfissional = new Dictionary<int, (string Nome, List<AtendimentoDoProfissional> Linhas)>();
        // Um atendimento conta UMA vez por profissional, mesmo com dois horários apontando para ele.
        var vistos = new HashSet<(int, int)>();
        foreach (var ag in agendamentos)
        {
            var atendimentoId = ag.AtendimentoId!.Value;
            var prof = ag.ProfissionalId!.Value;
            if (!vistos.Add((prof, atendimentoId))) continue;
            // Estornado: não foi sessão dada — sai do relatório.
            if (!atendimentos.TryGetValue(atendimentoId, out var atendimento)) continue;

            var linha = MontarLinha(ag, atendimento, producao.GetValueOrDefault(atendimentoId), recebidos.GetValueOrDefault(atendimentoId));
            if (!linhasPorProfissional.TryGetValue(prof, out var grupo))
                linhasPorProfissional[prof] = grupo = (ag.Profissional?.Rotulo ?? $"Profissional {prof}", []);
            grupo.Linhas.Add(linha);
        }
        if (semHorario.Count > 0)
            linhasPorProfissional[SemProfissionalId] = (SemProfissional, semHorario
                .Select(a => MontarLinha(null, a, producao.GetValueOrDefault(a.Id), recebidos.GetValueOrDefault(a.Id)))
                .ToList());

        var profissionais = linhasPorProfissional
            .Select(kv => new ProfissionalNoRelatorio(kv.Key, kv.Value.Nome,
                kv.Value.Linhas.OrderBy(l => l.DataHora).ThenBy(l => l.Paciente, StringComparer.Create(PtBr, true)).ToList()))
            // O bloco dos atendimentos sem horário vai por último: é conferência, não profissional.
            .OrderBy(p => p.ProfissionalId == SemProfissionalId ? 1 : 0)
            .ThenBy(p => p.Profissional, StringComparer.Create(PtBr, true))
            .ToList();
        return new(inicio, fim, profissionais);
    }

    /// <summary>O bloco dos atendimentos realizados sem horário realizado na agenda.</summary>
    public const int SemProfissionalId = 0;
    public const string SemProfissional = "Sem horário realizado na agenda";

    private static AtendimentoDoProfissional MontarLinha(
        Agendamento? ag, Atendimento atendimento, AtendimentoDeConvenio? producao, decimal recebido)
    {
        var paciente = atendimento.Paciente ?? ag?.Paciente;
        // Particular pela ficha OU pela marca da sessão (nov/2026: "a paciente tem plano, mas
        // eu não atendo o plano dela") — a mesma pergunta do fechamento e da fila.
        var particular = SessaoParticular.Eh(paciente, atendimento.Particular || (ag?.Particular ?? false));
        // Os itens do atendimento que contam (o dispensado como não aplicável não conta), como na Produção.
        var guias = atendimento.Codigos
            .Where(c => c.Status != StatusCodigo.NaoAplicavel)
            .OrderBy(c => c.Ordem).ThenBy(c => c.Id)
            .ToList();

        // O valor é o da Produção pela tabela (dez/2026): o que tem preço entra, e o que falta é contado.
        decimal? valor = null;
        var semPreco = 0;
        if (!particular && producao is not null)
        {
            semPreco = producao.TiposSemPreco.Count;
            valor = producao.SemPreco && producao.ValorTabela <= 0m ? null : producao.ValorTabela;
        }

        // O TIPO pelo CATÁLOGO (nov/2026): os tipos novos — Infertilidade, Suplementação para
        // gestante — não estão no enum, e ler só o enum os deixaria fora do relatório, em silêncio.
        var codigoDoTipo = atendimento.EspecialidadeConsultaCodigo ?? atendimento.EspecialidadeConsulta?.ToString()
                           ?? ag?.EspecialidadeConsultaCodigo ?? ag?.EspecialidadeConsulta?.ToString();
        var tipo = atendimento.Modalidade == ModalidadeAtendimento.Consulta && codigoDoTipo is not null
            ? CatalogoEspecialidades.Nome(codigoDoTipo) : string.Empty;
        var guiaInterna = ag is { EhInfertilidade: true } ? CatalogoEspecialidades.Nome(ag.InfertilidadeGuiaDe) : null;
        var especialidade = tipo.Length > 0 ? $" · {tipo}" : string.Empty;
        return new AtendimentoDoProfissional(
            ag?.DataHora ?? atendimento.Data.ToDateTime(TimeOnly.MinValue),
            atendimento.Id,
            atendimento.Numero,
            paciente?.Id ?? atendimento.PacienteId,
            paciente?.Nome ?? "(paciente não encontrado)",
            particular ? "Particular" : paciente?.ConvenioNome ?? "—",
            particular,
            CatalogoModalidades.Nome(atendimento.ModalidadeCodigo, atendimento.Modalidade) + especialidade,
            guias.Select(g => $"{RotulosEnum.De(g.Tipo)} · {RotulosEnum.De(g.Ordem)}").ToList(),
            valor,
            semPreco,
            recebido)
        {
            TipoDeAtendimento = tipo,
            GuiaInterna = guiaInterna,
            ForaDaProducao = !particular && producao is null && guias.Count > 0
        };
    }

    // ==================== por tipo de atendimento e por guia interna (nov/2026) ====================

    /// <summary>
    /// As CONSULTAS por tipo de atendimento, do mais frequente para o menos. Só consulta tem
    /// tipo; o que não é consulta fica de fora desta conta (e continua no total do relatório).
    /// </summary>
    public static IReadOnlyList<ContagemDoRelatorio> ContarPorTipo(IEnumerable<AtendimentoDoProfissional> atendimentos)
        => Contar(atendimentos.Where(a => a.TipoDeAtendimento.Length > 0), a => a.TipoDeAtendimento);

    /// <summary>Os atendimentos de infertilidade por guia interna em que foram lançados.</summary>
    public static IReadOnlyList<ContagemDoRelatorio> ContarPorGuiaInterna(IEnumerable<AtendimentoDoProfissional> atendimentos)
        => Contar(atendimentos.Where(a => a.GuiaInterna is not null), a => a.GuiaInterna!);

    private static IReadOnlyList<ContagemDoRelatorio> Contar(
        IEnumerable<AtendimentoDoProfissional> atendimentos, Func<AtendimentoDoProfissional, string> chave)
        => atendimentos.GroupBy(chave, StringComparer.Create(PtBr, true))
            .Select(g => new ContagemDoRelatorio(g.Key, g.Count(), g.Count(a => a.Particular), g.Sum(a => a.Recebido)))
            .OrderByDescending(c => c.Quantidade).ThenBy(c => c.Nome, StringComparer.Create(PtBr, true))
            .ToList();

    /// <summary>"Infertilidade 4 · Ginecologia 3 · Suplementação para gestante 1" — a linha do papel.</summary>
    public static string ResumoDasContagens(IReadOnlyList<ContagemDoRelatorio> contagens)
        => string.Join(" · ", contagens.Select(c => $"{c.Nome} {c.Quantidade.ToString(PtBr)}"));

    /// <summary>
    /// O procedimento com a classificação ao lado, quando há — a linha do PDF e do detalhe. Dez/2026 (dono:
    /// "Qualquer menção a guia não precisa"): diz "classificado como", como o selo da agenda.
    /// </summary>
    public static string ProcedimentoComGuiaInterna(AtendimentoDoProfissional a)
        => a.GuiaInterna is null ? a.Procedimento : $"{a.Procedimento} (classificado como {a.GuiaInterna})";

    // ==================== o que a tela, o CSV e o papel escrevem ====================

    /// <summary>"R$ 1.234,56", ou a frase que assume a lacuna — nunca "R$ 0,00" por falta de preço.</summary>
    public static string ValorDeTabela(AtendimentoDoProfissional a) => a switch
    {
        { Particular: true } => "particular",
        { ForaDaProducao: true } => "fora da produção (sem presença confirmada)",
        { Guias.Count: 0 } => "sem item a cobrar",
        { ValorTabela: { } v, GuiasSemPreco: > 0 } => $"{v.ToString("C", PtBr)} + parte sem preço",
        { ValorTabela: { } v } => v.ToString("C", PtBr),
        _ => "sem preço"
    };

    public static string Dinheiro(decimal v) => v.ToString("C", PtBr);

    public static string Recorte(RelatorioAtendimentosPorProfissional r, string? profissional)
        => $"Atendimentos realizados de {r.Inicio.ToString("dd/MM/yyyy", PtBr)} a {r.Fim.ToString("dd/MM/yyyy", PtBr)}"
           + (string.IsNullOrWhiteSpace(profissional) ? " · todos os profissionais" : $" · {profissional}");

    /// <summary>
    /// A ressalva que acompanha o total: o valor de tabela de quem tem guia sem preço está
    /// incompleto, e o papel precisa dizer — senão a folha sai menor com cara de conferida.
    /// </summary>
    public static string? RessalvaSemPreco(int semPreco)
        => semPreco == 0 ? null
            : $"{RecebiveisNaTela.Contar(semPreco, "atendimento de convênio com parte sem preço cadastrado", "atendimentos de convênio com parte sem preço cadastrado")} — o que falta não entra no total (o que tem preço, sim, como na Produção pela tabela). Cadastre o preço em {PrecoConvenioService.OndeSeCadastraOPreco}.";

    /// <summary>
    /// As contagens de um profissional no relatório, com o plural de verdade (homologação 21/12/2026: "1 atendimento(s)
    /// · 1 particular(es)" lia como sistema, não como gente): "3 atendimentos · 1 particular · 2 pacientes". A tela e
    /// o PDF usam a mesma frase, cada um com o seu separador.
    /// </summary>
    public static string Contagens(ProfissionalNoRelatorio p, string separador = " · ")
        => string.Join(separador,
            RecebiveisNaTela.Contar(p.Quantidade, "atendimento", "atendimentos"),
            RecebiveisNaTela.Contar(p.Particulares, "particular", "particulares"),
            RecebiveisNaTela.Contar(p.PacientesDistintos, "paciente", "pacientes"));

    public static readonly IReadOnlyList<string> CabecalhoCsv =
        ["Profissional", "Data", "Hora", "Paciente", "Convênio", "Procedimento", "Itens", "Valor de tabela", "Recebido no caixa", "Nº atendimento",
         // No FIM (nov/2026): quem já tem planilha montada sobre as dez primeiras não a perde.
         "Tipo de atendimento", "Classificação (infertilidade)"];

    public static IReadOnlyList<IReadOnlyList<string>> LinhasCsv(RelatorioAtendimentosPorProfissional r)
        => r.Profissionais.SelectMany(p => p.Atendimentos.Select(a => (IReadOnlyList<string>)
        [
            p.Profissional,
            a.DataHora.ToString("dd/MM/yyyy", PtBr),
            a.DataHora.ToString("HH:mm", PtBr),
            a.Paciente,
            a.Convenio,
            a.Procedimento,
            a.Guias.Count == 0 ? "—" : string.Join(" + ", a.Guias),
            // Número puro na planilha (o Excel soma), a lacuna por extenso.
            a.ValorTabela is { } v && !a.Particular ? v.ToString("0.00", PtBr) : ValorDeTabela(a),
            a.Recebido.ToString("0.00", PtBr),
            a.NumeroAtendimento ?? string.Empty,
            a.TipoDeAtendimento,
            a.GuiaInterna ?? string.Empty
        ])).ToList();

    public static string NomeArquivo(DateOnly inicio, DateOnly fim, string extensao)
        => $"Atendimentos-por-profissional-{inicio:yyyy-MM-dd}-a-{fim:yyyy-MM-dd}{extensao}";

    private static readonly IReadOnlyList<string> ColunasPdf =
        ["Data", "Paciente", "Convênio", "Procedimento", "Itens", "Valor de tabela", "Recebido"];
    private static readonly IReadOnlyList<float> PesosPdf = [1.4f, 3.2f, 2f, 2.6f, 2.6f, 1.6f, 1.4f];

    /// <summary>O relatório impresso: um bloco por profissional, com o total ao pé de cada um.</summary>
    public static byte[] Pdf(RelatorioAtendimentosPorProfissional r, string? profissional, string? nomeClinica)
    {
        var secoes = r.Profissionais.Select(p => new SecaoRelatorioPdf(
            $"{p.Profissional} — {Contagens(p, ", ")}",
            ColunasPdf, PesosPdf,
            p.Atendimentos.Select(a => (IReadOnlyList<string>)
            [
                a.DataHora.ToString("dd/MM/yyyy HH:mm", PtBr),
                a.Paciente,
                a.Convenio,
                ProcedimentoComGuiaInterna(a),
                a.Guias.Count == 0 ? "—" : string.Join(" + ", a.Guias),
                ValorDeTabela(a),
                Dinheiro(a.Recebido)
            ]).ToList(),
            ["Total", "", "", "", "", Dinheiro(p.TotalTabela) + (p.SemPreco > 0 ? " *" : ""), Dinheiro(p.TotalRecebido)])).ToList();

        var recorte = Recorte(r, profissional);
        if (r.PorTipo.Count > 0) recorte += $"  ·  Consultas por tipo: {ResumoDasContagens(r.PorTipo)}";
        if (r.PorGuiaInterna.Count > 0) recorte += $"  ·  Infertilidade por classificação: {ResumoDasContagens(r.PorGuiaInterna)}";
        if (RessalvaSemPreco(r.SemPreco) is { } ressalva) recorte += $"  ·  * {ressalva}";

        return RelatorioListaPdf.Gerar(
            nomeClinica ?? string.Empty,
            "Atendimentos por profissional",
            recorte,
            [
                new("Atendimentos", r.Quantidade.ToString(PtBr)),
                new("Particulares", r.Particulares.ToString(PtBr)),
                new("Profissionais", r.Profissionais.Count.ToString(PtBr)),
                new("Valor de tabela (convênios)", Dinheiro(r.TotalTabela)),
                new("Recebido no caixa", Dinheiro(r.TotalRecebido)),
            ],
            secoes,
            "Nenhum atendimento realizado no período.");
    }
}
