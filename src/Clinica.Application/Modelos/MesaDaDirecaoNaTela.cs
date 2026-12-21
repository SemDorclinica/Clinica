using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>Um item da pauta: o alerta do painel, já com a porta que o resolve.</summary>
public sealed record ItemDaPauta(
    AssuntoDirecao Assunto,
    string Titulo,
    string Detalhe,
    GravidadeDirecao Gravidade,
    string Modulo,
    string ChaveDestino,
    string Acao);

/// <summary>
/// A régua do mês: o recebido, a meta e a projeção numa linha só. Sem meta definida, a régua
/// não inventa uma — mostra o recebido e a comparação com o mesmo trecho do mês anterior.
/// </summary>
public sealed record ReguaDoMes(
    decimal Recebido,
    decimal? Meta,
    decimal? Projecao,
    int Dia,
    int DiasNoMes,
    double? VariacaoMesAnterior)
{
    /// <summary>Quanto do mês já passou, de 0 a 1.</summary>
    public double FracaoDoMes => DiasNoMes <= 0 ? 0 : Math.Clamp((double)Dia / DiasNoMes, 0, 1);

    /// <summary>O recebido como fração da escala (a meta, ou a projeção quando ela passa da meta).</summary>
    public double FracaoRecebida => Escala is { } e && e > 0 ? Math.Clamp((double)(Recebido / e), 0, 1) : 0;

    public double? FracaoProjecao => Projecao is { } p && Escala is { } e && e > 0 ? Math.Clamp((double)(p / e), 0, 1) : null;

    /// <summary>Onde a meta cai na escala (1 quando a projeção não a ultrapassa).</summary>
    public double? FracaoMeta => Meta is { } m && Escala is { } e && e > 0 ? Math.Clamp((double)(m / e), 0, 1) : null;

    private decimal? Escala => Meta is { } m ? Math.Max(m, Projecao ?? 0m) : null;

    public bool TemMeta => Meta is > 0m;

    /// <summary>A frase do selo, ou nula quando não há o que dizer.</summary>
    public string? Selo
    {
        get
        {
            if (Meta is not { } meta || meta <= 0m) return null;
            if (Recebido >= meta) return "Meta do mês batida";
            if (Projecao is not { } p) return null; // antes do 5º dia não se projeta
            var diferenca = meta - p;
            return diferenca > 0m
                ? $"Projeção {MesaDaDirecaoNaTela.Dinheiro(diferenca)} abaixo da meta"
                : $"Projeção {MesaDaDirecaoNaTela.Dinheiro(-diferenca)} acima da meta";
        }
    }

    /// <summary>O selo é um alerta (âmbar) quando a projeção não alcança a meta.</summary>
    public bool SeloEmRisco => TemMeta && Recebido < Meta && Projecao is { } p && p < Meta;
}

/// <summary>A ocupação de um profissional hoje, para a lista "Hoje na agenda".</summary>
public sealed record OcupacaoNaMesa(string Profissional, double? Ocupacao, int Atendidos, int Marcados);

/// <summary>
/// O que a MESA DA DIREÇÃO afirma (out/2026, mockup aprovado "mesa da direção v2"). Puro: a
/// tela só desenha. Ela substitui o painel WPF da direção e lê o MESMO
/// <see cref="PainelDirecaoService"/> — nenhum número é recalculado aqui.
/// </summary>
public static class MesaDaDirecaoNaTela
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    /// <summary>Dinheiro sem centavos: o número grande da régua e da previsão, que é ordem de grandeza.</summary>
    public static string Dinheiro(decimal valor) =>
        valor.ToString("C0", PtBr);

    /// <summary>
    /// Dinheiro COM centavos, para o número que a pessoa confere em outra tela (homologação 21/12/2026: "Contas a pagar
    /// vencidas R$ 8.414" na Mesa e "R$ 8.414,30" em Contas pareciam dois valores). É o das linhas do cartão do
    /// dinheiro: resultado no caixa e por competência, saídas, contas a pagar e pacientes devendo.
    /// </summary>
    public static string DinheiroExato(decimal valor) =>
        valor.ToString("C2", PtBr);

    /// <summary>
    /// A dica do cartão "Sessões realizadas" (homologação 21/12/2026: 329 aqui e 324 em Tendências de atendimento no
    /// mesmo mês). A Mesa conta os ATENDIMENTOS com presença confirmada (D38, o número do Resultado e do Repasse);
    /// Tendências conta os HORÁRIOS DA AGENDA marcados como realizados. A explicação da ocupação vem junto, quando há.
    /// </summary>
    public static string DicaDasSessoes(string? explicacaoDaOcupacao)
        => "Atendimentos com presença confirmada no mês — o mesmo número do Resultado e do Repasse. Tendências de "
           + "atendimento conta os horários da agenda marcados como realizados: a sessão registrada sem horário na agenda "
           + "entra aqui e não lá."
           + (string.IsNullOrWhiteSpace(explicacaoDaOcupacao) ? "" : " " + explicacaoDaOcupacao);

    /// <summary>
    /// O que a Previsão de recebimento conta (D167), e onde está o resto: a outra resposta a "quanto vou
    /// receber" é o Próximos 90 dias, que conta só o que já tem data.
    /// </summary>
    public const string OQueAPrevisaoConta =
        "Atendimentos de convênio do mês × tabela, ainda sem data de entrada. Contas, contas fixas e depósitos de "
        + "cartão, que já têm data, estão em Próximos 90 dias.";

    /// <summary>
    /// A nota da Previsão de recebimento quando parte do convênio a receber é de operadora SEM prazo cadastrado
    /// (homologação 21/12/2026): a previsão conta esses atendimentos no próprio mês, e a Mesa diz quanto é. Nula
    /// quando não há essa parte (ou a previsão não foi lida).
    /// </summary>
    public static string? NotaDoConvenioSemPrazo(EntradaPrevistaNoMes? e)
        => e is { ConvenioSemPrazoAReceber: > 0m }
            ? $"inclui {Dinheiro(e.ConvenioSemPrazoAReceber)} de convênio sem prazo cadastrado"
            : null;

    /// <summary>O aviso do cartão "Convênios no mês" para as operadoras sem prazo, coerente com a previsão do topo.</summary>
    public static string AvisoDoSemPrazo(IReadOnlyList<string> convenios)
        => $"Prazo de pagamento não informado: {string.Join(", ", convenios)}. "
           + "Até ele ser informado, a previsão conta estes atendimentos como a receber neste mês.";

    /// <summary>
    /// As linhas da lista "Convênios no mês": só convênio com atendimento no mês. Uma linha sem atendimento é
    /// R$ 0 que não diz nada — e foi assim que um registro velho de teste ("_convenioDoPagamento", D67, um
    /// pagamento gravado com o nome da variável no lugar do código) apareceu como convênio. O pagamento dela
    /// continua no total do "Já pago pelo mês"; só a linha vazia sai. O convênio real com atendimento sem preço
    /// fica (mostra "sem preço").
    /// </summary>
    public static IReadOnlyList<ConvenioNaPrevisao> ConveniosDaLista(PrevisaoDeRecebimento p)
        => p.PorConvenio.Where(c => c.Atendimentos > 0).ToList();

    /// <summary>"Bom dia" / "Boa tarde" / "Boa noite" pela hora (a regra mora em <see cref="SaudacaoPelaHora"/>).</summary>
    public static string Saudacao(int hora) => SaudacaoPelaHora.Parte(hora);

    /// <summary>
    /// A régua do mês. A meta é a de FATURAMENTO da clínica inteira (sem profissional e sem
    /// recorte): é a que fala do mesmo número que a régua desenha.
    /// </summary>
    public static ReguaDoMes Regua(PainelDirecao p)
    {
        var meta = p.Metas.FirstOrDefault(m => m.Indicador == IndicadorMeta.Faturamento
                                               && m.ProfissionalId is null
                                               && string.IsNullOrEmpty(m.Segmento));
        var dias = DateTime.DaysInMonth(p.Hoje.Year, p.Hoje.Month);
        return new ReguaDoMes(
            Recebido: meta?.Realizado ?? p.EntradasMes,
            Meta: meta?.Alvo,
            Projecao: meta?.Projecao,
            Dia: p.Hoje.Day,
            DiasNoMes: dias,
            VariacaoMesAnterior: p.VariacaoEntradas);
    }

    /// <summary>
    /// A pauta: os alertas do painel, o que custa mais esperar primeiro (perigo, aviso, notícia),
    /// e dentro de cada gravidade a ordem em que o serviço os escreveu. Cada item leva a tela
    /// que resolve — alerta sem porta ensina a ignorá-lo.
    /// </summary>
    public static IReadOnlyList<ItemDaPauta> Pauta(PainelDirecao p) =>
        p.Alertas
            .Select((a, i) => (a, i))
            .OrderByDescending(x => x.a.Gravidade)
            .ThenBy(x => x.i)
            .Select(x =>
            {
                var (chave, acao, modulo) = Destino(x.a.Assunto);
                return new ItemDaPauta(x.a.Assunto, x.a.Titulo, x.a.Detalhe, x.a.Gravidade, modulo, chave, acao);
            })
            .ToList();

    /// <summary>O rótulo do setor das contas no menu da direção (<c>NavegacaoGerenteV2.Mapa</c>, "v2-contas").</summary>
    private const string Contas = "Contas a pagar/receber";

    /// <summary>
    /// Para onde cada assunto leva. As chaves são as do menu da suíte (<c>ChavesSuite</c> e as
    /// dos módulos); <c>MesaDaDirecaoTests</c> fixa cada uma. O terceiro valor é o SETOR onde a
    /// porta mora no menu da direção (21/12/2026: "Financeiro" saiu do Gerente; os setores são
    /// Contas a pagar/receber, Estoque e compras, Resultados e projeções). Glosa e receita glosada
    /// saíram da pauta: a Gestão não se baseia em guia.
    /// </summary>
    public static (string Chave, string Acao, string Modulo) Destino(AssuntoDirecao assunto) => assunto switch
    {
        // 21/12/2026: cada alerta abre a aba Estoque já no chip dele (a tela "estoque" inteira tem abas dentro).
        AssuntoDirecao.EstoqueMinimo => ("estoque-minimo", "Conferir estoque", "Estoque e compras"),
        AssuntoDirecao.EstoqueValidade => ("estoque-validades", "Conferir estoque", "Estoque e compras"),
        // A Conciliação saiu (dez/2026): a cobrança do particular se registra em Pagamentos.
        AssuntoDirecao.PagamentosPendentes => ("pagamentos-recepcao", "Registrar pagamento", "Recepção"),
        // 21/12/2026: Entradas e Saídas viraram UM setor. Quem me deve saiu do menu (a chave segue abrindo a tela
        // antiga); "pacientes devendo" abre Contas no lado do que entra, onde a conta vencida se baixa, adia ou cancela.
        AssuntoDirecao.BancoNaoConciliado => ("extrato-banco", "Conferir extrato", Contas),
        AssuntoDirecao.ContasVencidas => ("contas", "Ver contas", Contas),
        AssuntoDirecao.PacientesDevendo => ("contas-receber", "Ver contas a receber", Contas),
        AssuntoDirecao.DepositoAtrasado => ("recebiveis", "Ver recebíveis", Contas),
        AssuntoDirecao.CaixaNaoConferido => ("fechamento-caixa", "Fechar caixa", Contas),
        AssuntoDirecao.MetaEmRisco => ("metas", "Ver metas", "Resultados e projeções"),
        AssuntoDirecao.OrcamentoEstourado => ("resultado", "Ver tetos", "Resultados e projeções"),
        // D153: a MESMA lista do cartão "Sessões sem evolução" — a da clínica inteira (a porta da equipe,
        // D69) —, não o Meu dia de quem olha: o número do alerta é o da clínica.
        AssuntoDirecao.ProntuarioEmAberto => ("agenda-sem-evolucao", "Ver sessões", "Agenda"),
        AssuntoDirecao.InfusaoAguardando or AssuntoDirecao.InfusaoSemAssinatura
            => ("consultorio-sala-infusao", "Abrir a sala", "Enfermagem"),
        AssuntoDirecao.PacientesNaoVem => ("agenda-confirmacoes", "Ver quem não vem", "Recepção"),
        AssuntoDirecao.LembretesSemResposta => ("agenda-confirmacoes", "Ver confirmações", "Recepção"),
        _ => ("painel-direcao", "Abrir a mesa", "Visão geral")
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
    /// A nota sob o resultado por COMPETÊNCIA na régua (etapa "Dinheiro", out/2026): quanto
    /// dele ainda está a receber e, quando houver, quanta produção do mês ainda não tem valor
    /// lançado — sem ela, o número pareceria completo. Leitura que falhou tem frase própria.
    /// </summary>
    public static string NotaDaCompetencia(ResultadoPorCompetencia? c)
    {
        if (c is null) return "não pôde ser lido agora";
        var nota = c.ReceitaAReceber > 0m
            ? $"inclui {Dinheiro(c.ReceitaAReceber)} a receber"
            : "nada do mês a receber";
        return c.ProducaoSemValor switch
        {
            null => $"{nota} · produção sem valor não conferida",
            0 => nota,
            1 => $"{nota} · 1 atendimento sem valor lançado",
            var n => $"{nota} · {n} atendimentos sem valor lançado"
        };
    }

    /// <summary>
    /// A ocupação de hoje por profissional, do mais cheio para o mais vazio. Quem não tem
    /// jornada declarada não tem ocupação (nula), e vai para o fim — sem inventar 0%.
    /// </summary>
    public static IReadOnlyList<OcupacaoNaMesa> AgendaDeHoje(IEnumerable<ProdutividadeProfissional> hoje) =>
        hoje.Where(p => p.ProfissionalId is not null && p.Agendados + p.Atendidos > 0)
            .Select(p => new OcupacaoNaMesa(p.Nome,
                p.MinutosDisponiveis > 0 ? Math.Clamp((double)p.MinutosOcupados / p.MinutosDisponiveis, 0, 1) : null,
                p.Atendidos, p.Agendados + p.Atendidos))
            .OrderByDescending(o => o.Ocupacao ?? -1)
            .ThenBy(o => o.Profissional, StringComparer.Create(PtBr, false))
            .ToList();
}
