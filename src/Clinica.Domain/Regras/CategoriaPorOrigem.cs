using Clinica.Domain.Entities;

namespace Clinica.Domain.Regras;

/// <summary>
/// A categoria que o lançamento AUTOMÁTICO ganha quando ninguém escolheu uma (A43,
/// homologação 11/12/2026). Antes, só a sessão fechada no balcão levava categoria; pacote,
/// guia, repasse e a sessão particular lançada sozinha caíam em "Sem categoria", e o Fluxo
/// mostrava 100% "Sem categoria" — o gráfico de origem e o teto do Orçamento não serviam.
///
/// A ligação é pelo CÓDIGO da categoria no Plano de contas (o código não muda depois de
/// criado, é a referência estável): a clínica cria, por exemplo, "PACOTE · Venda de
/// pacotes" e todo pacote vendido daí em diante nasce nela. Sem a categoria cadastrada e
/// ativa, nada muda: o lançamento continua "Sem categoria", e pode ser trocado depois.
/// </summary>
public static class CategoriaPorOrigem
{
    public const string SessaoParticular = "PARTICULAR";
    public const string Pacote = "PACOTE";
    public const string GuiaConvenio = "CONVENIO";
    public const string Repasse = "REPASSE";

    /// <summary>Os códigos que o sistema usa sozinho, com o que cada um recebe (para a tela).</summary>
    public static IReadOnlyList<(string Codigo, TipoLancamento Tipo, string Recebe)> Todos { get; } =
    [
        (SessaoParticular, TipoLancamento.Entrada, "sessão particular recebida"),
        (Pacote, TipoLancamento.Entrada, "venda de pacote"),
        (GuiaConvenio, TipoLancamento.Entrada, "guia de convênio paga"),
        (Repasse, TipoLancamento.Saida, "repasse ao profissional"),
    ];

    /// <summary>
    /// O código da categoria padrão para este lançamento, pela ORIGEM que ele carrega; nulo
    /// quando é lançamento manual sem vínculo (esse a pessoa classifica). O repasse não tem
    /// vínculo no lançamento: quem o cria pede <see cref="Repasse"/> explicitamente.
    /// </summary>
    public static string? Codigo(LancamentoFinanceiro l)
    {
        if (l.Tipo != TipoLancamento.Entrada) return null;
        // O vínculo pode vir pela NAVEGAÇÃO ainda sem Id (o pacote vendido no mesmo salvamento).
        if (l.PacotePacienteId is not null || l.PacotePaciente is not null) return Pacote;
        if (l.CodigoFaturamentoId is not null || l.CodigoFaturamento is not null
            || l.FormaPagamento == FormaPagamento.Convenio) return GuiaConvenio;
        if (l.AtendimentoId is not null || l.Atendimento is not null
            || l.AgendamentoId is not null || l.Agendamento is not null) return SessaoParticular;
        return null;
    }
}
