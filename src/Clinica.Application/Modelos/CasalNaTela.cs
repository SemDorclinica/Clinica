using System.Globalization;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Modelos;

/// <summary>
/// O que as telas de MARCAR e LANÇAR dizem sobre o casal (dez/2026, desenho do casal v2.3, fatia 1b —
/// telas 06, 10, 11 e D4 da rodada 2 do Design SemDor). A tela só desenha; as frases, o total e o que
/// falta moram aqui, com teste. Quanto o casal paga é <see cref="CasalNaAgenda.ValorDoCasal"/>.
/// </summary>
public static class CasalNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string RotuloQuemVem = "Quem vem";
    public const string Individual = "Individual";
    public const string Casal = "Casal";
    public const string RotuloParceiro = "Parceiro(a)";
    public const string BuscarParceiro = "Digite o nome do parceiro ou da parceira";
    public const string QuemEAtendido = "Quem é atendido";
    public const string ClassificarComo = "Classificar como";
    public const string TrocarForma = "Trocar forma";
    public const string DicaDoParticular = "Só para relatório e repasse. No particular não há guia de convênio.";

    public const string FaltaParceiroBotao = "Falta: escolha o parceiro(a)";
    /// <summary>
    /// Os avisos do lançamento do casal: sem repetição, e o "Atendimento PARTICULAR…" de cada um vira UM aviso que diz
    /// a quem vale ("para os dois", ou o nome), sem caixa alta (QA do Design, dez/2026).
    /// </summary>
    public static IReadOnlyList<string> AvisosDoCasal(IEnumerable<string> avisos, string titular, string parceiro,
        bool titularParticular, bool parceiroParticular)
    {
        var lista = avisos.Distinct().ToList();
        if (lista.RemoveAll(a => a == Servicos.AtendimentoService.AvisoParticular) == 0) return lista;
        var quem = titularParticular && parceiroParticular ? "para os dois"
            : "para " + (titularParticular ? CasalNaAgenda.NomeCurto(titular, parceiro) : CasalNaAgenda.NomeCurto(parceiro, titular));
        lista.Insert(0, $"Atendimento particular {quem}: não há guia a faturar. O registro das sessões fica; o pagamento é no caixa, ou sai do pacote quando o paciente tem um.");
        return lista;
    }

    /// <summary>"classificar Rafael" no particular (não há guia) ou "a guia de Rafael" pelo plano.</summary>
    public static string FaltaClassificar(string? nome, bool particular, string? doOutro = null)
    {
        var quem = string.IsNullOrWhiteSpace(nome) ? "o parceiro(a)" : CasalNaAgenda.NomeCurto(nome, doOutro);
        return particular ? $"classificar {quem}" : $"a guia de {quem}";
    }

    /// <summary>A frase do clique quando falta classificar alguém do particular.</summary>
    public static string RecusaSemClassificar(string? nome, string? doOutro = null)
        => $"Escolha em \"{ClassificarComo}\" a especialidade de {(string.IsNullOrWhiteSpace(nome) ? "cada um" : CasalNaAgenda.NomeCurto(nome, doOutro))}: é para relatório e repasse.";

    /// <summary>O rótulo da coluna da guia: "Classificar como" quando ninguém vai pelo plano.</summary>
    public static string RotuloDaGuia(bool titularParticular, bool parceiroParticular)
        => titularParticular && parceiroParticular ? ClassificarComo : InfertilidadeNaTela.RotuloDaGuia;

    /// <summary>A dica sob a tabela: no plano, a guia da operadora não muda (decisão D2 do dono, 08/12).</summary>
    public static string DicaDaGuia(bool titularParticular, bool parceiroParticular, string? convenio)
        => titularParticular && parceiroParticular ? DicaDoParticular
            : $"Classificação interna. A guia enviada {(string.IsNullOrWhiteSpace(convenio) ? "ao convênio" : "à " + convenio)} continua \"Infertilidade\".";

    /// <summary>
    /// O parceiro vai pelo particular? Ficha sem plano (ou "a definir") é sempre particular; com plano, vale a
    /// escolha da tela.
    /// </summary>
    public static bool ParceiroEhParticular(Paciente? parceiro, bool escolheuParticular)
        => parceiro is null || parceiro.ConvenioADefinir || SessaoParticular.PelaFicha(parceiro) || escolheuParticular;

    /// <summary>
    /// A forma que o parceiro recebe ao ser escolhido: a da titular, quando ele tem plano; senão particular.
    /// </summary>
    public static bool FormaInicialDoParceiro(Paciente parceiro, bool titularParticular)
        => parceiro.ConvenioADefinir || SessaoParticular.PelaFicha(parceiro) || titularParticular;

    /// <summary>
    /// "(21) 99162-4480 · Particular" — a segunda linha do cartão do parceiro. O telefone sai com a máscara mesmo
    /// quando a ficha antiga o guardou só com dígitos (bateria HML, dez/2026: "22999990002" no quadro do casal).
    /// </summary>
    public static string LinhaDoParceiro(Paciente parceiro, bool particular)
    {
        var forma = particular ? FormaDeAtendimentoNaTela.RotuloParticular : FormaDeAtendimentoNaTela.RotuloConvenio(parceiro);
        return string.IsNullOrWhiteSpace(parceiro.Telefone) ? forma : $"{Telefone.Formatar(parceiro.Telefone)} · {forma}";
    }

    /// <summary>
    /// O quadro do total. <paramref name="precoDoTipo"/> é o preço do particular do tipo (nulo ou zero = sem preço
    /// na tabela). Cada um paga a metade na SUA cobrança; quem vai pelo plano paga zero nesta fatia (o
    /// complemento com plano é a fatia 4). <paramref name="recebidoAgora"/>: no horário novo, o "Recebido agora, no
    /// balcão" ligado — o valor entra no caixa já na marcação, e a frase não pode dizer "nada no caixa ainda".
    /// </summary>
    public static ResumoDoCasal Resumo(bool marcar, string titular, string parceiro, bool titularParticular,
        bool parceiroParticular, decimal? precoDoTipo, bool recebidoAgora = false)
    {
        var parteTitular = titularParticular ? CasalNaAgenda.ParteDaTitular(precoDoTipo) : 0m;
        var parteParceiro = parceiroParticular ? CasalNaAgenda.ParteDoParceiro(precoDoTipo) : 0m;
        var total = parteTitular + parteParceiro;
        var guias = (titularParticular ? 0 : 1) + (parceiroParticular ? 0 : 1);
        var semPreco = (titularParticular || parceiroParticular) && precoDoTipo is not > 0m;

        var rotulo = titularParticular && parceiroParticular ? "Casal · particular"
            : !titularParticular && !parceiroParticular ? "Casal · pelo plano"
            : "Casal misto";

        var (a, b) = CasalNaAgenda.NomesCurtos(titular, parceiro);
        // A entrada única fica na titular; com a titular pelo plano, o parceiro paga a sua metade no próprio
        // atendimento (ReceitaDoParticularService, provisório até o complemento da fatia 4).
        var pagante = titularParticular ? a : b;
        var partes = total <= 0m ? null
            : titularParticular && parceiroParticular ? $"{Dinheiro(parteTitular)} + {Dinheiro(parteParceiro)}"
            : titularParticular ? $"{Dinheiro(parteTitular)} de {a}; {b} pelo plano"
            : $"{a} pelo plano; {Dinheiro(parteParceiro)} de {b}";

        var guiasTexto = guias switch
        {
            0 => "Nenhuma guia.",
            1 => $"1 guia, na carteirinha de {(titularParticular ? b : a)}.",
            _ => "2 guias, uma por carteirinha."
        };
        // O particular entra no caixa quando o atendimento NASCE (ReceitaDoParticularService): no Lançar é agora;
        // no Marcar, quando a sessão for lançada (o Finalizar).
        var caixa = semPreco
            ? "o preço do particular não está na tabela, então nada entra no caixa: a sessão aparece na Conciliação para lançar o valor."
            : total <= 0m ? "nada no caixa."
            : marcar && recebidoAgora ? "o valor recebido no balcão entra no caixa agora, no horário de " + a + "."
            : marcar ? $"nada no caixa ainda. No Finalizar, 1 lançamento de {total.ToString("C2", PtBr)} em nome de {pagante}."
            : $"1 lançamento de {total.ToString("C2", PtBr)} em nome de {pagante}, agora.";
        var consequencia = $"{(marcar ? "Ao marcar" : "Ao lançar")}: {caixa} {guiasTexto}";

        return new ResumoDoCasal(rotulo, semPreco ? "sem preço" : total > 0m ? total.ToString("C2", PtBr) : Guias(guias),
            partes, consequencia, total);
    }

    /// <summary>"O pagamento" do lado direito: uma linha com o total e em nome de quem.</summary>
    public static string Pagamento(ResumoDoCasal resumo)
        => resumo.Total > 0m ? $"{resumo.Rotulo} · {resumo.Total.ToString("C2", PtBr)} ({resumo.Partes})." : $"{resumo.Rotulo} · nada no caixa.";

    /// <summary>"Cecília Moura Brandão + Rafael" — a linha "Paciente" do resumo.</summary>
    public static string Pacientes(string? titular, string? parceiro) => CasalNaAgenda.Rotulo(titular, parceiro);

    /// <summary>
    /// "Cecília e Rafael Brandão" — o resumo à direita, que é estreito: os primeiros nomes e o último sobrenome
    /// quando é o mesmo; senão "Cecília e Rafael" (QA do Design, dez/2026).
    /// </summary>
    public static string NomesCurtos(string? titular, string? parceiro)
    {
        string Ultimo(string? n) => n?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } p ? p[^1] : "";
        var (a, b) = CasalNaAgenda.NomesCurtos(titular, parceiro);
        var sobrenome = Ultimo(titular);
        return sobrenome.Length > 0 && string.Equals(sobrenome, Ultimo(parceiro), StringComparison.OrdinalIgnoreCase)
            ? $"{a} e {b} {sobrenome}" : $"{a} e {b}";
    }

    /// <summary>O subtítulo da janela do horário: a faixa e, no casal, com quem (QA do Design: o título só dizia a titular).</summary>
    public static string? SubtituloDaJanela(string? faixa, string? par)
        => string.IsNullOrWhiteSpace(par) ? faixa : $"{faixa} · Com {par.Trim()} · mesmo horário";

    /// <summary>A linha "Guias" do resumo: uma por carteirinha de quem vai pelo plano.</summary>
    public static string GuiasDoCasal(string titular, string parceiro, bool titularParticular, bool parceiroParticular)
        => (titularParticular, parceiroParticular) switch
        {
            (true, true) => "nenhuma",
            (false, false) => "2, uma por carteirinha",
            (false, true) => $"1 ({CasalNaAgenda.NomeCurto(titular, parceiro)})",
            _ => $"1 ({CasalNaAgenda.NomeCurto(parceiro, titular)})"
        };

    public static string RotuloDoBotao(bool marcar) => marcar ? "Marcar o casal" : "Lançar o casal";

    /// <summary>O desfecho depois de gravar.</summary>
    public static string Desfecho(bool marcar, DateTime quando, string titular, string parceiro)
        => marcar
            ? $"Casal marcado para {quando:dd/MM/yyyy 'às' HH:mm}: {NomesCurtos(titular, parceiro)}, os dois no mesmo horário."
            : $"Casal lançado: {NomesCurtos(titular, parceiro)}. A sessão continua aberta para o profissional atender e finalizar.";

    // ==================== a janela do horário ====================

    public const string AvisoNaJanela =
        "Os dois estão no mesmo horário: chegada, remarcar, cancelar e falta valem para os dois. Para um só, use \"Só um dos dois\".";

    // ── O recibo do casal (fatia 2, §3.9) ──
    public const string RotuloReciboDeCadaUm = "Recibo de cada um";
    public const string DicaReciboDeCadaUm = "Dois recibos do mesmo pagamento, cada um com a parte e o nome de uma pessoa do casal";

    public static string FeitoRecibosDeCadaUm(IEnumerable<string> numeros) => $"Recibos {string.Join(" e ", numeros)} emitidos.";

    // ── O "só um" (fatia 2, §3.7) ──
    public const string TituloSoUm = "Só um dos dois";
    public const string RotuloFaltaDosDois = "Marcar falta dos dois";
    public const string RotuloCancelarOsDois = "Cancelar os dois";
    public const string RotuloRemarcarOsDois = "Remarcar os dois";

    // "doOutro": o nome da outra pessoa do casal, para o rótulo diferenciar os dois (CasalNaAgenda.NomeCurto).
    public static string RotuloSoVeio(string? quem, string? doOutro = null) => $"Só {CasalNaAgenda.NomeCurto(quem, doOutro)} veio";
    public static string RotuloCancelarSo(string? quem, string? doOutro = null) => $"Cancelar só {CasalNaAgenda.NomeCurto(quem, doOutro)}";
    public static string RotuloRemarcarSo(string? quem, string? doOutro = null) => $"Remarcar só {CasalNaAgenda.NomeCurto(quem, doOutro)}";

    public static string DicaSoVeio(string? veio, string? faltou)
        => $"{CasalNaAgenda.NomeCurto(faltou, veio)} fica com falta e sai do casal; {CasalNaAgenda.NomeCurto(veio, faltou)} segue com o horário e com o pagamento.";

    // As perguntas do "só um" em três linhas curtas: quem fica, quem sai e para onde vai o pagamento (QA do Design).
    public const string RotuloVoltar = "Voltar";

    public static string PerguntaSoVeio(string? veio, string? faltou)
        => $"Falta só para {CasalNaAgenda.NomeCurto(faltou, veio)}.\n{CasalNaAgenda.NomeCurto(veio, faltou)} fica no horário, sem casal.\n"
           + $"Pagamento: fica com {CasalNaAgenda.NomeCurto(veio, faltou)}.";

    public static string PerguntaCancelarSo(string? sai, string? fica, string faixa)
        => $"{CasalNaAgenda.NomeCurto(sai, fica)} sai ({faixa}).\n{CasalNaAgenda.NomeCurto(fica, sai)} fica, sem casal.\n"
           + $"Pagamento: fica com {CasalNaAgenda.NomeCurto(fica, sai)}.";

    /// <summary>O casal só se desfaz quando a nova data for CONFIRMADA no Remarcar (QA do Design, dez/2026).</summary>
    /// <remarks><paramref name="valores"/> (R19-D3): a linha de <see cref="ValoresAoSeparar"/>, quando há preço.</remarks>
    public static string PerguntaRemarcarSo(string? sai, string? fica, string? valores = null)
        => $"{CasalNaAgenda.NomeCurto(sai, fica)} vai para outra data.\n{CasalNaAgenda.NomeCurto(fica, sai)} fica neste horário, sem casal.\n"
           + $"Pagamento: fica com {CasalNaAgenda.NomeCurto(fica, sai)}.\n"
           + (string.IsNullOrWhiteSpace(valores) ? "" : valores + "\n")
           + "Se desistir, nada muda.";

    /// <summary>
    /// Quanto cada um paga no casal e quanto passa a pagar separado (R19-D3, homologação R2): o casal custava
    /// R$ 150 + R$ 150 e, sozinha, a Ana passava a R$ 300 sem aviso nenhum. Quem vai pelo plano aparece "pelo plano".
    /// Nulo quando nenhum dos dois tem preço do particular — não há o que dizer.
    /// </summary>
    public static string? ValoresAoSeparar(string? sai, string? fica, bool saiEhTitular, decimal? precoSai, decimal? precoFica)
    {
        if (precoSai is not > 0m && precoFica is not > 0m) return null;
        string Parte(decimal? preco, bool titular) => preco is not > 0m ? "pelo plano"
            : (titular ? CasalNaAgenda.ParteDaTitular(preco) : CasalNaAgenda.ParteDoParceiro(preco)).ToString("C2", PtBr);
        string Inteiro(decimal? preco) => preco is > 0m ? preco.Value.ToString("C2", PtBr) : "pelo plano";
        var nSai = CasalNaAgenda.NomeCurto(sai, fica);
        var nFica = CasalNaAgenda.NomeCurto(fica, sai);
        return $"Valor: no casal, {nSai} {Parte(precoSai, saiEhTitular)} e {nFica} {Parte(precoFica, !saiEhTitular)}. "
               + $"Separados, cada um paga a consulta individual: {nSai} {Inteiro(precoSai)} na nova data e {nFica} {Inteiro(precoFica)} neste horário.";
    }

    /// <summary>O aviso no topo do Remarcar de um só do casal.</summary>
    public static string AvisoRemarcarSo(string? sai, string? fica)
        => $"Só {CasalNaAgenda.NomeCurto(sai, fica)} muda de data. Ao salvar, {CasalNaAgenda.NomeCurto(fica, sai)} fica no horário de agora, sem casal, "
           + $"com o pagamento. Se fechar sem salvar, nada muda.";

    /// <summary>A linha principal da cobrança do casal na lista de pagamentos: "Consulta de casal · Luana e Diego".</summary>
    public static string CobrancaDoCasal(string nomes) => $"Consulta de casal · {nomes}";

    /// <summary>
    /// "Sessão 08/12/2026 às 14:00" — o recebimento já está na coluna Situação (QA do Design, dez/2026). O HORÁRIO
    /// entrou no D27 (homologação 11/12/2026): duas consultas de casal no mesmo dia pareciam a mesma cobrada duas vezes.
    /// </summary>
    public static string CobrancaDoCasalDetalhe(DateTime sessao)
        => "Sessão " + sessao.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// D27 (homologação 11/12/2026): na ficha do PARCEIRO a lista dizia "Nenhuma cobrança registrada", e a consulta do
    /// casal está cobrada na ficha da titular. A linha diz onde ela está, com a data e o horário.
    /// </summary>
    public static string CobradaNaFichaDaTitular(DateTime sessao, string? titular)
        => $"A consulta de casal de {sessao.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture)} é cobrada na ficha de "
           + $"{(string.IsNullOrWhiteSpace(titular) ? "quem é titular do casal" : titular.Trim())}: escolha essa ficha para receber ou emitir o recibo.";

    public static string FeitoSoVeio(string? veio, string? faltou)
        => $"Falta marcada para {CasalNaAgenda.NomeCurto(faltou, veio)}. {CasalNaAgenda.NomeCurto(veio, faltou)} segue no horário.";

    public static string FeitoCancelarSo(string? sai, string? fica)
        => $"Horário de {CasalNaAgenda.NomeCurto(sai, fica)} cancelado. {CasalNaAgenda.NomeCurto(fica, sai)} segue no horário.";
    /// <summary>
    /// O aviso do "Editar o horário" de um horário de casal (bateria da Jade, dez/2026): a tela não falava do casal e
    /// oferecia "Recebido agora" no parceiro, que o serviço recusa depois. Ali o pagamento NÃO se oferece.
    /// </summary>
    /// <remarks>
    /// <paramref name="meu"/> (R19-D2, homologação R2): o nome de quem está no horário aberto. Com ele, a titular
    /// é dita pelo nome curto que a diferencia ("HML Ana", e não "HML") — o mesmo dos botões do "só um".
    /// </remarks>
    public static string AvisoNaEdicao(string? outro, bool ehTitular, string? titular, string? meu = null)
    {
        var com = string.IsNullOrWhiteSpace(outro) ? "Horário de casal" : $"Horário de casal com {outro.Trim()}";
        return ehTitular
            ? $"{com}: chegada, remarcar, cancelar e falta valem para os dois. O pagamento do casal fica neste horário."
            : $"{com}: chegada, remarcar, cancelar e falta valem para os dois. O pagamento do casal fica no horário de "
              + $"{(string.IsNullOrWhiteSpace(titular) ? "quem paga" : CasalNaAgenda.NomeCurto(titular, meu))}: o que você receber aqui é registrado lá.";
    }

    public const string RotuloDesfazer = "Desfazer o casal";
    public const string RotuloAcrescentar = "Acrescentar parceiro(a)";
    public const string RotuloJuntar = "Juntar ao casal";
    public const string RotuloDeixarSeparados = "Deixar separados";

    /// <summary>A pergunta do Remarcar quando o novo horário já tem outra pessoa sozinha, na mesma hora (R19-D4).</summary>
    public static string PerguntaJuntarNoMesmoHorario(string? meu, string? outro, DateTime horario)
        => $"{CasalNaAgenda.NomeCurto(outro, meu)} já está sozinho(a) às {horario.ToString("HH:mm", PtBr)} de "
           + $"{horario.ToString("dd/MM", PtBr)} com o mesmo profissional.\nJuntar {CasalNaAgenda.NomeCurto(meu, outro)} "
           + $"e {CasalNaAgenda.NomeCurto(outro, meu)} num horário de casal? Se deixar separados, ficam dois atendimentos individuais na mesma hora.";

    public static string FeitoJuntar(string? titular, string? parceiro) => $"Casal formado: {Pacientes(titular, parceiro)}.";
    public const string JuntarVazio = "Não há outro horário solto com este profissional neste dia. Use \"Acrescentar parceiro(a)\".";

    public static string PerguntaDesfazer(string titular, string parceiro)
        => $"{CasalNaAgenda.NomeCurto(titular, parceiro)} e {CasalNaAgenda.NomeCurto(parceiro, titular)} continuam marcados, cada um no seu horário. "
           + "Nada é cancelado e o dinheiro já lançado não muda.";

    public static string PerguntaCancelar(string titular, string parceiro, string faixa)
        => $"Cancelar o horário do casal {CasalNaAgenda.NomeCurto(titular, parceiro)} e {CasalNaAgenda.NomeCurto(parceiro, titular)} ({faixa})? Os dois saem da agenda.";

    /// <summary>
    /// A pergunta do "Cancelar o horário" na LINHA de um casal da Agenda do dia (homologação, dez/2026): o serviço
    /// cancela os dois, e a pergunta antiga citava só um. Sem o nome do parceiro (fora da lista lida), ainda diz
    /// que é casal.
    /// </summary>
    public static string PerguntaCancelarNaLinha(string paciente, string? parceiro, string faixa)
        => string.IsNullOrWhiteSpace(parceiro)
            ? $"Cancelar o horário do casal de {paciente} ({faixa})? Os dois saem da agenda."
            : PerguntaCancelar(paciente, parceiro, faixa);

    /// <summary>"Horário do casal Ana e Beto cancelado." — o aviso depois do cancelamento do casal inteiro.</summary>
    public static string FeitoCancelarCasal(string paciente, string? parceiro)
        => string.IsNullOrWhiteSpace(parceiro)
            ? $"Horário do casal de {paciente} cancelado. Os dois saíram da agenda."
            : $"Horário do casal {Pacientes(paciente, parceiro)} cancelado. Os dois saíram da agenda.";

    /// <summary>
    /// "o casal Ana e Beto": quem recebe o comprovante do casal, com os dois nomes no MESMO formato
    /// (homologação, dez/2026 — Recepção D8: o "Ana Lima + Beto" misturava nome inteiro e nome curto).
    /// </summary>
    public static string CasalDoComprovante(string titular, string parceiro)
        => $"o casal {CasalNaAgenda.NomeCurto(titular, parceiro)} e {CasalNaAgenda.NomeCurto(parceiro, titular)}";

    public static string DicaAcrescentar(string paciente)
        => $"O horário de {CasalNaAgenda.PrimeiroNome(paciente)} vira o da titular: o pagamento do casal fica nele. "
           + "O parceiro(a) entra no mesmo horário, com o mesmo profissional.";

    public static string DicaJuntar(string paciente)
        => $"Escolha o horário do parceiro(a) de {CasalNaAgenda.PrimeiroNome(paciente)}: mesmo profissional, mesmo dia. "
           + "Quem já pagou fica como titular.";

    /// <summary>"Rafael Teles · 10:30" — a opção do "Juntar ao casal".</summary>
    public static string OpcaoDeJuntar(Agendamento a) => $"{a.Paciente?.Nome ?? "(sem nome)"} · {a.DataHora:HH\\:mm}";

    private static string Guias(int n) => n == 1 ? "1 guia" : $"{n} guias";

    private static string Dinheiro(decimal v) => v.ToString("N2", PtBr);

    /// <summary>O chip da linha do casal nas Confirmações (fatia 3): o mesmo "Casal" da Grade e da janela.</summary>
    public const string SeloNaConfirmacao = "Casal";

    public static string DicaNaConfirmacao(string? parceiro, string? titular = null)
        => $"Consulta de casal: uma mensagem só, no telefone de quem paga. A resposta vale também para {CasalNaAgenda.NomeCurto(parceiro, titular)}.";
}

/// <summary>O quadro do total do casal: rótulo, valor em destaque, as duas metades e a linha "Ao marcar".</summary>
public sealed record ResumoDoCasal(string Rotulo, string Destaque, string? Partes, string Consequencia, decimal Total);
