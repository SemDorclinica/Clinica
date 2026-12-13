using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// Uma guia da competência, já com o que o sistema sabe dela. Os valores que podem não
/// existir são NULL, nunca zero: "sem preço na tabela" e "R$ 0,00" são coisas diferentes, e a
/// recuperação vive exatamente da diferença.
/// </summary>
/// <param name="ValorDeTabela">Estimativa pela tabela de preços vigente no dia do atendimento. Null = sem preço cadastrado.</param>
/// <param name="Recebido">Soma dos lançamentos REALIZADOS ligados à guia. Null = nenhum.</param>
/// <param name="Previsto">Soma dos lançamentos PREVISTOS ligados à guia (o Financeiro já reconheceu o a receber). Null = nenhum.</param>
public sealed record GuiaDaCompetencia(
    int CodigoId,
    int AtendimentoId,
    DateOnly DataAtendimento,
    string Paciente,
    string? Carteira,
    TipoCodigo Tipo,
    string? NumeroGuia,
    bool Baixada,
    DateOnly? DataBaixa,
    int? LoteNumero,
    StatusLoteTiss? LoteStatus,
    DateOnly? DataEnvio,
    string? Protocolo,
    StatusGlosa Glosa,
    string? MotivoGlosa,
    decimal? ValorDeTabela,
    decimal? Recebido,
    DateOnly? DataRecebimento,
    bool Conciliado,
    decimal? Previsto,
    DateOnly? VencimentoPrevisto)
{
    /// <summary>A guia saiu da clínica: está num lote entregue à operadora.</summary>
    public bool Enviada => LoteStatus is StatusLoteTiss.Enviado or StatusLoteTiss.Processado;

    /// <summary>Glosa em aberto (glosada ou reapresentada, ainda sem desfecho).</summary>
    public bool EmDiscussao => Glosa is StatusGlosa.Glosada or StatusGlosa.Reapresentada;
}

/// <summary>Em que pé está cada guia. Uma situação por guia: nenhuma parcela é contada duas vezes.</summary>
public enum SituacaoDaGuia
{
    /// <summary>Há recebimento realizado ligado à guia.</summary>
    Recebida,
    /// <summary>O Financeiro tem o a receber lançado (previsto), ainda sem pagamento.</summary>
    PrevistaNoFinanceiro,
    /// <summary>Glosa em aberto: o dinheiro está em discussão com a operadora.</summary>
    EmDiscussao,
    /// <summary>Enviada e ainda dentro do prazo de pagamento de referência.</summary>
    AguardandoOperadora,
    /// <summary>Produzida, mas ainda não saiu num lote enviado (falta baixa ou envio).</summary>
    NaoEnviada,
    /// <summary>Enviada, prazo vencido, sem pagamento, sem previsão e sem glosa: ninguém sabe dizer onde está.</summary>
    SemExplicacao
}

/// <summary>
/// O prazo que a operadora costuma levar da baixa da guia ao pagamento. Vem do histórico quando há
/// amostra; sem amostra é uma referência fixa e a tela diz isso.
/// </summary>
public sealed record PrazoDeReferencia(int Dias, int Amostra, bool PorHistorico)
{
    public const int DiasSemHistorico = 60;
    public const int AmostraMinima = 3;

    public static PrazoDeReferencia SemHistorico { get; } = new(DiasSemHistorico, 0, false);

    public string Descricao => PorHistorico
        ? $"{Dias} dias (mediana da baixa ao pagamento em {Amostra} guias pagas)"
        : $"{Dias} dias (referência fixa: sem histórico suficiente de pagamento desta operadora)";

    /// <summary>A mediana dos atrasos já observados (baixa → pagamento). Abaixo da amostra mínima, a referência fixa.</summary>
    public static PrazoDeReferencia DoHistorico(IEnumerable<int> atrasosEmDias)
    {
        var lista = atrasosEmDias.Where(d => d >= 0).OrderBy(d => d).ToList();
        if (lista.Count < AmostraMinima) return SemHistorico with { Amostra = lista.Count };
        var meio = lista.Count / 2;
        var mediana = lista.Count % 2 == 1 ? lista[meio] : (int)Math.Round((lista[meio - 1] + lista[meio]) / 2.0, MidpointRounding.AwayFromZero);
        return new PrazoDeReferencia(mediana, lista.Count, true);
    }
}

/// <summary>Uma guia na conta do fechamento: a situação, o valor que ainda falta e a frase que explica.</summary>
/// <param name="EmAberto">O que falta desta guia (estimado). Null = não apurado (sem preço na tabela).</param>
/// <param name="DiferencaAMenor">Recebida abaixo da tabela sem glosa registrada: a parte que entra em "sem explicação".</param>
public sealed record LinhaDoFechamento(
    GuiaDaCompetencia Guia,
    SituacaoDaGuia Situacao,
    decimal? EmAberto,
    decimal? DiferencaAMenor,
    string Explicacao);

/// <summary>Um valor somado e quantas guias ficaram de fora por não ter preço (não apurado ≠ zero).</summary>
public sealed record Parcela(int Guias, decimal Valor, int NaoApuradas)
{
    public static Parcela Vazia { get; } = new(0, 0m, 0);
    public Parcela Mais(decimal? valor) => valor is { } v ? this with { Guias = Guias + 1, Valor = Valor + v } : this with { Guias = Guias + 1, NaoApuradas = NaoApuradas + 1 };
}

/// <summary>O fechamento da competência de uma operadora.</summary>
public sealed record FechamentoDaCompetencia(
    OperadoraRecuperacao Operadora,
    DateOnly Competencia,
    DateOnly Hoje,
    int Atendimentos,
    Parcela Producao,
    int GuiasEmitidas,
    int GuiasEnviadas,
    Parcela Recebido,
    decimal RecebidoConciliado,
    Parcela PrevistoNoFinanceiro,
    Parcela EmDiscussao,
    Parcela AguardandoOperadora,
    Parcela NaoEnviado,
    Parcela SemExplicacao,
    decimal DiferencasAMenor,
    PrazoDeReferencia Prazo,
    IReadOnlyList<LinhaDoFechamento> Linhas)
{
    /// <summary>Tudo o que não tem explicação: guias paradas além do prazo mais o que foi pago abaixo da tabela sem glosa.</summary>
    public decimal ValorSemExplicacao => SemExplicacao.Valor + DiferencasAMenor;
}

/// <summary>
/// A conta do fechamento por competência — pura, sem banco, com teste. A regra que segura
/// tudo: UMA situação por guia, na ordem em que a evidência é mais forte (recebido &gt;
/// previsto no Financeiro &gt; glosa &gt; enviada no prazo &gt; não enviada &gt; sem explicação).
/// Recebido é o que está no Financeiro como realizado; "conciliado" só quando o extrato
/// bancário confirmou (um demonstrativo NÃO é crédito em conta).
/// </summary>
public static class CalculoDoFechamento
{
    public static FechamentoDaCompetencia Calcular(
        OperadoraRecuperacao operadora,
        DateOnly competencia,
        DateOnly hoje,
        IReadOnlyList<GuiaDaCompetencia> guias,
        PrazoDeReferencia prazo)
    {
        var mes = new DateOnly(competencia.Year, competencia.Month, 1);
        var linhas = new List<LinhaDoFechamento>(guias.Count);
        var producao = Parcela.Vazia;
        var recebido = Parcela.Vazia;
        var previsto = Parcela.Vazia;
        var discussao = Parcela.Vazia;
        var aguardando = Parcela.Vazia;
        var naoEnviado = Parcela.Vazia;
        var semExplicacao = Parcela.Vazia;
        decimal conciliado = 0m, diferencas = 0m;

        foreach (var g in guias.OrderBy(g => g.DataAtendimento).ThenBy(g => g.CodigoId))
        {
            producao = producao.Mais(g.ValorDeTabela);
            var linha = Classificar(g, hoje, prazo);
            linhas.Add(linha);

            switch (linha.Situacao)
            {
                case SituacaoDaGuia.Recebida:
                    recebido = recebido.Mais(g.Recebido);
                    if (g.Conciliado) conciliado += g.Recebido ?? 0m;
                    if (linha.DiferencaAMenor is { } d) diferencas += d;
                    // Recebida em parte com glosa aberta: o resto está em discussão, não sumiu.
                    if (g.EmDiscussao && linha.EmAberto is { } resto) discussao = discussao.Mais(resto);
                    break;
                case SituacaoDaGuia.PrevistaNoFinanceiro: previsto = previsto.Mais(g.Previsto); break;
                case SituacaoDaGuia.EmDiscussao: discussao = discussao.Mais(linha.EmAberto); break;
                case SituacaoDaGuia.AguardandoOperadora: aguardando = aguardando.Mais(linha.EmAberto); break;
                case SituacaoDaGuia.NaoEnviada: naoEnviado = naoEnviado.Mais(linha.EmAberto); break;
                case SituacaoDaGuia.SemExplicacao: semExplicacao = semExplicacao.Mais(linha.EmAberto); break;
            }
        }

        return new FechamentoDaCompetencia(
            operadora, mes, hoje,
            Atendimentos: guias.Select(g => g.AtendimentoId).Distinct().Count(),
            Producao: producao,
            GuiasEmitidas: guias.Count(g => g.Baixada),
            GuiasEnviadas: guias.Count(g => g.Enviada),
            Recebido: recebido,
            RecebidoConciliado: conciliado,
            PrevistoNoFinanceiro: previsto,
            EmDiscussao: discussao,
            AguardandoOperadora: aguardando,
            NaoEnviado: naoEnviado,
            SemExplicacao: semExplicacao,
            DiferencasAMenor: diferencas,
            Prazo: prazo,
            Linhas: linhas);
    }

    /// <summary>A situação de UMA guia e a frase que a explica.</summary>
    public static LinhaDoFechamento Classificar(GuiaDaCompetencia g, DateOnly hoje, PrazoDeReferencia prazo)
    {
        if (g.Recebido is { } pago)
        {
            var falta = g.ValorDeTabela is { } tabela && tabela > pago ? tabela - pago : (decimal?)null;
            if (falta is null)
                return new(g, SituacaoDaGuia.Recebida, 0m, null,
                    g.Conciliado ? "Recebida e conferida no extrato." : "Recebida no Financeiro; o extrato ainda não confirmou.");
            if (g.EmDiscussao)
                return new(g, SituacaoDaGuia.Recebida, falta, null, "Recebida em parte; a diferença está em glosa.");
            return new(g, SituacaoDaGuia.Recebida, falta, falta, "Recebida abaixo da tabela sem glosa registrada.");
        }

        if (g.Previsto is not null)
            return new(g, SituacaoDaGuia.PrevistaNoFinanceiro, g.Previsto, null,
                g.VencimentoPrevisto is { } v ? $"A receber lançado no Financeiro para {TextoDaRecuperacao.Data(v)}." : "A receber lançado no Financeiro, sem data.");

        if (g.EmDiscussao)
            return new(g, SituacaoDaGuia.EmDiscussao, g.ValorDeTabela,
                null, string.IsNullOrWhiteSpace(g.MotivoGlosa) ? "Glosada; recurso em aberto." : $"Glosada: {g.MotivoGlosa}.");

        if (!g.Enviada)
            return new(g, SituacaoDaGuia.NaoEnviada, g.ValorDeTabela, null,
                !g.Baixada ? "Sem baixa: a guia ainda não foi efetivada."
                : g.LoteNumero is null ? "Baixada, fora de lote: falta gerar e enviar."
                : $"No lote {g.LoteNumero}, que ainda não foi enviado.");

        var limite = DataEsperada(g, prazo);
        var envio = g.DataEnvio is { } e ? $"Enviada em {TextoDaRecuperacao.Data(e)}" : "Enviada";
        if (hoje <= limite)
            return new(g, SituacaoDaGuia.AguardandoOperadora, g.ValorDeTabela, null,
                $"{envio}; dentro do prazo de referência (até {TextoDaRecuperacao.Data(limite)}).");

        return new(g, SituacaoDaGuia.SemExplicacao, g.ValorDeTabela, null,
            $"{envio}; passou {hoje.DayNumber - limite.DayNumber} dia(s) do prazo sem pagamento, previsão nem glosa.");
    }

    /// <summary>
    /// Quando o dinheiro desta guia deveria cair: baixa + prazo. A base é a BAIXA, a mesma do
    /// prazo histórico (baixa → pagamento, como na Rentabilidade por convênio), para que a
    /// estimativa e a amostra meçam a mesma coisa.
    /// </summary>
    public static DateOnly DataEsperada(GuiaDaCompetencia g, PrazoDeReferencia prazo)
        => (g.DataBaixa ?? g.DataAtendimento).AddDays(prazo.Dias);

    public static string Rotulo(SituacaoDaGuia s) => s switch
    {
        SituacaoDaGuia.Recebida => "Recebida",
        SituacaoDaGuia.PrevistaNoFinanceiro => "A receber",
        SituacaoDaGuia.EmDiscussao => "Em discussão",
        SituacaoDaGuia.AguardandoOperadora => "Aguardando",
        SituacaoDaGuia.NaoEnviada => "Não enviada",
        SituacaoDaGuia.SemExplicacao => "Sem explicação",
        _ => s.ToString()
    };
}
