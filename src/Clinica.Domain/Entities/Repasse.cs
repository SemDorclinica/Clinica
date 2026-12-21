namespace Clinica.Domain.Entities;

/// <summary>Como o repasse do profissional é calculado.</summary>
public enum BaseRepasse
{
    /// <summary>Percentual sobre a receita efetivamente recebida dos atendimentos dele.</summary>
    PercentualDaReceita,

    /// <summary>Valor fixo por atendimento realizado, independente do que entrou.</summary>
    ValorPorAtendimento
}

/// <summary>
/// Quanto a clínica repassa a um profissional. Fecha a metade que faltava da feature 09.
///
/// A regra tem vigência porque acordo muda: subir o percentual em setembro não pode
/// reescrever o repasse de agosto, que já foi pago. Apuração antiga continua olhando a
/// regra que valia no período.
/// </summary>
public class RegraRepasse
{
    public int Id { get; set; }

    public int ProfissionalId { get; set; }
    public Profissional? Profissional { get; set; }

    public BaseRepasse Base { get; set; } = BaseRepasse.PercentualDaReceita;

    /// <summary>Percentual de 0 a 100. Usado quando a base é percentual da receita.</summary>
    public decimal? Percentual { get; set; }

    /// <summary>Valor fixo por atendimento. Usado quando a base é por atendimento.</summary>
    public decimal? ValorPorAtendimento { get; set; }

    /// <summary>Restringe a regra a uma modalidade do catálogo. Null = todas.</summary>
    public string? ModalidadeCodigo { get; set; }

    /// <summary>Restringe a regra a um convênio do catálogo. Null = todos.</summary>
    public string? ConvenioCodigo { get; set; }

    /// <summary>
    /// Restringe a regra a um tipo de guia (nov/2026): a mesma operadora paga a consulta e a
    /// sessão de acupuntura por valores diferentes, e o repasse acompanha. Null = todos.
    /// Vale item a item no Repasse do mês: o tipo do código do atendimento de convênio.
    /// </summary>
    public TipoCodigo? TipoGuia { get; set; }

    /// <summary>
    /// Restringe a regra à consulta de UMA especialidade, pelo código do catálogo (dez/2026, pedido do dono:
    /// "quando é consulta por especialidade, não está tendo o seletor da especialidade"). Null = qualquer uma.
    /// Só alcança consulta (<see cref="TipoCodigo.Consulta"/> e <see cref="TipoCodigo.ConsultaEspecialidade"/>):
    /// a especialidade é a do código de faturamento (a da rotação da Petrobras, a da consulta avulsa) e, sem
    /// ela, a da consulta no atendimento. A escolha mora em <c>RegraDoRepasse.EscolherRegra</c>.
    /// </summary>
    public string? EspecialidadeCodigo { get; set; }

    public DateOnly? VigenteDe { get; set; }

    public DateOnly? VigenteAte { get; set; }

    public bool Ativa { get; set; } = true;

    public string? Observacoes { get; set; }

    public DateTime CriadoEm { get; set; } = DateTime.Now;

    public string? CriadoPor { get; set; }

    /// <summary>A regra vale no dia informado?</summary>
    public bool VigenteEm(DateOnly dia)
        => Ativa
           && (VigenteDe is null || dia >= VigenteDe)
           && (VigenteAte is null || dia <= VigenteAte);

    /// <summary>
    /// Como a regra aparece escrita na tela e no lançamento — em pt-BR FIXO, não na cultura
    /// da máquina (out/2026). O texto é GRAVADO (`RepasseApurado.RegraDescricao` e a
    /// observação da saída no caixa), e dois postos escreveriam "R$ 50,00" e "¤50.00" na
    /// mesma coluna; é a regra do `Tributo.Descricao` (parcela 15). E a tela Blazor roda
    /// também na prévia em Linux, onde a cultura do processo é a invariante.
    /// </summary>
    public string Descricao => Base == BaseRepasse.PercentualDaReceita
        ? string.Format(PtBr, "{0:0.##}% da receita", Percentual)
          + (TipoGuia is { } t ? $" de {Unidade(t)}" : string.Empty)
        : string.Format(PtBr, "{0:C} por {1}", ValorPorAtendimento,
            TipoGuia is { } tipo ? Unidade(tipo) : "atendimento");

    /// <summary>
    /// "consulta", "acupuntura", "BSV" — o tipo de guia no meio da frase (nov/2026); com especialidade,
    /// "consulta de psiquiatria" (dez/2026), que é como o demonstrativo explica o valor diferente.
    /// </summary>
    private string Unidade(TipoCodigo tipo)
    {
        if (!string.IsNullOrWhiteSpace(EspecialidadeCodigo))
        {
            var nome = Clinica.Domain.Regras.CatalogoEspecialidades.Nome(EspecialidadeCodigo.Trim());
            return "consulta de " + (nome.Length < 2 || char.IsUpper(nome[1]) ? nome : char.ToLower(nome[0], PtBr) + nome[1..]);
        }
        var rotulo = RotulosEnum.De(tipo);
        // Sigla fica como está ("BSV"); palavra vai para minúscula ("consulta").
        return rotulo.Length > 1 && char.IsUpper(rotulo[1]) ? rotulo : char.ToLower(rotulo[0], PtBr) + rotulo[1..];
    }

    private static readonly System.Globalization.CultureInfo PtBr =
        System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
}

/// <summary>
/// O repasse de um profissional já APURADO para um período.
///
/// Existe para o repasse não ser pago duas vezes. Sem um registro do que já foi apurado,
/// nada impede alguém de gerar o mesmo mês de novo em outra máquina — e o erro só
/// apareceria no extrato, depois do pagamento. Cancelar mantém o registro, com motivo.
/// </summary>
public class RepasseApurado
{
    public int Id { get; set; }

    public int ProfissionalId { get; set; }
    public Profissional? Profissional { get; set; }

    public DateOnly Inicio { get; set; }

    public DateOnly Fim { get; set; }

    /// <summary>Quantos atendimentos entraram na conta.</summary>
    public int Atendimentos { get; set; }

    /// <summary>Receita considerada (nas regras por percentual). Zero nas de valor fixo.</summary>
    public decimal BaseCalculo { get; set; }

    public decimal Valor { get; set; }

    /// <summary>Como foi calculado, congelado no momento da apuração.</summary>
    public string? RegraDescricao { get; set; }

    /// <summary>Saída gerada no caixa para pagar o repasse.</summary>
    public int? LancamentoFinanceiroId { get; set; }
    public LancamentoFinanceiro? Lancamento { get; set; }

    public DateTime CriadoEm { get; set; } = DateTime.Now;

    public string? CriadoPor { get; set; }

    public DateTime? CanceladoEm { get; set; }

    public string? MotivoCancelamento { get; set; }

    public bool Cancelado => CanceladoEm is not null;

    /// <summary>
    /// O que esta apuração pagou, item a item (D94, dez/2026): cada código de convênio e cada
    /// pagamento particular. Apuração antiga, de antes da tabela, não tem itens: ela cobre as
    /// sessões de <see cref="Inicio"/> a <see cref="Fim"/> e os pagamentos até o <see cref="CriadoEm"/>.
    /// </summary>
    public List<ItemRepasseApurado> Itens { get; set; } = [];

    /// <summary>O período informado encosta no desta apuração?</summary>
    public bool Sobrepoe(DateOnly inicio, DateOnly fim) => inicio <= Fim && fim >= Inicio;
}

/// <summary>
/// Uma linha do que a apuração do mês pagou (D94, dez/2026), no molde do <see cref="ItemRepasse"/>.
///
/// Existe para o mesmo dinheiro não entrar em dois repasses: a sessão particular paga DEPOIS da
/// apuração do mês dela entra no primeiro mês aberto, e cancelar e refazer uma apuração não pode
/// pagá-la de novo. A trava é do BANCO: <see cref="Chave"/> tem índice único entre as linhas vivas.
/// </summary>
public class ItemRepasseApurado
{
    /// <summary>Prefixo da chave de um código de convênio: <c>C:{codigoFaturamentoId}</c>.</summary>
    public const string PrefixoCodigo = "C:";

    /// <summary>Prefixo da chave de um pagamento (receita realizada): <c>P:{lancamentoFinanceiroId}</c>.</summary>
    public const string PrefixoPagamento = "P:";

    /// <summary>
    /// Prefixo da chave da sessão de pacote paga pelo valor fixo da regra, que não tem pagamento
    /// próprio (o dinheiro mora no pacote): <c>S:{atendimentoId}</c>.
    /// </summary>
    public const string PrefixoSessao = "S:";

    public int Id { get; set; }

    public int RepasseApuradoId { get; set; }
    public RepasseApurado? Apuracao { get; set; }

    public int AtendimentoId { get; set; }

    public DateOnly DataAtendimento { get; set; }

    /// <summary>O que está sendo pago, com índice único entre as linhas vivas (ver os prefixos).</summary>
    public string Chave { get; set; } = string.Empty;

    public int? CodigoFaturamentoId { get; set; }

    /// <summary>A receita REALIZADA que prova o pagamento particular.</summary>
    public int? LancamentoFinanceiroId { get; set; }

    /// <summary>Quanto conta para a regra: o preço de tabela do código ou o que o pagamento trouxe.</summary>
    public decimal Base { get; set; }

    /// <summary>Repasse desta linha.</summary>
    public decimal Valor { get; set; }

    /// <summary>
    /// Cópia do <see cref="RepasseApurado.CanceladoEm"/>: o índice único filtrado só enxerga colunas
    /// da própria tabela. Cancelar a apuração preenche as duas, no mesmo SaveChanges.
    /// </summary>
    public DateTime? CanceladoEm { get; set; }

    public static string ChaveDoCodigo(int codigoFaturamentoId) => $"{PrefixoCodigo}{codigoFaturamentoId}";

    public static string ChaveDoPagamento(int lancamentoFinanceiroId) => $"{PrefixoPagamento}{lancamentoFinanceiroId}";

    public static string ChaveDaSessao(int atendimentoId) => $"{PrefixoSessao}{atendimentoId}";
}
