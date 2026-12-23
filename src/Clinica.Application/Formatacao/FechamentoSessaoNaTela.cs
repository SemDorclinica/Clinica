using System.Globalization;
using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Formatacao;

/// <summary>Uma linha de insumo como a pessoa a deixou no formulário (quantidade é TEXTO: "0," vira "0,5").</summary>
public sealed record InsumoDigitado(int ItemId, string Nome, string? Quantidade);

/// <summary>
/// O que a pessoa deixou no formulário do fechamento, cru — antes de qualquer leitura. É a
/// entrada de <see cref="FechamentoSessaoNaTela.Montar"/>, que decide se dá para concluir.
/// </summary>
public sealed record EntradaDoFechamento(
    int AgendamentoId,
    bool TemPacote,
    bool DebitarPacote,
    bool GerarLancamento,
    bool FicaAReceber,
    string? Valor,
    FormaPagamento? Forma,
    string? Parcelas,
    DateOnly DataPagamento,
    DateOnly Vencimento,
    string? Adquirente,
    string? Bandeira,
    int? CategoriaId,
    IReadOnlyList<InsumoDigitado> Insumos,
    bool JaNoCaixaSemForma = false);

/// <summary>
/// O que o formulário de FECHAMENTO DA SESSÃO afirma e decide (out/2026, migrado do
/// <c>FechamentoSessaoViewModel</c> WPF da Recepção). As regras são as da parcela 6 e das
/// que vieram depois, e nenhuma delas pode morar no Razor:
///
/// - tudo é PROPOSTA confirmada, nunca automático (o valor sugerido vem com a procedência);
/// - o PACOTE que vence primeiro é o que o serviço debitaria sozinho — a tela não promete outro;
/// - o PARTICULAR é perguntado SEMPRE sobre o dinheiro, e a pergunta tem DUAS respostas:
///   pago agora, ou fica a receber com vencimento (set/2026);
/// - a forma de pagamento nunca é "Convênio" (o dinheiro do convênio entra pela conciliação do pagamento);
/// - o resumo NÃO promete registrar o atendimento (parcela 65): quando o formulário abre ele já está registrado.
///
/// A leitura do que se digita é a MESMA do WPF (<see cref="LeituraDeValores"/>): valor por
/// <c>TentarLerDecimal</c>, quantidade de insumo por <c>TentarLerQuantidade</c>.
/// </summary>
public static class FechamentoSessaoNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A barreira do ato de concluir — o bit EXATO do <c>Exigir</c> do VM WPF.</summary>
    public const Permissao BitConcluir = Permissao.EditarAgenda;

    /// <summary>
    /// A barreira do CAIXA: <c>LancarAtendimento</c> OU <c>EditarFinanceiro</c> (parcela 62 — um
    /// OU, <c>PodeAlgum</c>/<c>ExigirAlgum</c>). Só o Financeiro fechava a quarta ponta para o
    /// perfil que faz as outras três.
    /// </summary>
    public const Permissao BitsDoCaixa = Permissao.LancarAtendimento | Permissao.EditarFinanceiro;

    public const string Titulo = "Concluir atendimento";

    /// <summary>
    /// O título da MESMA janela quando ela abre para uma sessão JÁ concluída — o "Fechar sessão…" do menu da Agenda
    /// do dia. Homologação 21/12/2026 (2ª rodada): o menu dizia "Fechar sessão (pacote, insumo, caixa)…" e abria
    /// "Concluir atendimento" só com o pagamento. A janela mostra só o que falta decidir; o menu e o título dizem o
    /// mesmo nome, sem prometer as três partes.
    /// </summary>
    public const string TituloDoFechamento = "Fechar sessão";

    /// <summary>
    /// O nome da MESMA janela quando a sessão já está concluída e só falta o dinheiro (22/12/2026): "Fechar sessão" e
    /// "Concluir sessão" não diziam que ali se recebe. O botão da linha na Agenda do dia é o <see cref="RotuloReceber"/>.
    /// </summary>
    public const string TituloReceber = "Receber o pagamento";

    /// <summary>O botão da linha da Agenda do dia que abre o <see cref="TituloReceber"/>.</summary>
    public const string RotuloReceber = "Receber";

    /// <summary>
    /// A sessão é particular e nada além do pagamento resta decidir: sem pacote a debitar e sem insumo a baixar. Vale para
    /// quem ainda não pagou e para a entrada que já está no caixa sem a forma. O parceiro do casal, cobrado na sessão da
    /// titular, não tem o que receber aqui.
    /// </summary>
    public static bool SoFaltaReceber(PropostaFechamento p)
        => p.EhParticular && !p.TemPacote && p.Insumos.Count == 0 && (p.SugereLancamento || p.EntradaSemForma is not null);

    /// <summary>O título da janela: quem abre da sessão já concluída lê "Receber o pagamento" ou "Fechar sessão".</summary>
    public static string TituloDaJanela(PropostaFechamento? p, bool jaConcluida)
        => !jaConcluida ? Titulo : p is not null && SoFaltaReceber(p) ? TituloReceber : TituloDoFechamento;

    /// <summary>O botão principal, com o que o clique vai fazer. A sessão recém-concluída segue com "Concluir sessão".</summary>
    public static string BotaoPrincipal(PropostaFechamento? p, bool jaConcluida, bool gerarLancamento, bool ficaAReceber, bool ocupado)
    {
        if (!jaConcluida) return ocupado ? "Concluindo…" : "Concluir sessão";
        if (ocupado) return "Gravando…";
        if (p is null || !SoFaltaReceber(p) || !gerarLancamento) return TituloDoFechamento;
        return ficaAReceber ? "Deixar a receber" : "Registrar pagamento";
    }

    /// <summary>
    /// A categoria que já vem escolhida (22/12/2026): a de receita chamada "Particular", quando a sessão é particular e a
    /// clínica tem essa categoria ativa. Continua dando para trocar; sem ela, fica "(sem categoria)" como sempre.
    /// </summary>
    public static int? CategoriaInicial(PropostaFechamento p, IEnumerable<CategoriaFinanceira> receitas)
        => !p.EhParticular ? null
            : receitas.FirstOrDefault(c => c.Tipo == TipoLancamento.Entrada && c.Ativa
                && (string.Equals(c.Nome?.Trim(), "Particular", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.Nome?.Trim(), "Particulares", StringComparison.OrdinalIgnoreCase)))?.Id;

    /// <summary>As formas que o balcão escolhe — "Convênio" nunca: aquele dinheiro entra pela conciliação do pagamento.</summary>
    public static IReadOnlyList<FormaPagamento> Formas { get; } = Enum.GetValues<FormaPagamento>()
        .Where(f => f != FormaPagamento.Convenio).ToArray();

    private const string EscolhaDoPacote = "É o pacote que vence primeiro — o mesmo que o sistema debitaria sozinho. ";
    private const string SessaoCompradaJaPaga = "Sessão comprada já foi paga: não cobre de novo no caixa.";

    public const string TextoPacote = EscolhaDoPacote + SessaoCompradaJaPaga;

    /// <summary>
    /// A legenda do "Debitar pacote" (R34-D2, dez/2026): "já foi paga" só quando NADA falta receber do
    /// pacote. Vendido com "Cobrar depois", a sessão está no pacote e o dinheiro é o do pacote — cobrar de novo
    /// no caixa continua errado, mas dizer "paga" fazia o balcão esquecer o que o paciente ainda deve.
    ///
    /// <paramref name="jaDebitadoAMao"/> (D209, dez/2026): o pacote é o que a pessoa debitou na tela de Pacotes, que
    /// pode não ser o que vence primeiro, e nada mais será debitado; fica só o aviso de não cobrar de novo.
    /// </summary>
    public static string LegendaDoPacote(SaldoPacote? pacote, bool jaDebitadoAMao = false)
    {
        var escolha = jaDebitadoAMao ? "" : EscolhaDoPacote;
        return escolha + pacote?.ValorAReceber switch
        {
            > 0m and var falta => $"A sessão já está no pacote ({falta.ToString("C", PtBr)} a receber do pacote): não cobre de novo no caixa.",
            null => "A sessão já está no pacote: não cobre de novo no caixa.",
            _ => SessaoCompradaJaPaga
        };
    }

    public const string TextoInsumos =
        "Sugerido a partir do que a última sessão gastou. Corrija o que for diferente; em branco não baixa nada.";

    public const string TextoParticular =
        "Atendimento PARTICULAR: o dinheiro desta sessão só entra no sistema por aqui. Sem registro, ela continua com o botão “Receber” na Agenda do dia, na data da sessão, e o balcão é avisado na próxima visita.";

    /// <summary>
    /// D80: a sessão particular que já entrou no caixa (recebida, sem forma). O texto de cima dizia que o dinheiro
    /// "só entra no sistema por aqui", e o valor logo abaixo dizia que ele já estava no caixa.
    /// </summary>
    public const string TextoParticularJaNoCaixa =
        "Atendimento PARTICULAR: esta sessão já está no caixa, como recebida. Falta só dizer como o paciente pagou.";

    /// <summary>D80: o texto do particular conforme a sessão já esteja ou não no caixa.</summary>
    public static string TextoDoParticular(bool jaNoCaixaSemForma) => jaNoCaixaSemForma ? TextoParticularJaNoCaixa : TextoParticular;

    /// <summary>D80: sem a forma, numa sessão já no caixa — o "fica a receber" está desligado ali, então não é citado.</summary>
    public const string ErroSemFormaJaNoCaixa =
        "Diga como o paciente pagou (Pix, cartão, dinheiro…). A sessão já está no caixa: falta só a forma.";

    public const string TextoSemPermissaoCaixa =
        "Seu usuário não tem permissão para registrar pagamento. Peça a quem cuida do Financeiro: é o botão “Receber” desta sessão, na Agenda do dia.";

    public const string TextoVencimento =
        "Vira conta a receber do paciente; aparece em Contas a pagar/receber › Contas e, vencida, no aviso do balcão.";

    public const string TituloDosAvisos = "O atendimento foi concluído e está registrado, MAS:";

    /// <summary>
    /// O PARTICULAR tem o título dele (homologação 11/12/2026, 2ª rodada): o do convênio fazia a
    /// recepção procurar algo que o particular não tem.
    /// </summary>
    public const string TituloDosAvisosParticular = "O atendimento particular foi concluído, MAS:";

    /// <summary>O título dos avisos certo para a sessão: convênio ou particular.</summary>
    public static string TituloDosAvisosDe(bool ehParticular) => ehParticular ? TituloDosAvisosParticular : TituloDosAvisos;

    public const string RodapeDosAvisos = "Resolva em Contas a pagar/receber — a sessão não precisa ser refeita.";

    /// <summary>
    /// D80: quem não tem o Financeiro (a recepção) não é mandada a um módulo que não abre: o rodapé pede a quem
    /// cuida do Financeiro.
    /// </summary>
    public const string RodapeDosAvisosSemFinanceiro =
        "A sessão não precisa ser refeita. Peça a quem cuida do Financeiro para acertar; não lance o dinheiro de novo.";

    public static string RodapeDosAvisosDe(bool podeVerFinanceiro) => podeVerFinanceiro ? RodapeDosAvisos : RodapeDosAvisosSemFinanceiro;

    /// <summary>
    /// Os recados do LANÇAMENTO (parcela 62) — a NC reaberta, o anúncio do 2º código. Não são
    /// falha: ficam SEPARADOS dos avisos, com outra cor.
    /// </summary>
    public const string TituloDosRecados = "O lançamento do atendimento também avisou:";

    public static string Subtitulo(PropostaFechamento p) => $"{p.Paciente} · {p.Data.ToString("dd/MM/yyyy", PtBr)}";

    /// <summary>"Pacote 10 sessões — 7 de 10 restantes": o que vai ser debitado, por extenso.</summary>
    public static string? RotuloDoPacote(PropostaFechamento p)
        => p.PacoteADebitar is { } pacote ? $"{pacote.Nome} — {pacote.SaldoRotulo}" : null;

    /// <summary>D135: a frase do pacote quando a sessão já foi debitada à mão hoje — e de qual pacote.</summary>
    public static string? JaDebitadoAMao(PropostaFechamento p)
        => p.PacoteJaDebitadoAMao && p.PacoteADebitar is { } pacote
            ? $"Esta sessão já foi debitada hoje pela tela de Pacotes, do {pacote.Nome}. Ao concluir, esse débito fica ligado "
              + "a este atendimento e nada mais sai do saldo."
            : null;

    /// <summary>O valor sugerido no formato do campo ("120,00"); vazio quando não há sugestão.</summary>
    public static string? ValorInicial(PropostaFechamento p) => p.ValorSugerido?.ToString("0.00", PtBr);

    /// <summary>
    /// De onde veio o valor. Sem preço sugerido no PARTICULAR, a frase diz POR QUE o campo está
    /// vazio — vazio sem explicação num particular se lê como "grátis".
    /// </summary>
    public static string? ProcedenciaDoValor(PropostaFechamento p)
        => p.ProcedenciaDoValor
           ?? (p.ParticularSemPreco
               ? "sem histórico nem tabela de preço para o particular — informe o valor combinado"
               : null);

    /// <summary>A cobrança nasce marcada só quando o serviço a sugere E quem está no balcão pode lançar.</summary>
    /// <summary>
    /// A cobrança nasce marcada só quando o serviço a sugere E quem está no balcão pode lançar. Com a sessão já no
    /// caixa SEM forma (dez/2026), ela também nasce marcada: o que falta é só dizer como foi pago.
    /// </summary>
    public static bool GerarLancamentoInicial(PropostaFechamento p, bool podeCaixa)
        => (p.SugereLancamento || p.EntradaSemForma is not null) && podeCaixa;

    /// <summary>O rótulo do checkbox do caixa: completar a entrada que já está lá, ou registrar o pagamento.</summary>
    public static string RotuloDoCaixa(PropostaFechamento p)
        => p.EntradaSemForma is null ? "Registrar como esta sessão foi paga" : "Informar como esta sessão foi paga";

    /// <summary>
    /// "Casal · 150,00 + 150,00": o valor do fechamento de um casal diz que é casal e como se divide (titular
    /// primeiro) — "R$ 300" sozinho parecia cobrar uma pessoa em dobro. Nulo fora do casal.
    /// </summary>
    public static string? RotuloDoCasal(PropostaFechamento p)
        => p.PartesDoCasal is { Count: > 1 } partes
            ? "Casal · " + string.Join(" + ", partes.Select(v => v.ToString("N2", PtBr)))
            : null;

    /// <summary>
    /// A legenda do valor: a divisão do casal, quando há, antes de dizer de onde o valor veio.
    /// </summary>
    public static string? DicaDoValor(PropostaFechamento p)
        => (RotuloDoCasal(p), ProcedenciaDoValor(p)) switch
        {
            ({ } casal, { } origem) => $"{casal} — {origem}",
            ({ } casal, null) => casal,
            (null, var origem) => origem
        };

    /// <summary>
    /// Sugestão de insumo maior que o saldo entra ZERADA: preencher o campo com um número que a
    /// baixa vai recusar é oferecer um erro pronto.
    /// </summary>
    public static string? QuantidadeInicial(InsumoSugerido i) => i.SemSaldo ? null : i.Quantidade.ToString("0.##", PtBr);

    public static string SaldoDoInsumo(InsumoSugerido i) => $"saldo {i.Saldo.ToString("0.##", PtBr)} {i.Unidade}";

    public static bool EhCartao(FormaPagamento? forma) => forma is FormaPagamento.CartaoCredito or FormaPagamento.CartaoDebito;

    /// <summary>
    /// Uma frase com o que o botão vai fazer, lida ANTES do clique. Não promete registrar o atendimento
    /// (parcela 65): ele já está registrado quando o formulário abre.
    ///
    /// O PARTICULAR tem a frase dele (dez/2026, bateria leiga da homologação): "Particular · lançado no caixa"
    /// quando a entrada já está lá, ou "Particular." quando ainda não. Desde dez/2026 nenhuma das frases fala de guia.
    ///
    /// Com <paramref name="jaDebitadoAMao"/> (D209) o botão não debita: ele liga ao atendimento o débito que a tela de
    /// Pacotes já fez hoje, o mesmo que o bloco do pacote diz (<see cref="JaDebitadoAMao"/>).
    /// </summary>
    public static string Resumo(bool temPacote, bool debitarPacote, bool gerarLancamento, bool ficaAReceber,
        bool particular = false, bool jaNoCaixaSemForma = false, bool jaDebitadoAMao = false)
    {
        var abertura = !particular ? "O atendimento já está registrado."
            : jaNoCaixaSemForma ? "Particular · lançado no caixa."
            : "Particular.";
        var partes = new List<string>();
        if (temPacote && debitarPacote)
            partes.Add(jaDebitadoAMao ? "liga a este atendimento o débito do pacote já feito hoje" : "debita 1 sessão do pacote");
        if (gerarLancamento)
            partes.Add(jaNoCaixaSemForma ? "grava como foi pago nessa mesma entrada"
                : ficaAReceber ? "registra a sessão como A RECEBER, com vencimento"
                : "lança a entrada no caixa");
        if (partes.Count == 0) return abertura + " Não há mais nada a registrar.";
        return abertura + " Concluir " + string.Join(" e ", partes) + ".";
    }

    /// <summary>
    /// Lê o formulário e devolve a decisão para o <see cref="FechamentoSessaoService.ConcluirAsync"/>,
    /// ou o erro a mostrar perto do botão. A ORDEM das conferências é a do WPF: valor, forma,
    /// parcelas do cartão, quantidade de cada insumo.
    /// </summary>
    public static DecisaoFechamento? Montar(EntradaDoFechamento e, out string? erro)
    {
        erro = null;

        decimal? valor = null;
        if (e.GerarLancamento)
        {
            if (!LeituraDeValores.TentarLerDecimal(e.Valor, out var lido))
            {
                erro = "Informe um valor maior que zero (ex.: 120,00) ou desmarque a cobrança desta sessão.";
                return null;
            }
            valor = lido;

            if (!e.FicaAReceber && e.Forma is null)
            {
                erro = e.JaNoCaixaSemForma ? ErroSemFormaJaNoCaixa
                    : "Diga como o paciente pagou (Pix, cartão, dinheiro…) — ou marque \"fica a receber\".";
                return null;
            }

            // D259: a data apagada chega como 01/01/0001. A tela pede a data; não grava outra no lugar.
            var hoje = DateOnly.FromDateTime(DateTime.Today);
            erro = e.FicaAReceber
                ? DatasDigitadas.Conferir(e.Vencimento, "a data em que a cobrança vence", hoje, aceitaFuturo: true)
                : DatasDigitadas.Conferir(e.DataPagamento, "a data do pagamento", hoje);
            if (erro is not null) return null;
        }

        var cartao = EhCartao(e.Forma);
        var parcelas = 1;
        if (e.GerarLancamento && !e.FicaAReceber && cartao &&
            (!int.TryParse(e.Parcelas, NumberStyles.Integer, PtBr, out parcelas) || parcelas < 1 || parcelas > 36))
        {
            erro = "Informe de 1 a 36 parcelas para o cartão.";
            return null;
        }

        var insumos = new List<InsumoAConsumir>();
        foreach (var linha in e.Insumos)
        {
            if (!LeituraDeValores.TentarLerQuantidade(linha.Quantidade, out var quantidade))
            {
                erro = $"A quantidade de {linha.Nome} não é um número válido.";
                return null;
            }
            if (quantidade > 0) insumos.Add(new InsumoAConsumir(linha.ItemId, quantidade));
        }

        return new DecisaoFechamento(
            e.AgendamentoId,
            DebitarPacote: e.TemPacote && e.DebitarPacote,
            GerarLancamento: e.GerarLancamento,
            Valor: valor,
            Forma: e.Forma,
            CategoriaId: e.CategoriaId,
            Insumos: insumos,
            FicaAReceber: e.GerarLancamento && e.FicaAReceber,
            Vencimento: e.GerarLancamento && e.FicaAReceber ? e.Vencimento : null,
            Adquirente: cartao ? e.Adquirente : null,
            Bandeira: cartao ? e.Bandeira : null,
            Parcelas: e.Forma == FormaPagamento.CartaoCredito ? parcelas : 1,
            DataPagamento: e.GerarLancamento && !e.FicaAReceber ? e.DataPagamento : null);
    }

    /// <summary>
    /// A mensagem inteira dos avisos (o texto que o WPF mostrava) — a parte que FALHOU e segura o
    /// formulário aberto. Fechar com um "pronto" mandaria a secretária embora achando que o
    /// pacote baixou.
    /// </summary>
    public static string MensagemDosAvisos(ResultadoFechamento r, bool ehParticular = false, bool podeVerFinanceiro = true)
        => TituloDosAvisosDe(ehParticular) + "\n• " + string.Join("\n• ", r.Avisos) + "\n\n" + RodapeDosAvisosDe(podeVerFinanceiro);
}
