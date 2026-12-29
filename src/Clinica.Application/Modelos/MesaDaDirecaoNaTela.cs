using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que a VISÃO GERAL da direção afirma (a antiga Mesa da direção; refeita em dez/2026, na nova Gestão). Puro: a tela só
/// desenha. Os números vêm dos serviços donos: quanto entra é da <see cref="RegraDaPrevisao"/>, o resultado e a produção
/// são da DRE, a pauta é do <see cref="PainelDirecaoService"/>. Aqui moram as frases e para onde cada item leva.
/// </summary>
public static class MesaDaDirecaoNaTela
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    /// <summary>"Bom dia" / "Boa tarde" / "Boa noite" pela hora (a regra mora em <see cref="SaudacaoPelaHora"/>).</summary>
    public static string Saudacao(int hora) => SaudacaoPelaHora.Parte(hora);

    /// <summary>
    /// A meta de produção da clínica INTEIRA (sem profissional e sem recorte): é a que fala do mesmo número que o cartão
    /// Produção mostra. Nula quando a direção não definiu uma, e aí o cartão convida a definir em vez de inventar alvo.
    /// </summary>
    public static MetaApurada? MetaDeProducao(PainelDirecao p) => p.Metas.FirstOrDefault(m =>
        m.Indicador == IndicadorMeta.Faturamento && m.ProfissionalId is null && string.IsNullOrEmpty(m.Segmento) && m.Alvo > 0m);

    /// <summary>
    /// A pauta: os alertas do painel, o que custa mais esperar primeiro (perigo, aviso, notícia), e dentro de cada
    /// gravidade a ordem em que o serviço os escreveu. Cada item leva à tela que resolve: alerta sem porta ensina a
    /// ignorá-lo.
    /// </summary>
    public static IReadOnlyList<ItemDaPauta> Pauta(PainelDirecao p) =>
        p.Alertas
            // A conferência do caixa do dia saiu da Gestão (21/12/2026): o item ficaria sem tela que o resolva.
            .Where(a => a.Assunto != AssuntoDirecao.CaixaNaoConferido)
            .Select((a, i) => (a, i))
            .OrderByDescending(x => x.a.Gravidade)
            .ThenBy(x => x.i)
            .Select(x =>
            {
                var (chave, acao, modulo) = Destino(x.a.Assunto);
                return new ItemDaPauta(x.a.Assunto, x.a.Titulo, x.a.Detalhe, x.a.Gravidade, modulo, chave, acao) { Referencia = x.a.Referencia };
            })
            .ToList();

    /// <summary>O rótulo do setor das contas no menu da direção (<c>NavegacaoGerenteV2.Mapa</c>, "v2-contas").</summary>
    private const string Contas = "Contas a pagar/receber";

    /// <summary>
    /// Para onde cada assunto leva. As chaves são as do menu da suíte (<c>ChavesSuite</c> e as dos módulos);
    /// <c>MesaDaDirecaoTests</c> fixa cada uma. O terceiro valor é o SETOR onde a porta mora no menu da direção.
    /// A conferência bancária não está aqui (decisão de 21/12/2026: sem conta bancária e saldo na Gestão).
    /// </summary>
    public static (string Chave, string Acao, string Modulo) Destino(AssuntoDirecao assunto) => assunto switch
    {
        // Cada alerta abre a aba Estoque já no chip dele (a tela "estoque" inteira tem abas dentro).
        AssuntoDirecao.EstoqueMinimo => ("estoque-minimo", "Conferir estoque", "Estoque e compras"),
        AssuntoDirecao.EstoqueValidade => ("estoque-validades", "Conferir estoque", "Estoque e compras"),
        AssuntoDirecao.PagamentosPendentes => ("pagamentos-recepcao", "Registrar pagamento", "Recepção"),
        // "Pacientes devendo" abre Contas no lado do que entra, onde a conta vencida se baixa, adia ou cancela.
        AssuntoDirecao.ContasVencidas => ("contas", "Ver contas", Contas),
        AssuntoDirecao.PacientesDevendo => ("contas-receber", "Ver contas a receber", Contas),
        AssuntoDirecao.DepositoAtrasado => ("contas-conferir", "Conferir depósitos", Contas),
        AssuntoDirecao.CaixaNaoConferido => ("fechamento-caixa", "Ver contas", Contas),
        AssuntoDirecao.MetaEmRisco => ("indicadores-metas", "Ver metas", "Resultados"),
        AssuntoDirecao.OrcamentoEstourado => ("resultado", "Ver o teto", "Resultados"),
        // D153: a lista da clínica inteira (a porta da equipe, D69), não o Meu dia de quem olha.
        AssuntoDirecao.ProntuarioEmAberto => ("agenda-pendencias", "Ver sessões", "Agenda"),
        AssuntoDirecao.InfusaoAguardando or AssuntoDirecao.InfusaoSemAssinatura
            => ("consultorio-sala-infusao", "Abrir a sala", "Infusões e enfermagem"),
        AssuntoDirecao.PacientesNaoVem => ("agenda-confirmacoes", "Ver quem não vem", "Recepção"),
        AssuntoDirecao.LembretesSemResposta => ("agenda-confirmacoes", "Ver confirmações", "Recepção"),
        _ => ("painel-direcao", "Abrir a Visão geral", "Visão geral")
    };

    /// <summary>A frase da variação contra o mesmo trecho do mês anterior. Nula sem base.</summary>
    public static string? FraseVariacao(double? variacao) => variacao switch
    {
        null => null,
        > 0.005 => $"{Math.Round(variacao.Value * 100):0}% acima do mesmo trecho do mês passado",
        < -0.005 => $"{Math.Round(-variacao.Value * 100):0}% abaixo do mesmo trecho do mês passado",
        _ => "igual ao mesmo trecho do mês passado"
    };

    /// <summary>
    /// A nota sob o Resultado do mês: a margem, e quantos atendimentos sem preço ficaram fora, porque sem ela o número
    /// pareceria completo. Leitura que falhou tem frase própria, nunca zero.
    /// </summary>
    public static string NotaDoResultado(DreGerencial? d)
    {
        if (d is null) return "não pôde ser lido agora";
        if (d.Vazio) return "nada lançado no mês ainda";
        var margem = d.MargemDoResultado is { } m ? $"margem de {(m * 100m).ToString("0.#", PtBr)}%" : "sem receita no mês";
        return d.AtendimentosSemPreco switch
        {
            0 => margem,
            1 => $"{margem} · 1 atendimento sem preço fora da conta",
            var n => $"{margem} · {n} atendimentos sem preço fora da conta"
        };
    }

    /// <summary>A nota sob a Produção: a porcentagem da meta e o que falta por dia útil, ou que não há meta.</summary>
    public static string NotaDaProducao(CalculoDaMeta? meta) => meta switch
    {
        null => "sem meta para este mês",
        { Percentual: { } p } => $"{p}% da meta de {MetasNaTela.Formatar(IndicadorMeta.Faturamento, meta.Alvo)} · {meta.Frase()}",
        _ => meta.Frase()
    };

    /// <summary>A nota sob as Sessões realizadas: a falta e as sessões sem horário na agenda.</summary>
    public static string NotaDasSessoes(IndicadoresAgenda? a)
    {
        if (a is null) return "a agenda não pôde ser lida";
        var faltas = a.Fechados == 0 ? "sem horário fechado no mês"
            : a.Faltas == 0 ? "nenhuma falta"
            : $"{(a.Faltas == 1 ? "1 falta" : $"{a.Faltas} faltas")} ({a.TaxaNoShow.ToString("0.#", PtBr)}%)";
        return a.NotaSemHorario is { } semHorario ? $"{faltas} · {semHorario}" : faltas;
    }

    /// <summary>A nota sob a Ocupação. Sem jornada cadastrada não há porcentagem: a nota diz o que falta.</summary>
    public static string NotaDaOcupacao(IndicadoresAgenda? a) => a switch
    {
        null => "a agenda não pôde ser lida",
        { OcupacaoPercentual: null } => "sem jornada cadastrada",
        _ => LeituraDaOcupacao.NotaCurta(a.OcupacaoPercentual) ?? "da jornada, de 1º até hoje"
    };
}
