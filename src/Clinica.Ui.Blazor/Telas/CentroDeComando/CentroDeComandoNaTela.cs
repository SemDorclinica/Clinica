using Clinica.Application.CentroDeComando;
using Clinica.Ui.Blazor.Hospedagem;

namespace Clinica.Ui.Blazor.Telas.CentroDeComando;

/// <summary>
/// O que o centro de comando AFIRMA na tela — títulos, explicações, o texto do valor incompleto,
/// o agrupamento das linhas de origem. Puro e com teste (CentroDeComandoNaTelaTests): a tela só desenha.
/// </summary>
public static class CentroDeComandoNaTela
{
    /// <summary>Quantas linhas de origem aparecem antes do "Mostrar mais".</summary>
    public const int LinhasPorVez = 40;

    public static string Titulo(IndicadorExecutivo i) => i switch
    {
        IndicadorExecutivo.Produzido => "Produzido",
        IndicadorExecutivo.Projetado => "Projetado",
        IndicadorExecutivo.AReceber => "A receber estimado",
        IndicadorExecutivo.Recebido => "Recebido",
        IndicadorExecutivo.Parado => "Parado em pendência",
        IndicadorExecutivo.RepasseDevido => "Repasse devido",
        _ => i.ToString(),
    };

    /// <summary>A frase que diz de onde o número vem — a mesma no cartão e no detalhe.</summary>
    public static string Explicacao(IndicadorExecutivo i) => i switch
    {
        IndicadorExecutivo.Produzido =>
            "Sessões realizadas no mês, pelo preço da tabela no dia da sessão. Não depende de baixa de guia.",
        IndicadorExecutivo.Projetado =>
            "O produzido mais os horários ainda agendados de hoje até o fim do mês. Falta, cancelamento e substituição ficam de fora.",
        IndicadorExecutivo.AReceber =>
            "Para cada sessão realizada no mês: o valor dela menos o que já entrou ligado a ela. Estimativa, não é conta a receber oficial.",
        IndicadorExecutivo.Recebido =>
            "Entradas realizadas com pagamento no mês, de qualquer origem.",
        IndicadorExecutivo.Parado =>
            "Horários de dias passados ainda sem desfecho, guias a faturar com a data vencida, glosas sem recurso e não conformidades das sessões do mês.",
        IndicadorExecutivo.RepasseDevido =>
            "Fechamentos de repasse conferidos e não cancelados cuja saída ainda não foi paga, de qualquer competência.",
        _ => string.Empty,
    };

    public static string Icone(IndicadorExecutivo i) => i switch
    {
        IndicadorExecutivo.Produzido => "ok",
        IndicadorExecutivo.Projetado => "calendario",
        IndicadorExecutivo.AReceber => "relogio",
        IndicadorExecutivo.Recebido => "entrada",
        IndicadorExecutivo.Parado => "alerta",
        IndicadorExecutivo.RepasseDevido => "repasse",
        _ => "resultado",
    };

    /// <summary>O valor do cartão: o total conhecido. Nunca "R$ 0,00" quando nada pôde ser apurado.</summary>
    public static string Valor(IndicadorApurado a)
        => a.Conhecido == 0 && a.NaoApurados > 0 ? "não apurado" : Formato.Dinheiro(a.Conhecido);

    /// <summary>A nota do cartão: quantos itens e, quando há, quantas partes ficaram sem preço.</summary>
    public static string Nota(IndicadorApurado a)
    {
        var itens = a.Tipo switch
        {
            IndicadorExecutivo.Produzido => Plural(a.Quantidade, "sessão realizada", "sessões realizadas"),
            IndicadorExecutivo.Projetado => Plural(a.Quantidade, "sessão no mês", "sessões no mês"),
            IndicadorExecutivo.AReceber => Plural(a.Quantidade, "sessão com saldo", "sessões com saldo"),
            IndicadorExecutivo.Recebido => Plural(a.Quantidade, "entrada", "entradas"),
            IndicadorExecutivo.Parado => Plural(a.Quantidade, "item parado", "itens parados"),
            IndicadorExecutivo.RepasseDevido => Plural(a.Quantidade, "fechamento em aberto", "fechamentos em aberto"),
            _ => a.Quantidade.ToString(Formato.PtBr),
        };
        return a.NaoApurados == 0 ? itens : $"{itens} · {Plural(a.NaoApurados, "parte sem preço", "partes sem preço")}";
    }

    public static string Plural(int n, string um, string varios)
        => n == 1 ? $"1 {um}" : $"{n.ToString(Formato.PtBr)} {varios}";

    public static string ValorDaLinha(LinhaDaOrigem l) => l.Valor is { } v ? Formato.Dinheiro(v) : "não apurado";

    /// <summary>As linhas agrupadas pela origem, na ordem em que a origem aparece primeiro.</summary>
    public static IReadOnlyList<(string Origem, int Quantidade, decimal Conhecido, int SemPreco, string Destino)> Grupos(
        IEnumerable<LinhaDaOrigem> linhas)
        => linhas.GroupBy(l => l.Origem)
            .Select(g => (g.Key, g.Count(), g.Sum(l => l.Valor ?? 0), g.Count(l => l.Valor is null), g.First().Destino))
            .ToList();

    /// <summary>
    /// O nível 1 da janela da origem: as linhas agrupadas pela origem e, quando o número tem uma
    /// origem só (o Produzido é todo "Sessão realizada"), pelo pagador — "Unimed · 41 sessões".
    /// A ordem é a da primeira aparição; o grupo leva a chave para o nível 2 filtrar as linhas.
    /// </summary>
    public static IReadOnlyList<GrupoDaOrigem> Nivel1(IReadOnlyList<LinhaDaOrigem> linhas)
    {
        var porPagador = linhas.Select(l => l.Origem).Distinct().Count() == 1;
        return linhas.GroupBy(l => porPagador ? l.Pagador : l.Origem)
            .Select(g => new GrupoDaOrigem(g.Key, porPagador, g.Count(), g.Sum(l => l.Valor ?? 0), g.Count(l => l.Valor is null), g.First().Destino))
            .ToList();
    }

    /// <summary>As linhas de um grupo do nível 1, na ordem em que vieram.</summary>
    public static IReadOnlyList<LinhaDaOrigem> LinhasDoGrupo(IReadOnlyList<LinhaDaOrigem> linhas, GrupoDaOrigem grupo)
        => linhas.Where(l => (grupo.PorPagador ? l.Pagador : l.Origem) == grupo.Rotulo).ToList();

    /// <summary>O valor de um grupo: o conhecido e, quando há, quantas partes ficaram sem preço.</summary>
    public static string ValorDoGrupo(GrupoDaOrigem g)
        => g.SemPreco == 0 ? Formato.Dinheiro(g.Conhecido)
            : g.Conhecido == 0 ? "não apurado"
            : $"{Formato.Dinheiro(g.Conhecido)} + {g.SemPreco.ToString(Formato.PtBr)} sem preço";

    /// <summary>O rótulo curto da linha no caminho do nível 3: "04/12 · Sessão realizada".</summary>
    public static string RotuloDaLinha(LinhaDaOrigem l) => $"{Formato.DataCurta(l.Data)} · {l.Origem}";

    /// <summary>O rótulo do botão que abre a tela dona — o nome do menu de hoje, para a pessoa reconhecer.</summary>
    public static string RotuloDoDestino(string chave)
        => CatalogoDeRecursosDoGerente.Buscar(chave) is { } r ? r.Rotulo : chave;

    /// <summary>Os recursos de uma área, na ordem declarada, só os que este aplicativo tem.</summary>
    public static IReadOnlyList<RecursoDoGerente> RecursosDaArea(AreaDoCentro area, Func<string, bool> existe)
        => area.Recursos.Select(CatalogoDeRecursosDoGerente.Buscar)
            .Where(r => r is not null && existe(r.Chave))
            .Select(r => r!)
            .ToList();

    // ─────────────── A agenda: perdas e produção pelo motor da previsão ───────────────

    public static string Titulo(PerdaDoMes p) => p switch
    {
        PerdaDoMes.Cancelados => "Cancelados",
        PerdaDoMes.Faltas => "Faltas",
        PerdaDoMes.RecuperadasComEncaixe => "Recuperados com encaixe",
        PerdaDoMes.OportunidadeNaoRecuperada => "Oportunidade não recuperada",
        _ => p.ToString(),
    };

    public static string Explicacao(PerdaDoMes p) => p switch
    {
        PerdaDoMes.Cancelados =>
            "Horários do mês cancelados, pelo preço da tabela no dia. Remarcação para outro horário ativo não conta.",
        PerdaDoMes.Faltas =>
            "Horários do mês em que o paciente faltou, pelo preço da tabela no dia.",
        PerdaDoMes.RecuperadasComEncaixe =>
            "Vagas perdidas que um encaixe do mesmo profissional, no mesmo dia, ocupou.",
        PerdaDoMes.OportunidadeNaoRecuperada =>
            "Cancelamentos e faltas que nenhum encaixe ocupou: o que a agenda deixou de produzir.",
        _ => string.Empty,
    };

    public static string Icone(PerdaDoMes p) => p switch
    {
        PerdaDoMes.Cancelados => "alerta",
        PerdaDoMes.Faltas => "relogio",
        PerdaDoMes.RecuperadasComEncaixe => "ok",
        _ => "moeda",
    };

    /// <summary>O valor do número de perda. Nunca "R$ 0,00" quando nada teve preço completo.</summary>
    public static string Valor(NumeroDePerda n)
        => n.ValorFirme == 0 && n.SemValorCompleto > 0 ? "não apurado" : Formato.Dinheiro(n.ValorFirme);

    public static string Nota(NumeroDePerda n)
    {
        var itens = n.Tipo == PerdaDoMes.RecuperadasComEncaixe
            ? Plural(n.Quantidade, "vaga recuperada", "vagas recuperadas")
            : Plural(n.Quantidade, "horário", "horários");
        return n.SemValorCompleto == 0 ? itens : $"{itens} · {Plural(n.SemValorCompleto, "sem valor completo", "sem valor completo")}";
    }

    public static string Titulo(RecorteDaProducao r) => r switch
    {
        RecorteDaProducao.Convenio => "Convênio",
        RecorteDaProducao.Profissional => "Profissional",
        _ => "Procedimento",
    };

    /// <summary>
    /// A frase que concilia o detalhamento com o cartão "Produzido" (o número oficial). Nula quando batem.
    /// </summary>
    public static string? Conciliacao(AgendaDoCentro a)
        => a.DiferencaDoCartaoProduzido == 0 ? null
            : $"O produzido deste detalhamento difere do cartão Produzido em {Formato.Dinheiro(Math.Abs(a.DiferencaDoCartaoProduzido))}. "
              + "O cartão é o número oficial; este detalhamento soma só as sessões com valor completo e deixa de fora as que estão em revisão"
              + (a.EmRevisao > 0 ? $" — {Plural(a.EmRevisao, "item", "itens")} em revisão." : ".");
}

/// <summary>Um grupo do nível 1 da origem (ver <see cref="CentroDeComandoNaTela.Nivel1"/>).</summary>
public sealed record GrupoDaOrigem(string Rotulo, bool PorPagador, int Quantidade, decimal Conhecido, int SemPreco, string Destino);
