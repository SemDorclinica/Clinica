using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// Uma guia do mês como a previsão a enxerga: já com o dinheiro que entrou, o que está lançado a
/// receber e o preço da tabela. Montada pelo serviço; a conta mora aqui, pura e com teste.
/// </summary>
public sealed record GuiaNaPrevisao(
    int CodigoId,
    string ConvenioCodigo,
    bool Baixada,
    decimal Recebido,
    decimal? ALancar,
    DateOnly? VencimentoLancado,
    decimal? PrecoDeTabela,
    bool Eletro = false,
    bool Obtido = false);

/// <summary>Os avisos curtos da Mesa, repetidos na Previsão: prazo não informado e preço faltando.</summary>
public sealed record AvisosDaPrevisao(IReadOnlyList<string> ConveniosSemPrazo, IReadOnlyList<string> AvisosDePreco);

/// <summary>Um horário ainda por vir, de paciente de convênio, até o fim do mês.</summary>
public sealed record AgendadoNaPrevisao(string ConvenioCodigo, decimal? PrecoDeTabela);

/// <summary>
/// O valor de uma faixa para um convênio. <see cref="Quantidade"/> conta guias; nas faixas sem
/// preço ela é a ÚNICA coisa dita — valor desconhecido nunca vira zero somado.
/// </summary>
public sealed record FaixaDoConvenio(string Convenio, decimal Valor, int Quantidade);

/// <summary>
/// A previsão do mês em faixas que NUNCA se sobrepõem: cada guia cai em exatamente uma. O total é
/// a soma das três faixas com valor; as outras duas (sem preço e agendado) ficam fora dele, de
/// propósito, e a tela as mostra à parte. <see cref="Fecha"/> é o que o teste do CI exige.
/// </summary>
public sealed record PrevisaoDeRecebimento(
    FaixaDaPrevisao JaRecebido,
    FaixaDaPrevisao ValidadoAReceber,
    FaixaDaPrevisao AApurarComPreco,
    int SemPreco,
    FaixaDaPrevisao SeTodosVierem,
    int ValidadoSemDataDePagamento,
    decimal? Meta,
    IReadOnlyList<ConvenioNaPrevisao> PorConvenio,
    FaixaDaPrevisao? EletroContada = null,
    int EletroSemSegundoCodigo = 0,
    IReadOnlyList<string>? ConveniosSemPrazo = null,
    IReadOnlyList<string>? AvisosDePreco = null)
{
    /// <summary>O que entra na conta: recebido + validado a receber + a apurar com preço.</summary>
    public decimal Total => JaRecebido.Valor + ValidadoAReceber.Valor + AApurarComPreco.Valor;

    /// <summary>Quanto da meta o total cobre, de 0 a 1+ (nulo sem meta).</summary>
    public double? FracaoDaMeta => Meta is > 0m ? (double)(Total / Meta.Value) : null;

    /// <summary>O invariante da tela: o total, a soma por convênio e a soma das faixas são o MESMO número.</summary>
    public bool Fecha =>
        Total == PorConvenio.Sum(c => c.Total)
        && JaRecebido.Valor == PorConvenio.Sum(c => c.JaRecebido)
        && ValidadoAReceber.Valor == PorConvenio.Sum(c => c.ValidadoAReceber)
        && AApurarComPreco.Valor == PorConvenio.Sum(c => c.AApurarComPreco)
        && SemPreco == PorConvenio.Sum(c => c.SemPreco);
}

public sealed record FaixaDaPrevisao(decimal Valor, int Guias);

public sealed record ConvenioNaPrevisao(
    string Convenio, decimal JaRecebido, decimal ValidadoAReceber, decimal AApurarComPreco, int SemPreco)
{
    public decimal Total => JaRecebido + ValidadoAReceber + AApurarComPreco;
}

/// <summary>A regra das faixas, pura (sem banco, sem tela).</summary>
public static class PrevisaoDeRecebimentoDoMes
{
    public static PrevisaoDeRecebimento Montar(
        IReadOnlyList<GuiaNaPrevisao> guias, IReadOnlyList<AgendadoNaPrevisao> agendados, decimal? meta,
        IReadOnlyDictionary<string, decimal>? pagamentosDoConvenio = null)
    {
        var porConvenio = new Dictionary<string, (decimal Rec, decimal Val, decimal Apu, int Sem)>(StringComparer.OrdinalIgnoreCase);
        decimal recebido = 0, validado = 0, apurar = 0;
        int nRecebido = 0, nValidado = 0, nApurar = 0, semPreco = 0, validadoSemData = 0;
        // Eletro: item próprio, só conta com o 2º código OBTIDO (baixa ou número real da guia); sem ele não há item (#15).
        decimal eletroValor = 0; int nEletro = 0, eletroSemSegundo = 0;

        foreach (var g in guias)
        {
            if (g.Eletro && !g.Baixada && !g.Obtido && g.Recebido <= 0m)
            {
                eletroSemSegundo++;
                continue;
            }
            porConvenio.TryGetValue(g.ConvenioCodigo, out var c);
            var antes = c.Rec + c.Val + c.Apu;
            if (g.Recebido > 0m)
            {
                // Já entrou dinheiro nesta guia: a guia é do "recebido", seja qual for o resto.
                recebido += g.Recebido; nRecebido++; c.Rec += g.Recebido;
            }
            else if (g.Baixada)
            {
                // Validada (baixada): o valor lançado a receber vale mais que a tabela, que é a proposta.
                var v = g.ALancar is > 0m ? g.ALancar : g.PrecoDeTabela;
                if (v is > 0m)
                {
                    validado += v.Value; nValidado++; c.Val += v.Value;
                    if (g.ALancar is > 0m ? g.VencimentoLancado is null : true) validadoSemData++;
                }
                else { semPreco++; c.Sem++; }
            }
            else if (g.PrecoDeTabela is > 0m)
            {
                apurar += g.PrecoDeTabela.Value; nApurar++; c.Apu += g.PrecoDeTabela.Value;
            }
            else { semPreco++; c.Sem++; }
            porConvenio[g.ConvenioCodigo] = c;
            if (g.Eletro && c.Rec + c.Val + c.Apu > antes) { eletroValor += c.Rec + c.Val + c.Apu - antes; nEletro++; }
        }

        // O pagamento do convênio registrado pelo mês (Demonstrativos, sem guia): quita primeiro o que
        // estava "a apurar", depois o validado; o que sobrar é recebido a mais. O total só cresce pelo excedente.
        foreach (var (codigo, pago) in pagamentosDoConvenio ?? new Dictionary<string, decimal>())
        {
            if (pago <= 0m) continue;
            porConvenio.TryGetValue(codigo, out var c);
            var doApurar = Math.Min(c.Apu, pago);
            var doValidado = Math.Min(c.Val, pago - doApurar);
            c.Apu -= doApurar; apurar -= doApurar;
            c.Val -= doValidado; validado -= doValidado;
            c.Rec += pago; recebido += pago;
            porConvenio[codigo] = c;
        }

        var seVierem = agendados.Where(a => a.PrecoDeTabela is > 0m).ToList();
        var linhas = porConvenio
            .Select(kv => new ConvenioNaPrevisao(CatalogoConvenios.NomeOuCodigo(kv.Key), kv.Value.Rec, kv.Value.Val, kv.Value.Apu, kv.Value.Sem))
            .OrderByDescending(l => l.Total).ThenByDescending(l => l.SemPreco).ThenBy(l => l.Convenio)
            .ToList();

        return new PrevisaoDeRecebimento(
            new FaixaDaPrevisao(recebido, nRecebido),
            new FaixaDaPrevisao(validado, nValidado),
            new FaixaDaPrevisao(apurar, nApurar),
            semPreco,
            new FaixaDaPrevisao(seVierem.Sum(a => a.PrecoDeTabela!.Value), seVierem.Count),
            validadoSemData,
            meta is > 0m ? meta : null,
            linhas,
            new FaixaDaPrevisao(eletroValor, nEletro),
            eletroSemSegundo);
    }
}
