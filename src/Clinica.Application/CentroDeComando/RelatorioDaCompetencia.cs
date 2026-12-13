using System.Text;

namespace Clinica.Application.CentroDeComando;

/// <summary>
/// O relatório de fechamento da competência. É o REGISTRO da conferência: os vínculos aceitos
/// na tela não são gravados no banco (nada muda na produção nem na baixa), então o que a
/// gerente decidiu sai aqui, por escrito.
/// </summary>
public static class RelatorioDaCompetencia
{
    public static string Titulo(FechamentoDaCompetencia f)
        => $"Fechamento da competência — {OperadorasDaRecuperacao.Nome(f.Operadora)} — {TextoDaRecuperacao.Mes(f.Competencia)}";

    public static string NomeDoArquivo(FechamentoDaCompetencia f, string extensao)
    {
        var op = OperadorasDaRecuperacao.Normalizar(OperadorasDaRecuperacao.Nome(f.Operadora));
        return $"fechamento-{op}-{f.Competencia:yyyy-MM}.{extensao}";
    }

    /// <summary>O resumo em texto (para copiar num e-mail interno ou num chamado).</summary>
    public static string Texto(
        FechamentoDaCompetencia f,
        PrevisaoDeRecebimentos previsao,
        IReadOnlyList<SugestaoDeVinculo>? aceitas = null,
        IReadOnlyList<DemonstrativoLido>? conferidos = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Titulo(f));
        sb.AppendLine($"Conferido em {TextoDaRecuperacao.Data(f.Hoje)}. Valores de produção pela tabela de preços vigente no dia do atendimento (estimativa).");
        sb.AppendLine();
        sb.AppendLine($"Produção registrada: {f.Atendimentos} atendimento(s), {f.Producao.Guias} guia(s), {TextoDaRecuperacao.Dinheiro(f.Producao)}.");
        sb.AppendLine($"Guias emitidas (baixadas): {f.GuiasEmitidas}. Enviadas em lote: {f.GuiasEnviadas}.");
        sb.AppendLine($"Recebido (Financeiro): {TextoDaRecuperacao.Dinheiro(f.Recebido)} em {f.Recebido.Guias} guia(s); conferido no extrato: {TextoDaRecuperacao.Dinheiro(f.RecebidoConciliado)}.");
        sb.AppendLine($"A receber lançado: {TextoDaRecuperacao.Dinheiro(f.PrevistoNoFinanceiro)} ({f.PrevistoNoFinanceiro.Guias} guia(s)).");
        sb.AppendLine($"Em discussão (glosa): {TextoDaRecuperacao.Dinheiro(f.EmDiscussao)} ({f.EmDiscussao.Guias} guia(s)).");
        sb.AppendLine($"Aguardando a operadora no prazo: {TextoDaRecuperacao.Dinheiro(f.AguardandoOperadora)} ({f.AguardandoOperadora.Guias} guia(s)).");
        sb.AppendLine($"Ainda não enviado: {TextoDaRecuperacao.Dinheiro(f.NaoEnviado)} ({f.NaoEnviado.Guias} guia(s)).");
        sb.AppendLine($"SEM EXPLICAÇÃO: {TextoDaRecuperacao.Dinheiro(f.ValorSemExplicacao)} — {f.SemExplicacao.Guias} guia(s) além do prazo"
                      + (f.SemExplicacao.NaoApuradas > 0 ? $" ({f.SemExplicacao.NaoApuradas} sem preço, não apuradas)" : string.Empty)
                      + (f.DiferencasAMenor > 0 ? $" e {TextoDaRecuperacao.Dinheiro(f.DiferencasAMenor)} pagos abaixo da tabela sem glosa" : string.Empty) + ".");
        sb.AppendLine($"Prazo de referência: {f.Prazo.Descricao}.");
        sb.AppendLine();
        sb.AppendLine("Previsão de recebimento (acumulado a partir de hoje):");
        foreach (var dias in new[] { 7, 15, 30, 60 })
            sb.AppendLine($"  em até {dias} dias: {TextoDaRecuperacao.Dinheiro(previsao.EmAte(dias))}");
        foreach (var estado in Enum.GetValues<EstadoDoRecebimento>())
        {
            var s = previsao.Soma(estado);
            if (s.Guias > 0) sb.AppendLine($"  {CalculoDaPrevisao.Rotulo(estado)}: {TextoDaRecuperacao.Dinheiro(s)} ({s.Guias} guia(s))");
        }

        if (conferidos is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("Demonstrativos conferidos (só leitura; layout ainda não confirmado com arquivo real):");
            foreach (var d in conferidos) sb.AppendLine($"  {d.Fonte}: {d.Itens.Count} item(ns).");
        }
        if (aceitas is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("Vínculos aceitos pela gerente (NÃO aplicados no sistema; baixa e recebimento seguem pelo Financeiro):");
            foreach (var a in aceitas)
                sb.AppendLine($"  Guia {a.Guia!.NumeroGuia ?? a.Item.Rotulo} ({TextoDaRecuperacao.Data(a.Guia.DataAtendimento)}): {(a.Forca == ForcaDoVinculo.Forte ? "número igual" : "indício")}; "
                              + $"liberado {TextoDaRecuperacao.DinheiroOuNaoApurado(a.Item.ValorLiberado)}"
                              + (a.Item.DataPagamento is { } dp ? $", pagamento {TextoDaRecuperacao.Data(dp)}" : string.Empty)
                              + (a.Divergencias.Count > 0 ? $". {string.Join(" ", a.Divergencias)}" : "."));
        }

        var semExplicacao = f.Linhas.Where(l => l.Situacao == SituacaoDaGuia.SemExplicacao || l.DiferencaAMenor is not null).ToList();
        if (semExplicacao.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Guias sem explicação (cobrar a operadora):");
            foreach (var l in semExplicacao)
                sb.AppendLine($"  {l.Guia.NumeroGuia ?? "sem número"} · {TextoDaRecuperacao.Data(l.Guia.DataAtendimento)} · {TextoDaRecuperacao.DinheiroOuNaoApurado(l.DiferencaAMenor ?? l.EmAberto)} · {l.Explicacao}");
        }
        return sb.ToString();
    }

    /// <summary>A planilha guia a guia. Sem nome de paciente: a planilha sai da tela e a guia basta para a cobrança.</summary>
    public static (IReadOnlyList<string> Cabecalho, IReadOnlyList<IReadOnlyList<string>> Linhas) Csv(
        FechamentoDaCompetencia f, PrevisaoDeRecebimentos previsao)
    {
        var cabecalho = new[]
        {
            "Competência", "Operadora", "Guia", "Data do atendimento", "Tipo", "Lote", "Protocolo", "Situação",
            "Valor de tabela", "Recebido", "Em aberto", "Estado do recebimento", "Data prevista", "Faixa", "Explicação"
        };
        var porCodigo = previsao.Itens.ToDictionary(i => i.Linha.Guia.CodigoId);
        var linhas = f.Linhas.Select(l =>
        {
            var p = porCodigo.GetValueOrDefault(l.Guia.CodigoId);
            return (IReadOnlyList<string>)new[]
            {
                f.Competencia.ToString("MM/yyyy", TextoDaRecuperacao.PtBr),
                OperadorasDaRecuperacao.Nome(f.Operadora),
                l.Guia.NumeroGuia ?? string.Empty,
                TextoDaRecuperacao.Data(l.Guia.DataAtendimento),
                l.Guia.Tipo.ToString(),
                l.Guia.LoteNumero?.ToString(TextoDaRecuperacao.PtBr) ?? string.Empty,
                l.Guia.Protocolo ?? string.Empty,
                CalculoDoFechamento.Rotulo(l.Situacao),
                TextoDaRecuperacao.Numero(l.Guia.ValorDeTabela),
                TextoDaRecuperacao.Numero(l.Guia.Recebido),
                TextoDaRecuperacao.Numero(l.EmAberto),
                p is null ? string.Empty : CalculoDaPrevisao.Rotulo(p.Estado),
                p?.Data is { } d ? TextoDaRecuperacao.Data(d) : string.Empty,
                p is null ? string.Empty : CalculoDaPrevisao.Rotulo(p.Faixa),
                l.Explicacao
            };
        }).ToList();
        return (cabecalho, linhas);
    }
}
