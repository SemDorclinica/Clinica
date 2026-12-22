using System.Globalization;
using Clinica.Application.Formatacao;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Uma linha da tabela de preço, já escrita para a tela.</summary>
public sealed record LinhaDePrecoConvenio(
    int PrecoId,
    string Convenio,
    string Descricao,
    string Valor,
    string Vigencia,
    /// <summary>Vigente HOJE — é o valor que a conciliação está propondo agora.</summary>
    bool ValendoAgora,
    /// <summary>A situação em palavras: valendo agora, ainda não vale, vigência encerrada ou inativo.</summary>
    string Situacao);

/// <summary>
/// O que a tela TABELA DE PREÇO POR CONVÊNIO afirma (out/2026, etapa 6 do Gerente — a tela
/// saiu do WPF para o Blazor). Era o <c>PrecosConvenioViewModel</c> com a <c>LinhaPreco</c> e o
/// <c>PrecoEdicaoViewModel</c>: o filtro (convênio + "só o que vale hoje"), o resumo que DIZ
/// que está filtrado, a frase do vazio, a leitura do valor digitado e as frases de gravar e de
/// excluir. Quem lê e grava é a tela, com o MESMO <see cref="PrecoConvenioService"/>.
///
/// Quem negocia tabela com a operadora é a direção; quem concilia guia é o balcão. O
/// Financeiro lê a mesma tabela que esta tela escreve — nenhuma cópia.
/// </summary>
public static class PrecosConvenioNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string TodosConvenios = "Todos os convênios";

    public const string VazioSemTabela =
        "Nenhum preço cadastrado. Sem tabela, a conciliação continua pedindo o valor digitado — o sistema não inventa um valor de mercado.";

    public const string VazioComFiltro = "Nenhum preço bate com o filtro — limpe-o para ver a tabela inteira.";

    public const string Cadastrado = "Preço cadastrado — a conciliação já vai propor esse valor.";

    public const string Atualizado = "Preço atualizado. Vale para os atendimentos novos; o que já foi lançado não muda.";

    public const string Excluido = "Preço excluído.";

    /// <summary>Preço da sessão inteira da Unimed com eletro (acupuntura + eletro).</summary>
    public const decimal SessaoComEletro = 350.00m;

    /// <summary>
    /// D125: o valor da sessão inteira com eletro DESTE convênio. Só o da Unimed (Padrão) é conhecido (R$ 350,00);
    /// para os outros — o Intercâmbio inclusive — o sistema não tem esse número, e o aviso dá só a regra, nunca o
    /// número da Unimed. A família vem do catálogo (ou do próprio código do embutido); código desconhecido não é Unimed.
    /// </summary>
    public static decimal? SessaoComEletroDo(string? convenioCodigo)
    {
        var codigo = convenioCodigo?.Trim();
        if (string.IsNullOrEmpty(codigo)) return null;
        var familia = CatalogoConvenios.Ativos.FirstOrDefault(e => string.Equals(e.Codigo, codigo, StringComparison.OrdinalIgnoreCase))?.Familia
                      ?? (Enum.TryParse<Convenio>(codigo, out var embutido) ? embutido : (Convenio?)null);
        return familia == Convenio.UnimedPadrao ? SessaoComEletro : null;
    }

    /// <summary>
    /// O aviso do item eletro: o preço dele é o COMPLEMENTO da sessão (a sessão com eletro DESTE convênio menos a
    /// acupuntura dele, na vigência que se edita). Sem um dos dois — ou com a acupuntura já maior que a sessão —, mostra
    /// só a regra, sem números (D125), e cada caso diz o que falta de verdade: mandar cadastrar a acupuntura que já está
    /// na tabela fazia a pessoa voltar atrás de um preço que existe (D212).
    /// </summary>
    public static string AvisoDoComplementoDaEletro(string? convenioCodigo, decimal? precoDaAcupuntura)
    {
        const string regra = "O preço do item eletro é o COMPLEMENTO da sessão: o valor da sessão com eletro menos o da acupuntura deste convênio. ";
        const string nunca = "Nunca cadastre aqui o valor da sessão inteira.";
        if (precoDaAcupuntura is not > 0)
            return regra + "Cadastre primeiro o preço da acupuntura. " + nunca;
        if (SessaoComEletroDo(convenioCodigo) is not { } sessao)
            return regra + "A acupuntura já está na tabela; o sistema não tem o valor da sessão com eletro deste convênio: " +
                           "confirme esse valor com a operadora e desconte a acupuntura. " + nunca;
        if (precoDaAcupuntura >= sessao)
            return regra + "O preço da acupuntura na tabela já alcança o da sessão com eletro: confira o preço da acupuntura antes. " + nunca;
        var acup = precoDaAcupuntura.Value;
        var complemento = sessao - acup;
        return $"O preço do item eletro é o COMPLEMENTO da sessão: o valor da sessão com eletro ({sessao.ToString("C", PtBr)}) " +
               $"menos o da acupuntura deste convênio ({acup.ToString("C", PtBr)}) = {complemento.ToString("C", PtBr)}. " +
               $"Nunca cadastre os {sessao.ToString("C", PtBr)} inteiros aqui: a sessão passaria a valer " +
               $"{(sessao + acup).ToString("C", PtBr)} e o repasse e a previsão inflam.";
    }

    public static LinhaDePrecoConvenio LinhaDe(PrecoConvenio p, DateOnly hoje) => new(
        PrecoId: p.Id,
        // O NOME da operadora na tela, o código no cadastro: o nome é o que a direção
        // reconhece, o código é a identidade que a conciliação casa.
        Convenio: CatalogoConvenios.Nome(p.ConvenioCodigo),
        Descricao: Descricao(p.Tipo, p.Especialidade),
        // pt-BR fixo: o WPF escrevia na cultura da máquina ("R$145.00" num posto em inglês).
        Valor: p.Valor.ToString("C", PtBr),
        Vigencia: p.Vigencia,
        ValendoAgora: p.VigenteEm(hoje),
        Situacao: Situacao(p, hoje));

    /// <summary>Sem RotulosEnum a tela escreveria "ConsultaEspecialidade" e "ClinicaDaDor".</summary>
    public static string Descricao(TipoCodigo tipo, Especialidade? especialidade)
        => especialidade is { } e
            ? $"{RotulosEnum.De(tipo)} ({RotulosEnum.De(e)})"
            : RotulosEnum.De(tipo);

    /// <summary>
    /// "Valendo agora" é o que responde à pergunta real: o cadastro tem o histórico inteiro, e
    /// sem a marca não dá para saber qual linha a conciliação está propondo hoje. Fora de
    /// vigência, a tela diz POR QUÊ: o reajuste que começa mês que vem e o preço antigo já
    /// encerrado são respostas diferentes — o WPF escrevia "fora de vigência" para os dois, e
    /// também para o preço desligado.
    /// </summary>
    public static string Situacao(PrecoConvenio p, DateOnly hoje)
    {
        if (!p.Ativo) return "inativo";
        if (p.VigenteDe is { } de && hoje < de) return "ainda não vale";
        if (p.VigenteAte is { } ate && hoje > ate) return "vigência encerrada";
        return "valendo agora";
    }

    /// <summary>
    /// As operadoras COM preço cadastrado, em ordem — oferecer as sem linha daria filtro que só
    /// leva a vazio. A primeira opção é sempre <see cref="TodosConvenios"/>.
    /// </summary>
    public static IReadOnlyList<string> OpcoesDeConvenio(IEnumerable<LinhaDePrecoConvenio> todas)
        => [TodosConvenios, .. todas.Select(l => l.Convenio).Distinct()
            .OrderBy(n => n, StringComparer.Create(PtBr, ignoreCase: false))];

    /// <summary>Atualizar não pode desfazer o filtro de quem está trabalhando — a escolha fica, se ainda existir.</summary>
    public static string ManterEscolha(string? escolhido, IReadOnlyList<string> opcoes)
        => escolhido is not null && opcoes.Contains(escolhido) ? escolhido : TodosConvenios;

    public static bool FiltroAtivo(string? convenio, bool soValendoHoje)
        => (convenio ?? TodosConvenios) != TodosConvenios || soValendoHoje;

    /// <summary>O filtro em memória, sobre o que já foi lido (o padrão da tela de Consultas da Recepção).</summary>
    public static IReadOnlyList<LinhaDePrecoConvenio> Filtrar(
        IEnumerable<LinhaDePrecoConvenio> todas, string? convenio, bool soValendoHoje)
    {
        var c = convenio ?? TodosConvenios;
        return todas.Where(p => (c == TodosConvenios || p.Convenio == c)
                                && (!soValendoHoje || p.ValendoAgora)).ToList();
    }

    /// <summary>
    /// O resumo DIZ que está filtrado: "6 preços" e "6 de 30 no filtro" respondem perguntas
    /// diferentes. O "valendo hoje" continua sendo o do TOTAL.
    /// </summary>
    public static string Resumo(IReadOnlyCollection<LinhaDePrecoConvenio> todas, int noFiltro, bool filtroAtivo)
    {
        var vigentes = todas.Count(p => p.ValendoAgora);
        return todas.Count == 0
            ? "Nenhum preço cadastrado — a conciliação continua pedindo o valor digitado."
            : filtroAtivo
                ? $"{noFiltro} de {Plural.Contar(todas.Count, "preço", "preços")} no filtro · {vigentes} valendo hoje no total."
                : $"{Plural.Contar(noFiltro, "preço cadastrado", "preços cadastrados")} · {vigentes} valendo hoje.";
    }

    /// <summary>"Não há preço" e "nenhum bate com o filtro" são respostas diferentes.</summary>
    public static string Vazio(bool filtroAtivo) => filtroAtivo ? VazioComFiltro : VazioSemTabela;

    public static string Concluido(bool novo) => novo ? Cadastrado : Atualizado;

    /// <summary>A pergunta de excluir: excluir é para o que foi cadastrado ERRADO; o resto se ENCERRA pela vigência.</summary>
    public static string PerguntaDeExcluir(LinhaDePrecoConvenio linha)
        => $"Apagar o preço de {linha.Convenio} ({linha.Descricao})? Se ele já propôs "
           + "valor a algum atendimento, prefira ENCERRAR pela vigência: os lançamentos guardam "
           + "o valor copiado, mas apagar a linha apaga a explicação de por que aquela "
           + "atendimento valeu aquilo.";

    // ---------------------------------------------------------------- formulário

    /// <summary>
    /// Os convênios oferecidos no formulário: os ATIVOS — e, na edição, também o do próprio
    /// preço quando ele foi desligado depois. O WPF oferecia só os ativos, e o preço de uma
    /// operadora desligada abria com o convênio em branco e recusava o Salvar ("Escolha o
    /// convênio"), sem jeito de corrigir nem de encerrar a vigência dele.
    ///
    /// D127: com <paramref name="soQuemGeraGuia"/> (o formulário de PREÇO), só o convênio que gera guia, como a aba
    /// Prazos: o preço do Particular e do "A definir" nunca é usado (a sessão deles nasce com o código Não aplicável).
    /// A Regra de repasse não passa o filtro: lá o Particular faz sentido. O do próprio preço continua oferecido.
    /// </summary>
    public static IReadOnlyList<ConvenioCadastro> ConveniosDoFormulario(
        IEnumerable<ConvenioCadastro> catalogo, string? codigoAtual, bool soQuemGeraGuia = false)
        => catalogo.Where(c => (c.Ativo
                                && (!soQuemGeraGuia
                                    || (c.GeraGuia && !string.Equals(c.Codigo, ConvenioCadastro.CodigoParticular, StringComparison.OrdinalIgnoreCase))))
                               || (codigoAtual is not null
                                   && string.Equals(c.Codigo, codigoAtual, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>O valor gravado de volta ao campo, em pt-BR ("145", "62,5").</summary>
    public static string ParaCampo(decimal valor) => valor.ToString("0.##", PtBr);

    /// <summary>
    /// Confere o formulário na ORDEM do WPF (convênio, depois valor) e lê o valor pela MESMA
    /// <see cref="LeituraDeValores.TentarLerDecimal"/>: aceita "1.250,00" e "1250.00" e recusa
    /// o zero — preço zero é o mesmo que não ter tabela. Falso = <paramref name="erro"/> diz o quê.
    /// </summary>
    public static bool Conferir(string? convenioCodigo, string? valorDigitado, out decimal valor, out string? erro)
    {
        valor = 0m;
        if (string.IsNullOrWhiteSpace(convenioCodigo))
        {
            erro = "Escolha o convênio.";
            return false;
        }
        if (!LeituraDeValores.TentarLerDecimal(valorDigitado, out valor) || valor <= 0m)
        {
            erro = "Informe quanto a operadora paga por este procedimento (ex.: 145,00).";
            return false;
        }
        erro = null;
        return true;
    }

    // ---------------- Prazos (homologação 21/12/2026) ----------------

    /// <summary>
    /// O subtítulo da aba Prazos, com a MESMA regra que a Visão geral e a Previsão de recebimento dizem: sem
    /// prazo, a previsão conta o atendimento como a receber no próprio mês — não "fica em aberto".
    /// </summary>
    public const string SubtituloDosPrazos =
        "Em quantos dias cada operadora paga. Sem prazo informado, a previsão da Mesa conta os atendimentos daquela "
        + "operadora como a receber no próprio mês.";

    /// <summary>
    /// A frase acima da lista de prazos. A lista tem TODA operadora ativa que gera guia; a Visão geral só cita a que
    /// teve atendimento no mês (homologação 21/12/2026: a Mesa dizia 4 sem prazo e esta aba "5 de 5", com o
    /// "Personalizado", que não teve atendimento). A frase diz as duas contas e nomeia as que a Mesa cita.
    /// </summary>
    public static string ResumoDosPrazos(int total, int semPrazo, IReadOnlyList<string> semPrazoComAtendimentoNoMes)
    {
        if (semPrazo == 0) return "Todas com prazo informado.";
        var inicio = $"{semPrazo} de {total} sem prazo.";
        var k = semPrazoComAtendimentoNoMes.Count;
        if (k == 0)
            return $"{inicio} {(semPrazo == 1 ? "Ela não teve" : "Nenhuma delas teve")} atendimento neste mês, e a Visão geral não "
                   + (semPrazo == 1 ? "a cita." : "as cita.");
        var nomes = string.Join(", ", semPrazoComAtendimentoNoMes);
        if (k == semPrazo)
            return $"{inicio} {(k == 1 ? "Ela teve" : "Todas tiveram")} atendimento neste mês e "
                   + $"{(k == 1 ? "aparece" : "aparecem")} na Visão geral: {nomes}.";
        return $"{inicio} {(k == 1 ? "1 teve" : $"{k} tiveram")} atendimento neste mês e "
               + $"{(k == 1 ? "aparece" : "aparecem")} na Visão geral: {nomes}. "
               + (semPrazo - k == 1 ? "A outra só entra na Mesa quando tiver atendimento." : "As outras só entram lá quando tiverem atendimento.");
    }
}
