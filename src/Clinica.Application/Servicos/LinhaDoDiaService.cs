using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// O último dia em que a clínica trabalhou, em quatro números: quantas sessões foram lançadas, quanto
/// elas valem em convênio a preço de tabela, e quanto entrou e saiu do caixa naquele dia.
/// </summary>
public sealed record LinhaDoDia(
    DateOnly Dia,
    int SessoesDeConvenio,
    int SessoesParticulares,
    decimal ProduzidoEmConvenio,
    int GuiasSemPreco,
    decimal EntrouNoCaixa,
    decimal SaiuDoCaixa)
{
    public int Sessoes => SessoesDeConvenio + SessoesParticulares;
}

/// <summary>
/// A linha diária da Mesa da direção ("ontem a clínica…"). Três decisões:
///
/// 1. <b>O dia é o último COM MOVIMENTO antes de hoje</b>, procurado em até uma semana: na segunda
///    de manhã a linha fala de sexta (ou do sábado, se a clínica abriu), não de um domingo vazio.
///    Sem sessão nem caixa na semana inteira não há linha — silêncio é melhor que "0 sessões".
/// 2. <b>O produzido é o MESMO do Demonstrativo e da provisão</b>: mesmas sessões, mesma tabela, mesmo
///    <see cref="PrecoConvenioService.Escolher"/>. Guia sem preço fica fora e é contada.
/// 3. <b>O caixa é o REALIZADO naquele dia</b> (pela data de pagamento). Particular não ganha valor
///    "produzido": o que ele vale é o que entrou no caixa, e inventar tabela para ele seria palpite.
///
/// Só leitura, SEQUENCIAL no mesmo repositório.
/// </summary>
public sealed class LinhaDoDiaService(IClinicaRepositorio repo, PrecoConvenioService precos)
{
    public const int DiasDeBusca = 7;

    public async Task<LinhaDoDia?> UltimoDiaAsync(DateOnly hoje, CancellationToken ct = default)
    {
        var (de, ate) = (hoje.AddDays(-DiasDeBusca), hoje.AddDays(-1));
        var sessoes = await repo.SessoesDoDemonstrativoAsync(de, ate, ct);
        var lancamentos = await repo.LancamentosDatadosNoPeriodoAsync(de, ate, ct);
        var tabela = await precos.CatalogoAsync(somenteAtivos: true, ct);
        return Montar(hoje, sessoes, lancamentos, tabela);
    }

    /// <summary>A conta inteira, pura.</summary>
    public static LinhaDoDia? Montar(
        DateOnly hoje,
        IReadOnlyList<SessaoDoDemonstrativo> sessoes,
        IReadOnlyList<LancamentoDatado> lancamentos,
        IReadOnlyList<PrecoConvenio> tabela)
    {
        var (de, ate) = (hoje.AddDays(-DiasDeBusca), hoje.AddDays(-1));
        var caixa = lancamentos
            .Where(l => l.Status == StatusLancamento.Realizado && l.DataDoFluxo >= de && l.DataDoFluxo <= ate)
            .ToList();
        var doPeriodo = sessoes.Where(s => s.Data >= de && s.Data <= ate).ToList();

        var dias = doPeriodo.Select(s => s.Data).Concat(caixa.Select(l => l.DataDoFluxo)).ToList();
        if (dias.Count == 0) return null;
        var dia = dias.Max();

        int deConvenio = 0, particulares = 0, semPreco = 0;
        var produzido = 0m;
        foreach (var s in doPeriodo.Where(s => s.Data == dia))
        {
            var codigo = string.IsNullOrWhiteSpace(s.ConvenioCodigo) ? s.Convenio.ToString() : s.ConvenioCodigo;
            if (s.Particular || !CatalogoConvenios.GeraGuia(codigo)) { particulares++; continue; }
            deConvenio++;
            foreach (var guia in s.Guias.Where(c => c.Status is StatusCodigo.Aberto or StatusCodigo.Baixado))
            {
                var preco = PrecoConvenioService.Escolher(tabela, codigo, guia.Tipo, s.Data, guia.Especialidade ?? s.EspecialidadeConsulta);
                if (preco is null) semPreco++;
                else produzido += preco.Valor;
            }
        }

        var doDia = caixa.Where(l => l.DataDoFluxo == dia).ToList();
        return new LinhaDoDia(dia, deConvenio, particulares, produzido, semPreco,
            doDia.Where(l => l.Tipo == TipoLancamento.Entrada).Sum(l => l.Valor),
            doDia.Where(l => l.Tipo == TipoLancamento.Saida).Sum(l => l.Valor));
    }
}

/// <summary>O que a Mesa da direção ESCREVE sobre o último dia. Texto de tela decidido aqui, com teste.</summary>
public static class LeituraDoDia
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>"Ontem" quando é ontem; senão o dia da semana e a data, para a segunda não chamar sexta de ontem.</summary>
    public static string Quando(LinhaDoDia l, DateOnly hoje) => l.Dia == hoje.AddDays(-1)
        ? "Ontem"
        : Maiuscula(l.Dia.ToString("dddd, dd/MM", PtBr));

    private static string Maiuscula(string texto) => char.ToUpper(texto[0], PtBr) + texto[1..];

    public static string Sessoes(LinhaDoDia l) => l.Sessoes switch
    {
        0 => "nenhuma sessão lançada",
        1 => "1 sessão lançada" + Divisao(l),
        _ => $"{l.Sessoes} sessões lançadas" + Divisao(l)
    };

    private static string Divisao(LinhaDoDia l) => (l.SessoesDeConvenio, l.SessoesParticulares) switch
    {
        (0, _) => " (particular)",
        (_, 0) => " (convênio)",
        _ => $" ({l.SessoesDeConvenio} de convênio, {l.SessoesParticulares} particular{(l.SessoesParticulares == 1 ? "" : "es")})"
    };

    /// <summary>Nulo quando não houve sessão de convênio: aí não há o que dizer de tabela.</summary>
    public static string? Produzido(LinhaDoDia l)
    {
        if (l.SessoesDeConvenio == 0) return null;
        var semPreco = l.GuiasSemPreco switch
        {
            0 => "",
            1 => " (1 guia sem preço ficou fora)",
            _ => $" ({l.GuiasSemPreco} guias sem preço ficaram fora)"
        };
        return $"{l.ProduzidoEmConvenio.ToString("C2", PtBr)} produzidos em convênio a preço de tabela{semPreco}";
    }

    public static string Caixa(LinhaDoDia l) => (l.EntrouNoCaixa, l.SaiuDoCaixa) switch
    {
        (0m, 0m) => "nada passou pelo caixa",
        (_, 0m) => $"{l.EntrouNoCaixa.ToString("C2", PtBr)} entraram no caixa",
        (0m, _) => $"{l.SaiuDoCaixa.ToString("C2", PtBr)} saíram do caixa",
        _ => $"{l.EntrouNoCaixa.ToString("C2", PtBr)} entraram no caixa e {l.SaiuDoCaixa.ToString("C2", PtBr)} saíram"
    };

    /// <summary>A frase inteira, as partes separadas por " · ".</summary>
    public static string Frase(LinhaDoDia l, DateOnly hoje) =>
        $"{Quando(l, hoje)}: " + string.Join(" · ", new[] { Sessoes(l), Produzido(l), Caixa(l) }.Where(p => p is not null));
}
