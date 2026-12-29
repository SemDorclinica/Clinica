using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

// ============================================================================================
// PREÇOS E PRAZOS (21/12/2026, nova Gestão): uma grade só, com o Particular e os convênios nas colunas e o
// tipo de atendimento nas linhas (a especialidade como sub-linha). Lê as duas tabelas que já existem
// (PrecoParticular e PrecoConvenio) e escolhe o preço pelas MESMAS regras do balcão. Nada aqui grava.
// ============================================================================================

/// <summary>Uma coluna: quem paga e, no convênio, em quantos dias.</summary>
public sealed record ColunaDePrecos(string Codigo, string Nome, string Prazo, PrazoDePagamento? PrazoGravado)
{
    public bool EhParticular => ContaDoPrecoERepasse.EhParticular(Codigo);
}

/// <summary>
/// Uma célula. <paramref name="Valor"/> é o preço gravado para ela; <paramref name="Segue"/>, o da linha de cima quando a
/// especialidade não tem o seu. <paramref name="Existe"/> falso: aquele pagador não tem preço para o tipo por natureza.
/// </summary>
public sealed record CelulaDePreco(decimal? Valor, decimal? Segue, int AtendimentosSemPreco, bool Existe, DateOnly? MudaEm, decimal? MudaPara)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public bool Falta => Existe && Valor is null && AtendimentosSemPreco > 0;

    public string Texto => Valor is { } v ? ValoresDoRepasseNaTela.Numero(v)
        : Segue is { } s && AtendimentosSemPreco == 0 ? $"segue {ValoresDoRepasseNaTela.Numero(s)}"
        : Falta ? $"sem preço · {AtendimentosSemPreco.ToString(PtBr)} atend."
        : "—";

    /// <summary>"120,00 a partir de 01/01/2027": o reajuste já cadastrado que ainda não vale no dia da tabela.</summary>
    public string? Reajuste => MudaEm is { } em && MudaPara is { } para
        ? $"{ValoresDoRepasseNaTela.Numero(para)} a partir de {em.ToString("dd/MM/yyyy", PtBr)}" : null;
}

public sealed record LinhaDePrecos(TipoCodigo Tipo, string? Especialidade, string Rotulo, bool Sublinha, IReadOnlyList<CelulaDePreco> Celulas)
{
    /// <summary>O nome inteiro, para o leitor de tela e a planilha: "Consulta (Psiquiatria)".</summary>
    public string NomeCompleto => Sublinha ? $"{RotulosEnum.De(Tipo)} ({Rotulo})" : Rotulo;
    public string Chave => $"{Tipo}|{Especialidade}";
}

/// <summary>Um preço do particular que não cabe na grade: combinação de procedimentos ou preço de um profissional só.</summary>
public sealed record CombinacaoDoParticular(int PrecoId, string Descricao, string Profissional, decimal Valor, string Vigencia, string Situacao);

public sealed record GradeDePrecos(IReadOnlyList<ColunaDePrecos> Colunas, IReadOnlyList<LinhaDePrecos> Linhas,
    IReadOnlyList<CombinacaoDoParticular> Combinacoes, int AtendimentosSemPreco);

/// <summary>Uma linha do histórico de uma célula. <paramref name="Valendo"/> é a que o balcão propõe no dia.</summary>
public sealed record PrecoNoHistorico(int Id, decimal Valor, DateOnly? De, DateOnly? Ate, bool Ativo, string Vigencia, string Situacao, bool Valendo);

public static class TabelaDePrecos
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>As linhas que a grade sempre tem, na ordem da tela.</summary>
    public static readonly TipoCodigo[] TiposDaGrade =
        [TipoCodigo.Consulta, TipoCodigo.Acupuntura, TipoCodigo.Eletroacupuntura, TipoCodigo.Bsv, TipoCodigo.Preventivo];

    public static string TextoDoPrazo(PrazoDePagamento? prazo)
        => prazo is null ? "prazo em aberto" : prazo.Dias == 1 ? "paga em 1 dia" : $"paga em {prazo.Dias.ToString(PtBr)} dias";

    /// <summary>"depois do atendimento": de quando o prazo conta, por extenso.</summary>
    public static string TextoDaReferencia(string? referencia) => referencia switch
    {
        "EnvioDoLote" => "depois do envio da cobrança",
        "Competencia" => "depois do fim do mês do atendimento",
        _ => "depois do atendimento"
    };

    /// <summary>
    /// As colunas: o Particular e os convênios ativos que são cobrados de uma operadora, por nome. O convênio desligado que ainda
    /// tem preço valendo no dia não entra: ninguém mais é atendido por ele.
    /// </summary>
    public static IReadOnlyList<ColunaDePrecos> Colunas(IEnumerable<ConvenioCadastro> catalogo, IReadOnlyDictionary<string, PrazoDePagamento> prazos)
        => catalogo.Where(c => c.Ativo && c.GeraGuia && !ContaDoPrecoERepasse.EhParticular(c.Codigo))
            .OrderBy(c => c.Nome, StringComparer.Create(PtBr, true))
            .Select(c => new ColunaDePrecos(c.Codigo, c.Nome, TextoDoPrazo(prazos.GetValueOrDefault(c.Codigo)), prazos.GetValueOrDefault(c.Codigo)))
            .Prepend(new ColunaDePrecos(RegraDoRepasse.CodigoParticular, RegraDoRepasse.NomeParticular, "no balcão", null))
            .ToList();

    /// <summary>
    /// A grade no dia. As sub-linhas de especialidade são as que têm preço em algum pagador, ou atendimento sem preço.
    /// </summary>
    public static GradeDePrecos Montar(DateOnly dia, IReadOnlyList<ColunaDePrecos> colunas, IReadOnlyList<PrecoConvenio> dosConvenios,
        IReadOnlyList<PrecoParticular> doParticular, IReadOnlyList<PrecoQueFalta> faltam, Func<string, string>? nomeDaEspecialidade = null)
    {
        var nome = nomeDaEspecialidade ?? (c => CatalogoEspecialidades.Nome(c));
        var visiveis = colunas.Select(c => c.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var convenio = dosConvenios.Where(p => p.Ativo && (p.VigenteAte is null || p.VigenteAte >= dia) && visiveis.Contains(p.ConvenioCodigo)).ToList();
        var particular = doParticular.Where(p => p.Ativo && (p.VigenteAte is null || p.VigenteAte >= dia)).ToList();
        var daGrade = particular.Where(p => TipoNaGrade(p) is not null).ToList();
        var pendentes = faltam.Where(f => visiveis.Contains(f.ConvenioCodigo)).ToList();

        var linhas = new List<LinhaDePrecos>();
        foreach (var tipo in TiposDaGrade.Append(TipoCodigo.ConsultaEspecialidade))
        {
            var especialidades = convenio.Where(p => p.Tipo == tipo && p.Especialidade is not null).Select(p => p.Especialidade!.Value.ToString())
                .Concat(pendentes.Where(f => f.Tipo == tipo && f.Especialidade is not null).Select(f => f.Especialidade!.Value.ToString()))
                .Concat(daGrade.Where(p => TipoNaGrade(p) == tipo && !string.IsNullOrWhiteSpace(p.EspecialidadeCodigo)).Select(p => p.EspecialidadeCodigo!.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(nome, StringComparer.Create(PtBr, true))
                .ToList();
            // "Consulta de especialidade" é um código à parte de poucos convênios: só aparece quando alguém o usa.
            if (tipo == TipoCodigo.ConsultaEspecialidade && especialidades.Count == 0
                && !convenio.Any(p => p.Tipo == tipo) && !pendentes.Any(f => f.Tipo == tipo)) continue;
            linhas.Add(Linha(tipo, null, RotulosEnum.De(tipo)));
            linhas.AddRange(especialidades.Select(e => Linha(tipo, e, nome(e))));
        }
        return new GradeDePrecos(colunas, linhas,
            particular.Where(p => TipoNaGrade(p) is null)
                .OrderBy(p => p.ModalidadeNome, StringComparer.Create(PtBr, true)).ThenBy(p => p.Profissional?.Rotulo).ThenBy(p => p.VigenteDe)
                .Select(p => new CombinacaoDoParticular(p.Id, Descricao(p), p.ProfissionalId is null ? PrecosParticularNaTela.TodosOsProfissionais : p.Profissional?.Rotulo ?? "(profissional removido)",
                    p.Valor, p.Vigencia, PrecosParticularNaTela.Situacao(p, dia)))
                .ToList(),
            pendentes.Sum(f => f.Atendimentos));

        LinhaDePrecos Linha(TipoCodigo tipo, string? especialidade, string rotulo)
            => new(tipo, especialidade, rotulo, especialidade is not null, colunas.Select(c => Celula(c, tipo, especialidade)).ToList());

        CelulaDePreco Celula(ColunaDePrecos coluna, TipoCodigo tipo, string? especialidade)
        {
            var existe = coluna.EhParticular
                ? tipo != TipoCodigo.ConsultaEspecialidade && ContaDoPrecoERepasse.ModalidadeDoParticular(tipo) is not null
                : especialidade is null || Embutida(especialidade) is not null;
            if (!existe) return new CelulaDePreco(null, null, 0, false, null, null);
            // O preço DESTA célula, sem o da especialidade cair no genérico: quem segue diz que segue.
            var historico = coluna.EhParticular
                ? Historico(RegraDoRepasse.CodigoParticular, tipo, especialidade, dia, [], daGrade)
                : Historico(coluna.Codigo, tipo, especialidade, dia, convenio, []);
            var valendo = historico.FirstOrDefault(h => h.Valendo);
            var proximo = historico.Where(h => h.De > dia).OrderBy(h => h.De).FirstOrDefault();
            decimal? segue = valendo is null && especialidade is not null
                ? ContaDoPrecoERepasse.Preco(coluna.Codigo, tipo, null, dia, convenio, daGrade) : null;
            var sem = coluna.EhParticular ? 0 : pendentes
                .Where(f => f.Tipo == tipo && string.Equals(f.ConvenioCodigo, coluna.Codigo, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(f.Especialidade?.ToString(), especialidade, StringComparison.OrdinalIgnoreCase))
                .Sum(f => f.Atendimentos);
            return new CelulaDePreco(valendo?.Valor, segue, sem, true, proximo?.De, proximo?.Valor);
        }
    }

    /// <summary>
    /// O tipo da linha em que o preço do particular aparece. Nulo = fica em "Combinações do particular": sessão com mais de um
    /// procedimento, modalidade criada pela clínica ou preço de um profissional só.
    /// </summary>
    public static TipoCodigo? TipoNaGrade(PrecoParticular p)
    {
        if (p.ProfissionalId is not null) return null;
        if (!string.IsNullOrWhiteSpace(p.EspecialidadeCodigo) && !PrecoParticularService.AceitaEspecialidade(p.ModalidadeCodigo)) return null;
        foreach (var tipo in TiposDaGrade)
            if (ContaDoPrecoERepasse.ModalidadeDoParticular(tipo) is { } m && string.Equals(p.ModalidadeCodigo, m.ToString(), StringComparison.OrdinalIgnoreCase))
                return tipo;
        return null;
    }

    /// <summary>
    /// Todos os preços já cadastrados para uma célula, do mais novo para o mais antigo. A especialidade é a DELA: o genérico do
    /// tipo não aparece no histórico da especialidade.
    /// </summary>
    public static IReadOnlyList<PrecoNoHistorico> Historico(string pagador, TipoCodigo tipo, string? especialidade, DateOnly dia,
        IReadOnlyList<PrecoConvenio> dosConvenios, IReadOnlyList<PrecoParticular> doParticular)
    {
        List<PrecoNoHistorico> lista;
        if (ContaDoPrecoERepasse.EhParticular(pagador))
        {
            lista = doParticular
                .Where(p => TipoNaGrade(p) is { } t && t == tipo && MesmaEspecialidade(p.EspecialidadeCodigo, especialidade))
                .Select(p => new PrecoNoHistorico(p.Id, p.Valor, p.VigenteDe, p.VigenteAte, p.Ativo, p.Vigencia, PrecosParticularNaTela.Situacao(p, dia), p.VigenteEm(dia)))
                .ToList();
        }
        else
        {
            lista = dosConvenios
                .Where(p => p.Tipo == tipo && string.Equals(p.ConvenioCodigo, pagador, StringComparison.OrdinalIgnoreCase)
                            && MesmaEspecialidade(p.Especialidade?.ToString(), especialidade))
                .Select(p => new PrecoNoHistorico(p.Id, p.Valor, p.VigenteDe, p.VigenteAte, p.Ativo, p.Vigencia, PrecosConvenioNaTela.Situacao(p, dia), p.VigenteEm(dia)))
                .ToList();
        }
        lista = lista.OrderByDescending(h => h.De ?? DateOnly.MinValue).ThenByDescending(h => h.Id).ToList();
        // Só UM vale: o reajuste mais novo entre os vigentes. O anterior sem data final foi substituído por ele.
        var valendo = lista.FirstOrDefault(h => h.Valendo)?.Id;
        return lista.Select(h => h.Valendo && h.Id != valendo ? h with { Valendo = false, Situacao = "substituído" } : h).ToList();
    }

    /// <summary>
    /// O preço que já começa exatamente nesse dia: gravar outro com a mesma data deixaria dois valendo juntos, então a tela
    /// corrige este. Nulo = é linha nova (reajuste), e o preço anterior continua valendo até a véspera.
    /// </summary>
    public static PrecoNoHistorico? OQueComecaEm(IReadOnlyList<PrecoNoHistorico> historico, DateOnly? valeDesde)
        => historico.FirstOrDefault(h => h.Ativo && h.De == valeDesde);

    /// <summary>
    /// De que dia o preço que falta precisa valer: o do primeiro atendimento sem preço daquele atendimento e convênio.
    /// Com "hoje", o preço entraria e o atendimento que o aviso mostra continuaria sem preço. Nulo = não falta nada ali.
    /// </summary>
    public static DateOnly? DesdeQuandoFalta(IReadOnlyList<PrecoQueFalta> faltam, string convenioCodigo, TipoCodigo tipo, string? especialidade)
        => faltam.Where(f => string.Equals(f.ConvenioCodigo, convenioCodigo, StringComparison.OrdinalIgnoreCase) && f.Tipo == tipo
                             && (string.IsNullOrWhiteSpace(especialidade) || f.Especialidade?.ToString() == especialidade))
            .Select(f => (DateOnly?)f.PrimeiroAtendimento).Min();

    /// <summary>
    /// "4 atendimentos dos últimos 90 dias estão sem preço: Acupuntura na Unimed. …": o aviso do topo, com o maior buraco primeiro.
    /// </summary>
    public static string TextoDaFalta(IReadOnlyList<PrecoQueFalta> faltam, GradeDePrecos grade)
    {
        var visiveis = grade.Colunas.Select(c => c.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var daqui = faltam.Where(f => visiveis.Contains(f.ConvenioCodigo)).OrderByDescending(f => f.Atendimentos).ToList();
        var total = daqui.Sum(f => f.Atendimentos);
        var quais = string.Join(", ", daqui.Take(3).Select(f => $"{f.Descricao} em {f.Convenio}"));
        var resto = daqui.Count > 3 ? $" e mais {(daqui.Count - 3).ToString(PtBr)}" : "";
        return (total == 1 ? "1 atendimento dos últimos 90 dias está sem preço: " : $"{total.ToString(PtBr)} atendimentos dos últimos 90 dias estão sem preço: ")
               + $"{quais}{resto}. {(total == 1 ? "Fica" : "Ficam")} fora do a receber e do repasse em percentual.";
    }

    /// <summary>A grade em planilha: a mesma tabela que está na tela, com o prazo como primeira linha.</summary>
    public static (string[] Cabecalho, IReadOnlyList<string[]> Linhas) Planilha(GradeDePrecos grade)
    {
        var cabecalho = grade.Colunas.Select(c => c.Nome).Prepend("Atendimento").ToArray();
        var linhas = new List<string[]> { grade.Colunas.Select(c => c.Prazo).Prepend("Prazo").ToArray() };
        linhas.AddRange(grade.Linhas.Select(l => l.Celulas.Select(c => c.Texto).Prepend(l.NomeCompleto).ToArray()));
        linhas.AddRange(grade.Combinacoes.Select(c =>
            grade.Colunas.Select((_, i) => i == 0 ? ValoresDoRepasseNaTela.Numero(c.Valor) : "")
                .Prepend(c.Profissional == PrecosParticularNaTela.TodosOsProfissionais ? c.Descricao : $"{c.Descricao} · {c.Profissional}").ToArray()));
        return (cabecalho, linhas);
    }

    private static string Descricao(PrecoParticular p)
        => PrecosParticularNaTela.EspecialidadeQueVale(p.ModalidadeCodigo, p.EspecialidadeCodigo) is null
            ? p.ModalidadeNome : $"{p.ModalidadeNome} ({p.EspecialidadeNome})";

    private static bool MesmaEspecialidade(string? a, string? b)
        => string.Equals(string.IsNullOrWhiteSpace(a) ? null : a.Trim(), string.IsNullOrWhiteSpace(b) ? null : b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>A especialidade que a tabela do convênio aceita (as do sistema). A criada pela clínica só tem preço no particular.</summary>
    public static Especialidade? Embutida(string? codigo)
        => Enum.TryParse<Especialidade>(codigo, true, out var e) && Enum.IsDefined(e) ? e : null;
}
