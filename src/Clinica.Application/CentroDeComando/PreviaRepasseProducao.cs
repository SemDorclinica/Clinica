using System.Globalization;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

// ============================================================================================
// PRÉVIA DE REPASSE PELO PRODUZIDO (centro de comando, dez/2026 — gerente-1312/repasse.md).
//
// A clínica não tem faturista, então o fechamento pelo RECEBIDO (FechamentoRepasseService)
// pode ficar meses sem base. Esta prévia responde "quanto cada profissional produziu de
// repasse no mês", pela SESSÃO realizada, sem esperar a conciliação. Ela é SÓ LEITURA: não
// cria item, não fecha, não gera ordem de pagamento. O fechamento de hoje continua igual.
//
// Mesmas chaves do fechamento (G:{guia}, P:{atendimento}), mesma escolha de regra
// (FechamentoRepasseService.EscolherRegra) e o mesmo arredondamento (ValorDoItem): a
// diferença entre as duas leituras é sempre por FATO (base, prazo, profissional), nunca por
// conta feita de outro jeito.
// ============================================================================================

/// <summary>De onde veio o valor-base da sessão.</summary>
public enum OrigemBaseProducao
{
    /// <summary>O valor da guia conferida na baixa (GuiaTissConsulta.ValorProcedimento).</summary>
    GuiaConferida,
    /// <summary>A tabela de preços do convênio no dia da sessão.</summary>
    TabelaConvenio,
    /// <summary>A tabela do particular no dia da sessão.</summary>
    TabelaParticular,
    /// <summary>Nem guia conferida nem preço na tabela: não há base.</summary>
    SemValor
}

/// <summary>Como a prévia sabe quem atendeu.</summary>
public enum QuemAtendeuNaPrevia { Horario, Substituto, Conflito, SemProfissional }

/// <summary>Calculado entra no total; Revisar precisa de alguém; Pendente espera uma regra que não existe (pacote).</summary>
public enum SituacaoNaPrevia { Calculado, Revisar, Pendente }

/// <summary>Uma unidade produzida (guia aplicável ou sessão particular), já com a base resolvida.</summary>
public sealed record SessaoProduzida(
    string Chave,
    OrigemItemRepasse Origem,
    int AtendimentoId,
    int? CodigoFaturamentoId,
    int PacienteId,
    string Paciente,
    DateOnly Data,
    string ConvenioCodigo,
    string ConvenioNome,
    IReadOnlyList<string> CodigosDaRegra,
    TipoCodigo? Tipo,
    string Descricao,
    string? NumeroGuia,
    string? ModalidadeCodigo,
    ModalidadeAtendimento Modalidade,
    decimal? Base,
    OrigemBaseProducao OrigemBase,
    string? NotaDaBase,
    bool DePacote,
    int GuiasNaSessao);

/// <summary>Um item de repasse já gravado (crédito ou estorno), lido do Financeiro sem alterar nada.</summary>
public sealed record ItemJaFechado(
    int ItemId,
    string Chave,
    NaturezaItemRepasse Natureza,
    int? ItemEstornadoId,
    int ProfissionalId,
    string ProfissionalNome,
    DateOnly Competencia,
    decimal Valor,
    int AtendimentoId,
    string Paciente,
    DateOnly DataAtendimento,
    string ConvenioNome,
    string Descricao,
    bool Cancelado);

/// <summary>Tudo o que a conta precisa, já lido.</summary>
public sealed record EntradaPreviaProducao(
    DateOnly Competencia,
    IReadOnlyList<SessaoProduzida> Producao,
    ILookup<int, HorarioDoAtendimento> Horarios,
    IReadOnlyList<RegraRepasse> Regras,
    IReadOnlyList<RepasseApurado> Apurados,
    IReadOnlyDictionary<int, string> Profissionais,
    IReadOnlyList<ItemJaFechado>? Fechados,
    IReadOnlySet<int> AtendimentosEstornados,
    string? MotivoSemComparacao = null);

public sealed record ItemPreviaProducao(
    SessaoProduzida Sessao,
    int ProfissionalId,
    string ProfissionalNome,
    QuemAtendeuNaPrevia Quem,
    int? RegraId,
    string RegraDescricao,
    decimal? Repasse,
    SituacaoNaPrevia Situacao,
    IReadOnlyList<string> Motivos,
    decimal? Fechado,
    DateOnly? CompetenciaDoFechamento,
    int? ProfissionalDoFechamento,
    decimal? Diferenca,
    IReadOnlyList<string> Diferencas);

/// <summary>Crédito já fechado cuja sessão foi estornada: o Financeiro deverá devolvê-lo.</summary>
public sealed record EstornoIdentificado(ItemJaFechado Credito, decimal Valor, string Motivo);

/// <summary>
/// Sessão com mais de uma guia e regra de valor FIXO: o fechamento de hoje paga por guia; a
/// clínica ainda não decidiu se o fixo é por guia ou por sessão. A prévia mostra as duas
/// leituras lado a lado e NÃO as soma.
/// </summary>
public sealed record DecisaoFixoPorGuia(
    int AtendimentoId, string Paciente, DateOnly Data, int ProfissionalId, string ProfissionalNome,
    int Guias, decimal PorGuia, decimal PorSessao);

public sealed record ResumoProfissionalProducao(
    int ProfissionalId, string Nome, int Itens, decimal Calculado, int ARevisar, int Pendentes,
    decimal? JaFechado, decimal? Diferenca);

public sealed record ResultadoPreviaProducao(
    DateOnly Competencia,
    IReadOnlyList<ItemPreviaProducao> Itens,
    IReadOnlyList<ResumoProfissionalProducao> Profissionais,
    IReadOnlyList<EstornoIdentificado> Estornos,
    IReadOnlyList<DecisaoFixoPorGuia> Decisoes,
    bool ComparacaoDisponivel,
    string? MotivoSemComparacao)
{
    public decimal TotalCalculado => Itens.Where(i => i.Situacao == SituacaoNaPrevia.Calculado).Sum(i => i.Repasse ?? 0m);
    public int ARevisar => Itens.Count(i => i.Situacao == SituacaoNaPrevia.Revisar);
    public int Pendentes => Itens.Count(i => i.Situacao == SituacaoNaPrevia.Pendente);
}

/// <summary>A conta da prévia, pura (sem banco): o serviço lê, esta classe decide.</summary>
public static class PreviaRepasseProducao
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    public const string SemProfissionalNome = "Sem profissional definido";

    public static ResultadoPreviaProducao Calcular(EntradaPreviaProducao e)
    {
        var comparar = e.Fechados is not null;
        var fechados = e.Fechados ?? [];
        var estornosVivos = fechados
            .Where(f => f.Natureza == NaturezaItemRepasse.Estorno && !f.Cancelado && f.ItemEstornadoId is not null)
            .ToLookup(f => f.ItemEstornadoId!.Value);
        // No máximo UM crédito vivo por chave (o banco garante); se vierem dois, vale o mais novo.
        var creditos = fechados
            .Where(f => f.Natureza == NaturezaItemRepasse.Credito && !f.Cancelado)
            .GroupBy(f => f.Chave)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.ItemId).First());

        decimal Liquido(ItemJaFechado c) => c.Valor + estornosVivos[c.ItemId].Sum(x => x.Valor);

        var itens = new List<ItemPreviaProducao>();
        foreach (var s in e.Producao.OrderBy(x => x.Data).ThenBy(x => x.Paciente).ThenBy(x => x.Chave, StringComparer.Ordinal))
        {
            var (profissionalId, quem, horario) = QuemAtendeu(e.Horarios[s.AtendimentoId]);
            var nome = profissionalId == 0 ? SemProfissionalNome : NomeDe(e.Profissionais, profissionalId);
            var modalidade = Primeiro(horario?.ModalidadeCodigo, s.ModalidadeCodigo) ?? s.Modalidade.ToString();
            var motivos = new List<string>();
            if (s.NotaDaBase is { } nota) motivos.Add(nota);

            RegraRepasse? regra = null;
            decimal? repasse = null;
            var situacao = SituacaoNaPrevia.Revisar;
            var regraDescricao = string.Empty;

            if (quem == QuemAtendeuNaPrevia.Conflito)
                motivos.Insert(0, "Dois profissionais diferentes nos horários desta sessão: corrija a agenda para saber de quem é o repasse.");
            else if (profissionalId == 0)
                motivos.Insert(0, "Nenhum horário com profissional aponta para esta sessão.");
            else if (e.Apurados.Any(a => a.ProfissionalId == profissionalId && a.Inicio <= s.Data && s.Data <= a.Fim))
                motivos.Insert(0, "Período já apurado no modelo antigo (legado): confira antes de considerar este repasse.");
            else
            {
                regra = FechamentoRepasseService.EscolherRegra(e.Regras, profissionalId, s.Data, s.CodigosDaRegra, s.Tipo, modalidade);
                if (regra is null)
                    motivos.Insert(0, PorQueSemRegra(e.Regras, profissionalId, s, modalidade));
                else if (regra.Base == BaseRepasse.PercentualDaReceita && s.Base is null)
                    motivos.Insert(0, "Sem valor de base: a guia não foi conferida e não há preço na tabela do dia para calcular o percentual.");
                else
                {
                    repasse = FechamentoRepasseService.ValorDoItem(regra, s.Base ?? 0m);
                    situacao = SituacaoNaPrevia.Calculado;
                }
                regraDescricao = regra?.Descricao ?? string.Empty;
            }

            // Pacote: o consumo existe, mas o valor da sessão depende de um rateio que a clínica
            // não definiu. Nunca vira zero calado nem soma no total.
            if (s.DePacote)
            {
                situacao = SituacaoNaPrevia.Pendente;
                motivos.Insert(0, "Sessão de pacote: o valor por sessão ainda não tem regra (rateio do pacote); fica fora do total.");
                repasse = null;
            }

            // Comparação com o que já foi fechado pelo recebido (mesma chave).
            decimal? fechado = null;
            DateOnly? competenciaFechamento = null;
            int? profissionalDoFechamento = null;
            var diferencas = new List<string>();
            if (comparar)
            {
                if (creditos.TryGetValue(s.Chave, out var c) && Liquido(c) != 0m)
                {
                    fechado = Liquido(c);
                    competenciaFechamento = c.Competencia;
                    profissionalDoFechamento = c.ProfissionalId;
                    if (profissionalId != 0 && c.ProfissionalId != profissionalId)
                        diferencas.Add($"Fechado para {c.ProfissionalNome}, e a agenda diz {nome}.");
                    var mesDaSessao = new DateOnly(s.Data.Year, s.Data.Month, 1);
                    if (c.Competencia != mesDaSessao)
                        diferencas.Add($"Fechado na competência {c.Competencia:MM/yyyy} (sessão de {mesDaSessao:MM/yyyy}).");
                    if (repasse is { } r && r != fechado)
                        diferencas.Add($"Valor diferente: fechado {Dinheiro(fechado.Value)}, pelo produzido {Dinheiro(r)}.");
                }
                else
                    diferencas.Add("Ainda não fechado pelo recebido.");
            }
            decimal? diferenca = comparar && repasse is { } rep ? rep - (fechado ?? 0m) : null;

            itens.Add(new ItemPreviaProducao(
                s, profissionalId, nome, quem, regra?.Id, regraDescricao, repasse, situacao, motivos,
                fechado, competenciaFechamento, profissionalDoFechamento, diferenca, diferencas));
        }

        // Fixo por guia x por sessão: só aponta, não escolhe.
        var decisoes = new List<DecisaoFixoPorGuia>();
        var regrasPorId = e.Regras.ToDictionary(r => r.Id);
        foreach (var g in itens
                     .Where(i => i.Situacao == SituacaoNaPrevia.Calculado && i.Sessao.Origem == OrigemItemRepasse.Convenio
                                 && i.RegraId is { } id && regrasPorId.TryGetValue(id, out var r)
                                 && r.Base == BaseRepasse.ValorPorAtendimento)
                     .GroupBy(i => (i.Sessao.AtendimentoId, i.ProfissionalId))
                     .Where(g => g.Count() > 1))
        {
            var lista = g.ToList();
            var porGuia = lista.Sum(i => i.Repasse ?? 0m);
            var porSessao = lista.Max(i => i.Repasse ?? 0m);
            decisoes.Add(new DecisaoFixoPorGuia(g.Key.AtendimentoId, lista[0].Sessao.Paciente, lista[0].Sessao.Data,
                g.Key.ProfissionalId, lista[0].ProfissionalNome, lista.Count, porGuia, porSessao));
            var aviso = $"Decisão pendente: sessão com {lista.Count} guias e regra de valor fixo — por guia {Dinheiro(porGuia)}, por sessão {Dinheiro(porSessao)}.";
            for (var k = 0; k < itens.Count; k++)
                if (lista.Contains(itens[k]))
                    itens[k] = itens[k] with { Motivos = [.. itens[k].Motivos, aviso] };
        }

        // Crédito vivo de sessão estornada: o Financeiro vai pedir a devolução.
        var chavesProduzidas = itens.Select(i => i.Sessao.Chave).ToHashSet(StringComparer.Ordinal);
        var estornos = creditos.Values
            .Where(c => !chavesProduzidas.Contains(c.Chave) && e.AtendimentosEstornados.Contains(c.AtendimentoId) && Liquido(c) != 0m)
            .OrderBy(c => c.DataAtendimento).ThenBy(c => c.ItemId)
            .Select(c => new EstornoIdentificado(c, -Liquido(c),
                $"A sessão de {c.DataAtendimento:dd/MM/yyyy} foi estornada depois do fechamento de {c.Competencia:MM/yyyy}."))
            .ToList();

        var resumos = itens
            .GroupBy(i => (i.ProfissionalId, i.ProfissionalNome))
            .Select(g => new ResumoProfissionalProducao(
                g.Key.ProfissionalId, g.Key.ProfissionalNome, g.Count(),
                g.Where(i => i.Situacao == SituacaoNaPrevia.Calculado).Sum(i => i.Repasse ?? 0m),
                g.Count(i => i.Situacao == SituacaoNaPrevia.Revisar),
                g.Count(i => i.Situacao == SituacaoNaPrevia.Pendente),
                comparar ? g.Sum(i => i.Fechado ?? 0m) : null,
                comparar ? g.Sum(i => i.Diferenca ?? 0m) : null))
            .OrderBy(r => r.ProfissionalId == 0).ThenBy(r => r.Nome, StringComparer.CurrentCulture)
            .ToList();

        return new ResultadoPreviaProducao(e.Competencia, itens, resumos, estornos, decisoes, comparar,
            comparar ? null : e.MotivoSemComparacao ?? "Não foi possível ler os fechamentos do Financeiro.");
    }

    /// <summary>
    /// Quem atendeu: os horários DIRETOS com profissional decidem; dois profissionais diretos
    /// diferentes é conflito. Sem direto com profissional, valem os substituídos, com a mesma
    /// regra. É a mesma ordem do fechamento, mas com o conflito declarado em vez de escolhido.
    /// </summary>
    public static (int ProfissionalId, QuemAtendeuNaPrevia Quem, HorarioDoAtendimento? Horario) QuemAtendeu(
        IEnumerable<HorarioDoAtendimento> horarios)
    {
        var lista = horarios.OrderByDescending(h => h.AgendamentoId).ToList();
        foreach (var (substituido, quem) in new[] { (false, QuemAtendeuNaPrevia.Horario), (true, QuemAtendeuNaPrevia.Substituto) })
        {
            var com = lista.Where(h => h.Substituido == substituido && h.ProfissionalId is not null).ToList();
            if (com.Select(h => h.ProfissionalId).Distinct().Count() > 1)
                return (0, QuemAtendeuNaPrevia.Conflito, com[0]);
            if (com.Count > 0) return (com[0].ProfissionalId!.Value, quem, com[0]);
        }
        return (0, QuemAtendeuNaPrevia.SemProfissional, lista.FirstOrDefault());
    }

    private static string PorQueSemRegra(IReadOnlyList<RegraRepasse> regras, int profissionalId, SessaoProduzida s, string modalidade)
    {
        var inativa = regras.Where(r => !r.Ativa && r.ProfissionalId == profissionalId)
            .FirstOrDefault(r => FechamentoRepasseService.EscolherRegra(
                [Ativada(r)], profissionalId, s.Data, s.CodigosDaRegra, s.Tipo, modalidade) is not null);
        if (inativa is not null)
            return $"A regra \"{inativa.Descricao}\" está desativada: reative-a ou cadastre outra para esta sessão.";
        return FechamentoRepasseService.SemRegraNoDia(regras, profissionalId, s.Data, s.CodigosDaRegra, s.Tipo, modalidade);
    }

    private static RegraRepasse Ativada(RegraRepasse r) => new()
    {
        Id = r.Id, ProfissionalId = r.ProfissionalId, ConvenioCodigo = r.ConvenioCodigo, TipoGuia = r.TipoGuia,
        ModalidadeCodigo = r.ModalidadeCodigo, VigenteDe = r.VigenteDe, VigenteAte = r.VigenteAte, Ativa = true,
        Base = r.Base, Percentual = r.Percentual, ValorPorAtendimento = r.ValorPorAtendimento
    };

    private static string NomeDe(IReadOnlyDictionary<int, string> nomes, int id)
        => nomes.TryGetValue(id, out var n) ? n : $"Profissional {id}";

    private static string? Primeiro(params string?[] valores) => valores.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);
}
