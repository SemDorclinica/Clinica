using System.Globalization;
using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>
/// O ATENDIMENTO DE CASAL na agenda (dez/2026, desenho do casal v2.3, fatia 1). O pedido da
/// direção: o marido tem ficha própria e é atendido no mesmo horário da esposa, e o casal paga
/// UMA vez. São dois horários com o mesmo <see cref="Agendamento.CasalId"/>; a titular (quem foi
/// marcado primeiro) leva a entrada única.
///
/// Esta classe é pura (sem banco): quem é titular, quanto o casal paga, os rótulos e o "uma vez
/// por casal" dos leitores de agenda. Quem grava é o <c>CasalService</c>.
/// </summary>
public static class CasalNaAgenda
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A chave nova de um casal — o mesmo formato do <see cref="Agendamento.SerieId"/>.</summary>
    public static string NovoId() => Guid.NewGuid().ToString("N")[..32];

    public static bool EhCasal(Agendamento ag) => ag.CasalId is not null;

    /// <summary>O parceiro: está num casal e não é quem paga.</summary>
    public static bool EhParceiro(Agendamento ag) => ag.CasalId is not null && ag.CasalTitular != true;

    /// <summary>
    /// O tipo de atendimento oferece "Individual | Casal"? Até a fatia 5 (o catálogo diz quem
    /// aceita casal), só a consulta de INFERTILIDADE de código fixo.
    /// </summary>
    public static bool AceitaCasal(bool ehConsulta, string? especialidadeCodigo)
        => ehConsulta && string.Equals(especialidadeCodigo,
            Clinica.Application.Servicos.EspecialidadeCatalogoService.CodigoInfertilidade, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Quanto o casal paga, numa entrada só, na titular: cada um paga a METADE do preço do tipo
    /// na SUA cobrança (decisão do dono, 08/12). Nulo ou zero = aquela pessoa não paga pelo
    /// particular (vai pelo plano). O centavo ímpar fica na titular.
    /// Ex.: 700 + 700 → 350 + 350 = 700; 0 (plano) + 700 → 350.
    /// </summary>
    public static decimal ValorDoCasal(decimal? precoDaTitular, decimal? precoDoParceiro)
        => ParteDaTitular(precoDaTitular) + ParteDoParceiro(precoDoParceiro);

    /// <summary>A metade da titular: o que sobra da metade do parceiro (o centavo ímpar fica nela).</summary>
    public static decimal ParteDaTitular(decimal? preco)
        => preco is > 0m ? preco.Value - ParteDoParceiro(preco) : 0m;

    /// <summary>A metade do parceiro, arredondada para baixo no centavo.</summary>
    public static decimal ParteDoParceiro(decimal? preco)
        => preco is > 0m ? Math.Floor(preco.Value * 100m / 2m) / 100m : 0m;

    /// <summary>"Talita dos Santos + Marcos" — o nome inteiro de quem paga e o primeiro do parceiro.</summary>
    public static string Rotulo(string? titular, string? parceiro)
        => $"{(titular ?? "").Trim()} + {NomeCurto(parceiro, titular)}";

    /// <summary>
    /// A descrição da entrada quando a titular muda (fatia 2): o nome de quem paga passa a ser o do parceiro, e o
    /// "casal:" fica com ele na frente. A trilha da troca mora na auditoria (<c>CasalTitularTrocada</c>).
    /// </summary>
    public static string DescricaoAposTrocaDeTitular(string descricao, string? titular, string? parceiro)
    {
        const string marca = " — casal: ";
        var i = descricao.LastIndexOf(marca, StringComparison.Ordinal);
        var individual = i >= 0 ? descricao[..i] : descricao;
        if (!string.IsNullOrWhiteSpace(titular) && !string.IsNullOrWhiteSpace(parceiro))
            individual = individual.Replace(titular.Trim(), parceiro.Trim(), StringComparison.Ordinal);
        return DescricaoDaEntrada(individual, parceiro, titular);
    }

    /// <summary>A descrição da entrada única (é a que aparece no caixa e no recibo).</summary>
    public static string DescricaoDaEntrada(string descricaoIndividual, string? titular, string? parceiro)
    {
        var texto = $"{descricaoIndividual} — casal: {Rotulo(titular, parceiro)}";
        return texto.Length <= TetoDaDescricao ? texto : texto[..TetoDaDescricao];
    }

    /// <summary>O teto da coluna <c>Lancamentos.Descricao</c>.</summary>
    public const int TetoDaDescricao = 200;

    public static string PrimeiroNome(string? nome)
        => (nome ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

    // As partículas que não diferenciam ninguém ("Maria DE Souza" x "Maria DA Silva").
    private static readonly HashSet<string> Particulas = new(StringComparer.OrdinalIgnoreCase)
        { "de", "da", "do", "das", "dos", "e", "d'", "di", "du", "del", "van", "von" };

    /// <summary>
    /// O nome CURTO de uma pessoa do casal, que a diferencia da outra (bateria leiga na homologação, 08/12: com o
    /// mesmo primeiro nome, "Só HML veio" aparecia duas vezes e "HML e HML" não dizia quem era quem). É a regra única
    /// dos rótulos do casal:
    /// <list type="bullet">
    /// <item>primeiros nomes diferentes → o primeiro nome ("Cecília" x "Rafael");</item>
    /// <item>primeiro nome igual → o primeiro nome + a primeira palavra que difere, sem partículas
    /// ("Ana Souza" x "Ana Lima"; "HML Ana" x "HML Beto");</item>
    /// <item>sem palavra que difira (nome contido no do outro, ou igual) → o nome inteiro.</item>
    /// </list>
    /// A comparação ignora maiúsculas e acentos. Sem o outro nome, é o primeiro nome de sempre.
    /// </summary>
    public static string NomeCurto(string? nome, string? doOutro)
    {
        var meu = Palavras(nome);
        if (meu.Count == 0) return "";
        var outro = Palavras(doOutro);
        if (outro.Count == 0 || !Igual(meu[0], outro[0])) return meu[0];
        for (var i = 1; i < meu.Count; i++)
            if (i >= outro.Count || !Igual(meu[i], outro[i])) return $"{meu[0]} {meu[i]}";
        return (nome ?? "").Trim();
    }

    /// <summary>Os dois nomes curtos do casal, um diferente do outro (ver <see cref="NomeCurto"/>).</summary>
    public static (string Titular, string Parceiro) NomesCurtos(string? titular, string? parceiro)
        => (NomeCurto(titular, parceiro), NomeCurto(parceiro, titular));

    private static List<string> Palavras(string? nome)
    {
        var partes = (nome ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // A primeira palavra fica sempre (é o primeiro nome); as partículas do meio saem da comparação.
        return partes.Where((p, i) => i == 0 || !Particulas.Contains(p)).ToList();
    }

    private static bool Igual(string a, string b)
        => string.Compare(a, b, PtBr, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) == 0;

    /// <summary>
    /// A chave de contagem "uma vez por casal": o casal conta como UMA consulta nos leitores que
    /// contam horários (minutos ocupados, repasse por atendimento). Fora de casal, o próprio horário.
    /// </summary>
    public static string ChaveDeContagem(Agendamento ag) => ag.CasalId ?? "#" + ag.Id;

    /// <summary>Quantas consultas os horários dão, contando cada casal uma vez.</summary>
    public static int Consultas(IEnumerable<Agendamento> horarios)
        => horarios.Select(ChaveDeContagem).Distinct().Count();

    /// <summary>Os minutos de agenda ocupados, com o casal contado uma vez (o mais longo dos dois).</summary>
    public static int MinutosOcupados(IEnumerable<Agendamento> horarios)
        => horarios.GroupBy(ChaveDeContagem).Sum(g => g.Max(a => a.DuracaoEfetiva));

    // ==================== os rótulos ====================

    /// <summary>O outro horário do casal, entre os lidos (o par está no mesmo dia, com o mesmo profissional).</summary>
    public static Agendamento? OutroDoCasal(Agendamento ag, IEnumerable<Agendamento>? lidos)
        => ag.CasalId is null || lidos is null ? null
            : lidos.FirstOrDefault(o => o.Id != ag.Id && o.CasalId == ag.CasalId);

    /// <summary>"Casal com Rafael" — o selo da agenda, da Grade e da janela do horário; nulo fora de casal.</summary>
    public static string? Selo(Agendamento ag, IEnumerable<Agendamento>? lidos)
    {
        if (ag.CasalId is null) return null;
        var nome = NomeCurto(OutroDoCasal(ag, lidos)?.Paciente?.Nome, ag.Paciente?.Nome);
        return nome.Length == 0 ? "Casal" : $"Casal com {nome}";
    }

    /// <summary>A dica do selo: em qual horário fica o pagamento do casal.</summary>
    public static string? DicaDoSelo(Agendamento ag, IEnumerable<Agendamento>? lidos)
    {
        if (ag.CasalId is null) return null;
        var nomeDoOutro = OutroDoCasal(ag, lidos)?.Paciente?.Nome;
        var outro = NomeCurto(nomeDoOutro, ag.Paciente?.Nome);
        // Começa pelo nome COMPLETO: o selo é curto e pode ser cortado com reticências (QA do Design, dez/2026).
        var abre = string.IsNullOrWhiteSpace(nomeDoOutro) ? "Atendimento de casal" : $"Casal com {nomeDoOutro.Trim()}";
        return ag.CasalTitular == true
            ? $"{abre}: os dois no mesmo horário. O pagamento do casal fica neste horário."
            : $"{abre}: os dois no mesmo horário. O pagamento do casal fica no horário de {(outro.Length == 0 ? "quem paga" : outro)}.";
    }

    /// <summary>"Talita dos Santos e Marcos Fictício" — o nome do comprovante: um papel para o casal, titular primeiro.</summary>
    public static string NomesDoComprovante(Agendamento ag, IEnumerable<Agendamento>? lidos)
    {
        var nome = ag.Paciente?.Nome ?? "—";
        if (OutroDoCasal(ag, lidos)?.Paciente?.Nome is not { } outro) return nome;
        return ag.CasalTitular == true ? $"{nome} e {outro}" : $"{outro} e {nome}";
    }

    // ==================== as frases ====================

    /// <summary>A troca de titular não mexe em dinheiro que já foi repassado (§3.7): o caminho é o estorno de sempre.</summary>
    public static string RecusaTrocaComRepasseFechado(string? titular)
        => $"A consulta de {PrimeiroNome(titular)} já entrou num repasse fechado. Estorne o repasse antes, ou estorne a entrada.";

    // ── As frases do estorno no casal (§3.8). Sem dinheiro (casal pelo plano), as mesmas frases sem o valor. ──
    /// <summary>O "casal inteiro" sem falar de dinheiro: a saída do caixa depende da caixinha (QA do Design, dez/2026).</summary>
    public static string EstornoDoCasalInteiro(string? titular, string? parceiro)
        => $"Desfaz a consulta de {NomeCurto(titular, parceiro)} e {NomeCurto(parceiro, titular)}.";

    public static string EstornoSaiDoCaixa(decimal valor) => $"Os {valor.ToString("C2", PtBr)} saem do caixa.";

    public static string EstornoHorariosDoCasal(string? titular, string? parceiro)
        => $"Os horários de {NomeCurto(titular, parceiro)} e {NomeCurto(parceiro, titular)} voltam para \"Agendado\" e poderão ser lançados de novo.";

    public static string EstornoSoDaTitular(string? titular, string? parceiro, decimal valor)
        => $"A consulta de {NomeCurto(titular, parceiro)} é desfeita. "
           + (valor > 0m
               ? $"Os {valor.ToString("C2", PtBr)} passam para {NomeCurto(parceiro, titular)}: a consulta individual custa o mesmo."
               : $"{NomeCurto(parceiro, titular)} segue atendido(a), agora sem casal.");

    public static string EstornoDoParceiro(string? titular, string? parceiro, decimal valor)
        => $"A consulta de {NomeCurto(parceiro, titular)} é desfeita. "
           + (valor > 0m
               ? $"Os {valor.ToString("C2", PtBr)} continuam com {NomeCurto(titular, parceiro)}: a consulta individual custa o mesmo."
               : $"{NomeCurto(titular, parceiro)} segue atendido(a), agora sem casal.");

    // ── O recibo do casal (§3.9) ──
    public static string ItemDoRecibo(string? nome) => $"Consulta de casal — {nome}";

    public const string RecusaReciboDeCadaUm = "O \"Recibo de cada um\" é só da entrada de um casal com as duas partes pagas.";

    public static string RecusaReciboDeCadaUmComUnico(string numero)
        => $"Este pagamento já tem o recibo {numero}, com os dois nomes. Para emitir um recibo de cada um, cancele antes o {numero} "
           + "em Documentos → \"O que já saiu\": no ⋯ da linha do recibo, \"Cancelar o documento…\".";

    /// <summary>O aviso do "só um" quando quem fica é atendido sozinho: a consulta individual custa o mesmo.</summary>
    public static string SoUmFicou(string? fica, string? sai)
        => $"{NomeCurto(sai, fica)} saiu do casal. {NomeCurto(fica, sai)} segue com o horário"
           + " (e com o pagamento, se houver): a consulta individual custa o mesmo.";

    /// <summary>O aviso do "Recebido agora" no horário do parceiro (fatia 2): o pagamento vai para a titular.</summary>
    public static string PagamentoNoParceiro(string? titular, string? parceiro = null)
        => $"O pagamento do casal fica no horário de {NomeCurto(titular, parceiro)}: é registrado lá, uma vez só pelos dois.";

    public const string RecusaSemParceiro = "Escolha o parceiro ou a parceira pela busca de pacientes.";
    public const string RecusaMesmaFicha = "O casal são duas fichas diferentes: escolha a outra pessoa.";
    public const string RecusaTipo = "Só a consulta de infertilidade é marcada em casal.";
    public const string RecusaJaEmCasal = "Este horário já é de um casal.";

    public static string RecusaJuntarComDuasEntradas(string? parceiro, decimal valor)
        => $"{PrimeiroNome(parceiro)} já tem {valor.ToString("C2", PtBr)} no caixa. Estorne essa entrada no Caixa e junte de novo: o casal paga uma vez.";

    /// <summary>
    /// O aviso quando o casal se forma DEPOIS de a titular ter pago e o total muda (casal misto).
    /// O dinheiro nunca muda sozinho (§3.7): quem ajusta é o Financeiro.
    /// </summary>
    public static string? AvisoDeDiferenca(decimal valorDoCasal, decimal pago)
        => valorDoCasal == pago || pago <= 0m ? null
            : $"O casal passa a custar {valorDoCasal.ToString("C2", PtBr)}; há {pago.ToString("C2", PtBr)} lançados. "
              + (pago > valorDoCasal ? "Devolva a diferença pelo Financeiro." : "Cobre a diferença pelo Financeiro.");
}
