using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

// ============================================================================================
// A CONTA "PREÇO → REPASSE → FICA PARA A CLÍNICA" (21/12/2026, nova Gestão): a mesma nas duas gavetas,
// a do valor do repasse (um profissional, vários pagadores) e a do preço (um pagador, vários profissionais).
//
// Nada de conta nova: o preço é o que o balcão propõe (PrecoConvenioService.Escolher e
// PrecoParticularService.Escolher), a regra é a que o repasse do mês escolhe (RegraDoRepasse) e o valor é o que
// ela paga (ContaDoRepasseDoMes.Valor). É a conta de UM atendimento daquele tipo; a sessão com dois códigos soma
// as duas linhas. Imposto e taxa de cartão não entram aqui: moram em Resultados.
// ============================================================================================

/// <summary>O valor digitado de um repasse: em reais por atendimento ou em percentual do produzido.</summary>
public readonly record struct NumeroDoRepasse(decimal Numero, bool EmPercentual);

/// <summary>Uma linha da conta: o preço, o que vai ao profissional e o que fica. Nulos = não dá para calcular.</summary>
public sealed record LinhaDaContaDaClinica(string Chave, string Rotulo, decimal? Preco, decimal? Repasse, string TextoDoRepasse)
{
    public decimal? Fica => Preco is { } p && Repasse is { } r ? p - r : null;

    /// <summary>Que parte do preço fica, em %. Nulo sem preço.</summary>
    public decimal? PercentualQueFica => Preco is > 0m && Fica is { } f ? Math.Round(f / Preco.Value * 100m, 1, MidpointRounding.AwayFromZero) : null;

    /// <summary>Fica menos de <see cref="ContaDoPrecoERepasse.PisoDoAviso"/>% do preço (ou o repasse passa do preço).</summary>
    public bool FicaPouco => Preco is > 0m && Fica is { } f && f < Preco.Value * ContaDoPrecoERepasse.PisoDoAviso / 100m;
}

public static class ContaDoPrecoERepasse
{
    /// <summary>Abaixo deste percentual do preço, a linha avisa. É aviso para olhar, nunca trava.</summary>
    public const decimal PisoDoAviso = 20m;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A linha de um preço com a regra que o alcança (nula = ninguém definiu o valor).</summary>
    public static LinhaDaContaDaClinica Linha(string chave, string rotulo, decimal? preco, RegraRepasse? regra)
    {
        if (regra is null) return new LinhaDaContaDaClinica(chave, rotulo, preco, null, "sem valor definido");
        // O percentual sem preço não tem conta; o valor em reais não depende do preço.
        decimal? repasse = regra.Base == BaseRepasse.PercentualDaReceita && preco is null
            ? null : ContaDoRepasseDoMes.Valor(regra, preco ?? 0m, false);
        var texto = ValoresDoRepasseNaTela.Curto(regra);
        if (regra.Base == BaseRepasse.PercentualDaReceita && repasse is { } r) texto = $"{ValoresDoRepasseNaTela.Numero(r)} ({texto})";
        return new LinhaDaContaDaClinica(chave, rotulo, preco, repasse, texto);
    }

    /// <summary>
    /// A modalidade do particular que corresponde ao tipo. A eletro não tem: no particular ela é cobrada na sessão
    /// "Acupuntura + eletroacupuntura", um preço só.
    /// </summary>
    public static ModalidadeAtendimento? ModalidadeDoParticular(TipoCodigo tipo) => tipo switch
    {
        TipoCodigo.Consulta or TipoCodigo.ConsultaEspecialidade => ModalidadeAtendimento.Consulta,
        TipoCodigo.Acupuntura => ModalidadeAtendimento.AcupunturaSimples,
        TipoCodigo.Bsv => ModalidadeAtendimento.BsvApenas,
        _ => null
    };

    /// <summary>O preço de um pagador para o tipo no dia: a tabela do convênio ou a do particular.</summary>
    public static decimal? Preco(string pagador, TipoCodigo tipo, string? especialidade, DateOnly dia,
        IReadOnlyList<PrecoConvenio> dosConvenios, IReadOnlyList<PrecoParticular> doParticular, int? profissionalId = null)
    {
        if (EhParticular(pagador))
            return ModalidadeDoParticular(tipo) is { } m
                ? PrecoParticularService.Escolher(doParticular, m.ToString(), m, especialidade, dia, profissionalId)?.Valor : null;
        Especialidade? embutida = Enum.TryParse<Especialidade>(especialidade, true, out var e) ? e : null;
        return PrecoConvenioService.Escolher(dosConvenios, pagador, tipo, dia, embutida)?.Valor;
    }

    /// <summary>
    /// A regra do profissional que paga aquele atendimento, a mesma escolha do repasse do mês. A consulta particular é sempre do
    /// tipo Consulta, com ou sem especialidade (D239): perguntada como consulta de especialidade, a gaveta mostrava o valor de
    /// "Qualquer especialidade" (90,00) e a sessão pagava o da Consulta (60,00).
    /// </summary>
    public static RegraRepasse? Regra(string pagador, TipoCodigo tipo, string? especialidade, DateOnly dia,
        IReadOnlyList<RegraRepasse> regras, int profissionalId)
        => EhParticular(pagador)
            ? RegraDoRepasse.EscolherRegraParticular(regras, profissionalId, dia, [RegraDoRepasse.CodigoParticular],
                tipo == TipoCodigo.ConsultaEspecialidade ? TipoCodigo.Consulta : tipo, null, especialidade)
            : RegraDoRepasse.EscolherRegra(regras, profissionalId, dia, [pagador], tipo, null, especialidade);

    /// <summary>
    /// A gaveta do REPASSE: um profissional e um tipo, uma linha por pagador que tem preço. O Particular primeiro, depois os
    /// convênios por nome.
    /// </summary>
    public static IReadOnlyList<LinhaDaContaDaClinica> PorPagador(int profissionalId, TipoCodigo tipo, string? especialidade, DateOnly dia,
        IReadOnlyList<RegraRepasse> regras, IReadOnlyList<PrecoConvenio> dosConvenios, IReadOnlyList<PrecoParticular> doParticular,
        IEnumerable<(string Codigo, string Nome)> convenios)
        => convenios
            .Where(c => !EhParticular(c.Codigo))
            .OrderBy(c => c.Nome, StringComparer.Create(PtBr, true))
            .Prepend((Codigo: RegraDoRepasse.CodigoParticular, Nome: RegraDoRepasse.NomeParticular))
            .Select(c => (c.Codigo, c.Nome, Preco: Preco(c.Codigo, tipo, especialidade, dia, dosConvenios, doParticular, profissionalId)))
            .Where(c => c.Preco is not null)
            .Select(c => Linha(c.Codigo, c.Nome, c.Preco, Regra(c.Codigo, tipo, especialidade, dia, regras, profissionalId)))
            .ToList();

    /// <summary>
    /// A gaveta do PREÇO: um pagador e um tipo, uma linha por profissional com valor definido para ele.
    /// <paramref name="preco"/> é o da tela (o digitado e ainda não gravado, ou o da tabela). No particular, o profissional com
    /// preço só dele usa o dele.
    /// </summary>
    public static IReadOnlyList<LinhaDaContaDaClinica> PorProfissional(string pagador, TipoCodigo tipo, string? especialidade, DateOnly dia,
        decimal? preco, IReadOnlyList<RegraRepasse> regras, IEnumerable<Profissional> profissionais, IReadOnlyList<PrecoParticular> doParticular)
        => profissionais
            .Where(p => p.Ativo)
            .OrderBy(p => p.Ordem).ThenBy(p => p.Rotulo, StringComparer.Create(PtBr, true))
            .Select(p => (Profissional: p, Regra: Regra(pagador, tipo, especialidade, dia, regras, p.Id)))
            .Where(x => x.Regra is not null)
            .Select(x => Linha(x.Profissional.Id.ToString(CultureInfo.InvariantCulture), x.Profissional.Rotulo,
                (EhParticular(pagador) ? PrecoSoDele(x.Profissional.Id, tipo, especialidade, dia, doParticular) : null) ?? preco, x.Regra))
            .ToList();

    private static decimal? PrecoSoDele(int profissionalId, TipoCodigo tipo, string? especialidade, DateOnly dia, IReadOnlyList<PrecoParticular> doParticular)
        => ModalidadeDoParticular(tipo) is { } m
           && PrecoParticularService.Escolher(doParticular, m.ToString(), m, especialidade, dia, profissionalId) is { ProfissionalId: not null } dele
            ? dele.Valor : null;

    /// <summary>
    /// As regras do profissional como ficariam com o que está digitado na célula (o valor padrão e as exceções por convênio),
    /// para a gaveta mostrar a conta ANTES de salvar. Nada é gravado.
    /// </summary>
    public static IReadOnlyList<RegraRepasse> ComACelula(IReadOnlyList<RegraRepasse> regras, int profissionalId, TipoCodigo tipo,
        string? especialidade, NumeroDoRepasse? padrao, IEnumerable<(string Convenio, NumeroDoRepasse Numero)> excecoes)
    {
        var esp = string.IsNullOrWhiteSpace(especialidade) ? null : especialidade.Trim();
        RegraRepasse Nova(string? convenio, NumeroDoRepasse n) => new()
        {
            ProfissionalId = profissionalId, TipoGuia = tipo, ConvenioCodigo = convenio, EspecialidadeCodigo = esp, Ativa = true,
            Base = n.EmPercentual ? BaseRepasse.PercentualDaReceita : BaseRepasse.ValorPorAtendimento,
            Percentual = n.EmPercentual ? n.Numero : null, ValorPorAtendimento = n.EmPercentual ? null : n.Numero
        };
        var lista = regras.Where(r => !(r.ProfissionalId == profissionalId && ValoresDoRepasseNaTela.EscritaPelaGrade(r) && r.TipoGuia == tipo
            && string.Equals(string.IsNullOrWhiteSpace(r.EspecialidadeCodigo) ? null : r.EspecialidadeCodigo.Trim(), esp, StringComparison.OrdinalIgnoreCase))).ToList();
        if (padrao is { } p) lista.Add(Nova(null, p));
        lista.AddRange(excecoes.Select(e => Nova(e.Convenio, e.Numero)));
        return lista;
    }

    public static bool EhParticular(string? codigo)
        => string.Equals(codigo?.Trim(), RegraDoRepasse.CodigoParticular, StringComparison.OrdinalIgnoreCase)
           || string.Equals(codigo?.Trim(), ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase);
}
