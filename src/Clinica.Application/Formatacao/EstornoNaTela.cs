using System.Globalization;
using Clinica.Application.Servicos;

namespace Clinica.Application.Formatacao;

/// <summary>
/// As frases do formulário de ESTORNO (parcela 94; out/2026, migrado do
/// <c>EstornoAtendimentoViewModel</c> WPF). Só é oferecido o que aquele atendimento de fato
/// produziu: caixinha para desfazer o que não existe é botão que não faz nada (parcela 41).
/// </summary>
public static class EstornoNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Titulo(PreviaDoEstorno p) =>
        // Sem número gravado o serviço devolve "#<id>": "nº #412" diria o número duas vezes.
        p.Numero.StartsWith('#') ? $"Estornar o atendimento {p.Numero}" : $"Estornar o atendimento nº {p.Numero}";

    public static string Subtitulo(PreviaDoEstorno p) => $"{p.Paciente} · {p.Modalidade} · {p.Data.ToString("dd/MM/yyyy", PtBr)}";

    /// <summary>O registro do procedimento sai sempre: é a razão do estorno.</summary>
    public static string Procedimentos(PreviaDoEstorno p) => p.GuiasAnulaveis switch
    {
        0 => "Não há procedimento em aberto para anular.",
        1 => "O procedimento registrado será anulado (fica no histórico, marcado como estornado).",
        var n => $"{n} procedimentos registrados serão anulados (ficam no histórico, marcados como estornados)."
    };

    public static string? RotuloCaixa(PreviaDoEstorno p)
        => p.EntradaNoCaixa is { } v ? $"Cancelar a entrada no caixa ({v.ToString("C", PtBr)})" : null;

    public const string RotuloPacote = "Devolver a sessão ao saldo do pacote";

    public static string? RotuloInsumo(PreviaDoEstorno p) => !p.TemInsumo ? null
        : p.InsumosBaixados == 1
            ? "Devolver 1 insumo ao estoque (entrada compensatória)"
            : $"Devolver {p.InsumosBaixados} insumos ao estoque (entrada compensatória)";

    /// <summary>
    /// A consulta renovada é INFORMAÇÃO, sem caixinha: desfazê-la exigiria ressuscitar a
    /// anterior, e receita emitida sob a nova ficaria inválida.
    /// </summary>
    public static string? ConsultaRenovada(PreviaDoEstorno p) => p.ConsultaRenovadaEm is not { } em ? null
        : $"A consulta do convênio foi renovada em {em.ToString("dd/MM/yyyy", PtBr)} por esta sessão. Ela NÃO é desfeita aqui — "
          + "desfazer exigiria ressuscitar a anterior, e receita já emitida sob a nova ficaria inválida. Se for o caso, "
          + "resolva pela aba Consultas.";

    public static string? Horario(PreviaDoEstorno p, bool casalInteiro = false) => p.AgendamentoId is null ? null
        : casalInteiro && p.Casal is { Pergunta: true } c ? Modelos.CasalNaAgenda.EstornoHorariosDoCasal(c.Titular, c.Parceiro)
        : "O horário deste atendimento volta para \"Agendado\" e poderá ser lançado de novo.";

    /// <summary>O motivo é obrigatório — é o que fica na trilha. Sem ele o botão nem acende.</summary>
    public static bool PodeEstornar(PreviaDoEstorno? p, string? motivo, bool temPermissao, bool casalInteiro = false)
        => p is not null && p.Pode && temPermissao && !string.IsNullOrWhiteSpace(motivo) && ImpedimentoDoCasal(p, casalInteiro) is null;

    // ── O casal (dez/2026, fatia 2, §3.8) ──
    public const string PerguntaDoCasal = "O que estornar?";

    public static string OpcaoCasalInteiro(CasalNoEstorno c)
        => $"O casal inteiro ({Modelos.CasalNaAgenda.NomeCurto(c.Titular, c.Parceiro)} e {Modelos.CasalNaAgenda.NomeCurto(c.Parceiro, c.Titular)})";

    public static string OpcaoSoUm(CasalNoEstorno c)
        => $"Só {(c.EhTitular ? Modelos.CasalNaAgenda.NomeCurto(c.Titular, c.Parceiro) : Modelos.CasalNaAgenda.NomeCurto(c.Parceiro, c.Titular))}";

    /// <summary>
    /// A frase do que acontece com o casal e com o dinheiro, conforme a escolha. No "casal inteiro" o dinheiro só
    /// aparece quando a caixinha do caixa está marcada — senão a frase contradiz a caixinha (QA do Design, dez/2026).
    /// </summary>
    public static string? FraseDoCasal(PreviaDoEstorno p, bool casalInteiro, bool desfazerCaixa = false) => p.Casal is not { } c ? null
        : c.Pergunta ? (casalInteiro
            ? c.FraseCasalInteiro + (desfazerCaixa && p.EntradaNoCaixa is { } v ? " " + Modelos.CasalNaAgenda.EstornoSaiDoCaixa(v) : "")
            : c.FraseSoUm)
        : c.EhTitular ? null // o parceiro ainda não foi atendido: o estorno dela é o de sempre, o casal continua
        : c.FraseSoUm;

    /// <summary>O que impede a escolha feita (o procedimento do outro já tratado pelo Faturamento; repasse fechado na troca de titular).</summary>
    public static string? ImpedimentoDoCasal(PreviaDoEstorno p, bool casalInteiro)
        => p.Casal is { Pergunta: true } c ? (casalInteiro ? c.ImpedimentoCasalInteiro : c.ImpedimentoSoUm) : null;

    /// <summary>No "só ela" o dinheiro passa ao parceiro, e no parceiro ele fica na titular: não há caixa a desfazer.</summary>
    public static bool OfereceCaixa(PreviaDoEstorno p, bool casalInteiro)
        => p.TemCaixa && (p.Casal is not { } c || (c.EhTitular && (casalInteiro || !c.ParceiroAtendido)));

    /// <summary>O rótulo da caixinha no casal inteiro diz que é o dinheiro dos dois.</summary>
    public static string? RotuloCaixaDoCasal(PreviaDoEstorno p, bool casalInteiro)
        => p.Casal is { Pergunta: true } && casalInteiro && p.EntradaNoCaixa is { } v
            ? $"Cancelar a entrada do casal no caixa ({v.ToString("C", PtBr)})" : RotuloCaixa(p);
}
