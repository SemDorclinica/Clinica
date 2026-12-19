using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>A situação do repasse de um profissional no mês, pelo ATENDIMENTO.</summary>
public enum SituacaoDoRepasseDoMes { SemRegra, SemValor, AApurar, Apurado }

/// <summary>
/// Um item do repasse do mês: um código de convênio (atendimento × tipo, ao preço da tabela) ou uma
/// sessão particular (pelo que entrou). <see cref="Regra"/> nula = nenhuma regra alcança o item;
/// <see cref="BaseDaRegra"/> é a base da regra que o alcançou.
/// </summary>
public sealed record ItemDoRepasseDoMes(
    int AtendimentoId, DateOnly Data, string Paciente, string Convenio, string Tipo,
    decimal Base, decimal Valor, string? Regra,
    string ConvenioCodigo = "", TipoCodigo? TipoCodigo = null, BaseRepasse? BaseDaRegra = null,
    string? Motivo = null, IReadOnlyList<ParteDoItemDoRepasse>? Partes = null, string? Nota = null,
    bool DeOutroMes = false)
{
    /// <summary>
    /// O que a apuração grava deste item (D94): o código de convênio, cada pagamento particular ou a sessão
    /// de pacote, cada um com a chave que impede pagar duas vezes. Vazio no item que só está na lista.
    /// </summary>
    public IReadOnlyList<ParteDoItemDoRepasse> PartesGravadas => Partes ?? [];

    /// <summary>Código de convênio sem preço na tabela na data: base zero não é atendimento de valor zero.</summary>
    public bool SemPreco => TipoCodigo is not null && Base <= 0m;

    /// <summary>
    /// Sessão particular atendida e ainda não paga: aparece com R$ 0,00 (D94). O item com <see cref="Motivo"/>
    /// está na lista para a sessão não sumir, fora do valor: não é sem regra nem sem preço.
    /// </summary>
    public bool AguardandoPagamento => Motivo == ContaDoRepasseDoMes.MotivoAguardandoPagamento;
}

/// <summary>
/// Uma linha que a apuração grava em <c>ItensRepasseApurado</c> (D94): a chave (<c>C:</c> código, <c>P:</c>
/// pagamento, <c>S:</c> sessão de pacote), o que conta para a regra e o repasse dela.
/// </summary>
public sealed record ParteDoItemDoRepasse(string Chave, int? CodigoFaturamentoId, int? LancamentoFinanceiroId, decimal Base, decimal Valor);

/// <summary>
/// Um profissional no repasse do mês (Gerente v2, 18/12/2026: "repasse por atendimento"). A regra é
/// escolhida ITEM A ITEM — convênio, tipo e modalidade, vigente no dia do atendimento, a mesma escolha
/// do repasse (<c>RegraDoRepasse.EscolherRegra</c>) —, porque as regras da clínica são por
/// convênio. A apuração, quando já feita, é a que vale: o valor gravado não muda.
/// </summary>
public sealed record LinhaDoRepasseDoMes(
    int ProfissionalId, string Profissional, IReadOnlyList<ItemDoRepasseDoMes> Itens, RepasseApurado? Apuracao)
{
    /// <summary>As sessões ATENDIDAS no mês: o pagamento de sessão de mês já apurado conta à parte (D94).</summary>
    public int Sessoes => Itens.Where(i => !i.DeOutroMes).Select(i => i.AtendimentoId).Distinct().Count();

    /// <summary>
    /// Pagamentos de sessões de meses já apurados que entram neste mês (D94): a sessão particular paga depois
    /// da apuração do mês dela entra no primeiro mês aberto, com o motivo "Paga depois da apuração de …".
    /// </summary>
    public int SessoesDeMesesApurados => Itens.Where(i => i.DeOutroMes).Select(i => i.AtendimentoId).Distinct().Count();

    /// <summary>As sessões de pacote que ficam com R$ 0,00 porque a regra não tem valor por sessão (D94).</summary>
    public int SessoesDePacoteSemValor => Itens.Count(i => i.Motivo == ContaDoRepasseDoMes.MotivoSessaoDePacote);
    public decimal Base => Itens.Sum(i => i.Base);
    public decimal Calculado => Itens.Sum(i => i.Valor);
    public int ItensSemRegra => NoValor.Count(i => i.Regra is null);

    /// <summary>Os itens que o Apurar paga: fora os que só estão na lista pelo motivo (D94).</summary>
    private IEnumerable<ItemDoRepasseDoMes> NoValor => Itens.Where(i => i.Motivo is null);

    /// <summary>As sessões que o Apurar paga e grava na apuração: as do mês, menos as que só estão na lista pelo motivo (D94).</summary>
    public int SessoesNoValor => NoValor.Select(i => i.AtendimentoId).Distinct().Count();

    /// <summary>As sessões de convênio com código sem preço na tabela: a linha e o Apurar dizem quantas (D98).</summary>
    public int SessoesSemPreco => Itens.Where(i => i.SemPreco).Select(i => i.AtendimentoId).Distinct().Count();

    /// <summary>As sessões particulares atendidas e ainda não pagas: a linha e o Apurar dizem quantas (D94).</summary>
    public int SessoesAguardandoPagamento => Itens.Where(i => i.AguardandoPagamento).Select(i => i.AtendimentoId).Distinct().Count();

    /// <summary>Das sessões sem preço, as que a regra de percentual pagaria com R$ 0,00: o Apurar recusa (D98).</summary>
    public int SessoesSemPrecoNoPercentual => Itens
        .Where(i => i.SemPreco && i.BaseDaRegra == BaseRepasse.PercentualDaReceita)
        .Select(i => i.AtendimentoId).Distinct().Count();

    public string RegraDescricao
    {
        get
        {
            if (Apuracao?.RegraDescricao is { Length: > 0 } gravada) return gravada;
            var regras = NoValor.Where(i => i.Regra is not null).Select(i => i.Regra!).Distinct().ToList();
            return regras.Count switch { 0 => "—", 1 => regras[0], _ => $"{regras.Count} regras" };
        }
    }

    public SituacaoDoRepasseDoMes Situacao =>
        Apuracao is not null ? SituacaoDoRepasseDoMes.Apurado
        : NoValor.Any() && ItensSemRegra == NoValor.Count() ? SituacaoDoRepasseDoMes.SemRegra
        : Calculado <= 0m ? SituacaoDoRepasseDoMes.SemValor
        : SituacaoDoRepasseDoMes.AApurar;

    /// <summary>O que a clínica deve a este profissional pelo mês: o apurado, ou o calculado enquanto não apurou.</summary>
    public decimal Valor => Apuracao?.Valor ?? Calculado;

    public bool PodeApurar => Situacao == SituacaoDoRepasseDoMes.AApurar;
}

public sealed record ResumoDoRepasseDoMes(decimal Total, decimal Apurado, decimal AApurar, int Sessoes, int SemRegra);

public static class ContaDoRepasseDoMes
{
    /// <summary>
    /// O valor do item pela regra. Fixo: uma vez por SESSÃO quando os itens dela caem na MESMA regra
    /// (acupuntura + eletro numa regra geral pagam uma vez); regras diferentes pagam cada uma.
    /// Percentual: sobre a base do item.
    /// </summary>
    public static decimal Valor(RegraRepasse regra, decimal baseDoItem, bool fixoJaPagoNaSessao)
        => regra.Base == BaseRepasse.ValorPorAtendimento
            ? fixoJaPagoNaSessao ? 0m : Math.Round(regra.ValorPorAtendimento ?? 0m, 2, MidpointRounding.AwayFromZero)
            : Math.Round(baseDoItem * (regra.Percentual ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero);

    public static ResumoDoRepasseDoMes Resumir(IReadOnlyList<LinhaDoRepasseDoMes> linhas) => new(
        linhas.Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.Apurado).Sum(l => l.Valor),
        linhas.Where(l => l.Situacao == SituacaoDoRepasseDoMes.AApurar).Sum(l => l.Valor),
        linhas.Sum(l => l.Sessoes),
        linhas.Count(l => l.ItensSemRegra > 0 && l.Situacao != SituacaoDoRepasseDoMes.Apurado));

    /// <summary>O aviso da linha: "1 sessão de convênio sem preço na tabela" (D98).</summary>
    public static string SemPreco(int sessoes)
        => sessoes == 1 ? "1 sessão de convênio sem preço na tabela" : $"{sessoes} sessões de convênio sem preço na tabela";

    /// <summary>O motivo do item da sessão particular atendida e ainda não paga (D94).</summary>
    public const string MotivoAguardandoPagamento = "Aguardando pagamento";

    /// <summary>
    /// O motivo do item da sessão debitada de pacote, sem recebimento ligado a ela: o dinheiro mora no
    /// pacote, e o repasse não o divide por sessão (D94).
    /// </summary>
    public const string MotivoSessaoDePacote = "Sessão de pacote";

    /// <summary>
    /// A nota do pagamento que chegou depois da apuração do mês da sessão e entra neste mês (D94, passo 3):
    /// "Paga depois da apuração de dezembro de 2026".
    /// </summary>
    public static string PagaDepoisDaApuracao(DateOnly mesDaSessao)
        => $"Paga depois da apuração de {NomeDoMes(mesDaSessao)}";

    /// <summary>
    /// O motivo, no mês já apurado, da sessão cujo pagamento chegou depois da apuração (D94, passo 3):
    /// "Paga depois da apuração: entra no repasse de janeiro de 2027".
    /// </summary>
    public static string EntraNoRepasseDe(DateOnly mesDeEntrada)
        => $"Paga depois da apuração: entra no repasse de {NomeDoMes(mesDeEntrada)}";

    /// <summary>O motivo da sessão cujo pagamento já está no repasse de outro mês (D94, passo 2).</summary>
    public static string PagaNoRepasseDe(DateOnly mes) => $"Paga no repasse de {NomeDoMes(mes)}";

    /// <summary>A nota da sessão de pacote que a regra de valor fixo paga (D94, decisão do Lucas em 19/12).</summary>
    public const string NotaSessaoDePacote = "Sessão de pacote, pelo valor fixo da regra";

    /// <summary>
    /// O aviso da linha (D94): a sessão de pacote só tem repasse por uma regra de valor por sessão, que o gerente
    /// configura em Regras de repasse; na de percentual ela não tem base e fica com R$ 0,00.
    /// </summary>
    public static string SessoesDePacoteSemValor(int sessoes)
        => (sessoes == 1 ? "1 sessão de pacote sem valor por sessão na regra" : $"{sessoes} sessões de pacote sem valor por sessão na regra");

    /// <summary>O aviso da linha (D94): "1 sessão de mês já apurado, paga depois da apuração".</summary>
    public static string PagasDepoisDaApuracao(int sessoes)
        => sessoes == 1 ? "1 sessão de mês já apurado, paga depois da apuração"
            : $"{sessoes} sessões de meses já apurados, pagas depois da apuração";

    /// <summary>"dezembro de 2026", em pt-BR fixo.</summary>
    public static string NomeDoMes(DateOnly mes) => mes.ToString("MMMM 'de' yyyy", PtBr);

    /// <summary>O aviso da linha: "1 sessão particular aguardando pagamento" (D94).</summary>
    public static string AguardandoPagamento(int sessoes)
        => sessoes == 1 ? "1 sessão particular aguardando pagamento" : $"{sessoes} sessões particulares aguardando pagamento";

    /// <summary>A frase da confirmação do Apurar: "2 sessões particulares aguardando pagamento ficam de fora." (D94).</summary>
    public static string AguardandoPagamentoNoApurar(int sessoes)
        => $"{AguardandoPagamento(sessoes)} {(sessoes == 1 ? "fica" : "ficam")} de fora.";

    /// <summary>
    /// A recusa do Apurar, dita também na tela antes dele: a regra de percentual sobre um código sem preço
    /// pagaria R$ 0,00, e a apuração fecha o mês do profissional (D98).
    /// </summary>
    public static string MensagemSemPrecoNoPercentual(int sessoes)
        => (sessoes == 1 ? "1 sessão de convênio está sem preço" : $"{sessoes} sessões de convênio estão sem preço")
           + " na Tabela de preço, e a regra de percentual pagaria R$ 0,00 por "
           + (sessoes == 1 ? "ela" : "elas") + ". Cadastre o preço antes de apurar.";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static readonly IReadOnlyList<string> CabecalhoCsv =
        ["Profissional", "Data", "Paciente", "Convênio", "Tipo", "Base", "Regra", "Repasse", "Situação"];

    /// <summary>
    /// A planilha do repasse do mês: uma linha por item (o que se confere com o profissional) e, depois
    /// dos itens de cada um, a linha "Total" com as sessões e o valor que a clínica deve — o APURADO
    /// quando a apuração existe (o gravado manda, mesmo que a tabela tenha mudado depois), senão o
    /// calculado. Item sem regra sai com "sem regra" e repasse zero, como na tela. Base zero de convênio
    /// é "sem preço": convênio sem preço na tabela não é atendimento de valor zero. O item com motivo
    /// (a sessão particular aguardando pagamento, D94) leva o motivo na Situação; o pagamento de mês já apurado
    /// e a sessão de pacote pela regra fixa levam a nota.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> LinhasCsv(IEnumerable<LinhaDoRepasseDoMes> linhas)
    {
        var saida = new List<IReadOnlyList<string>>();
        foreach (var l in linhas)
        {
            var situacao = Rotulo(l.Situacao);
            foreach (var i in l.Itens.OrderBy(i => i.Data).ThenBy(i => i.Paciente, StringComparer.CurrentCulture))
                saida.Add([l.Profissional, i.Data.ToString("dd/MM/yyyy", PtBr), i.Paciente, i.Convenio, i.Tipo,
                    i.Motivo is null && i.Nota is null && i.Base <= 0m ? "sem preço" : Dinheiro(i.Base), i.Regra ?? "sem regra", Dinheiro(i.Valor), i.Motivo ?? i.Nota ?? situacao]);
            saida.Add([l.Profissional, "Total", $"{l.Sessoes.ToString(PtBr)} sessões", "", "",
                Dinheiro(l.Apuracao?.BaseCalculo ?? l.Base), l.RegraDescricao,
                l.Situacao == SituacaoDoRepasseDoMes.SemRegra ? "—" : Dinheiro(l.Valor), situacao]);
        }
        return saida;
    }

    private static string Dinheiro(decimal v) => v.ToString("C", PtBr);

    public static string Rotulo(SituacaoDoRepasseDoMes s) => s switch
    {
        SituacaoDoRepasseDoMes.Apurado => "Apurado",
        SituacaoDoRepasseDoMes.SemRegra => "Sem regra",
        SituacaoDoRepasseDoMes.SemValor => "Sem valor",
        _ => "A apurar"
    };

    public static string Tom(SituacaoDoRepasseDoMes s) => s switch
    {
        SituacaoDoRepasseDoMes.Apurado => "sucesso",
        SituacaoDoRepasseDoMes.SemRegra => "perigo",
        SituacaoDoRepasseDoMes.SemValor => "neutro",
        _ => "aviso"
    };
}
