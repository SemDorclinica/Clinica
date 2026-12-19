namespace Clinica.Domain.Entities;

/// <summary>
/// Entidade central do sistema: cada código/guia faturável.
/// Os campos de BAIXA registram quando a secretária efetivou a guia — é o que impede
/// que o 2º código seja esquecido (a causa da perda de faturas no sistema antigo).
/// FATURAMENTO apenas: não há nenhum campo de valor recebido / recebíveis.
/// </summary>
public class CodigoFaturamento
{
    public int Id { get; set; }

    public int AtendimentoId { get; set; }
    public Atendimento? Atendimento { get; set; }

    public TipoCodigo Tipo { get; set; }

    /// <summary>
    /// Especialidade da consulta: preenchida na consulta avulsa (informada no lançamento) e na
    /// Petrobras (acupuntura faturada como consulta de especialidade, pela rotação).
    /// </summary>
    public Especialidade? Especialidade { get; set; }

    /// <summary>Código da especialidade no catálogo (permite especialidades criadas pela clínica). Null = embutida.</summary>
    public string? EspecialidadeCodigo { get; set; }

    public OrdemCodigo Ordem { get; set; }

    /// <summary>Data a partir da qual a guia pode/deve ser faturada. Para o 2º código = data do atendimento + 24h.</summary>
    public DateOnly DataPrevistaFaturamento { get; set; }

    public FormaObtencao FormaObtencao { get; set; }

    public StatusCodigo Status { get; set; } = StatusCodigo.Aberto;

    /// <summary>Texto explicativo da conduta (ex.: instrução de inversão de datas do BSV).</summary>
    public string? Descricao { get; set; }

    // ---------- Campos de BAIXA (registro de faturamento) ----------

    /// <summary>Quando a secretária registrou que esta guia foi efetivamente faturada. Nulo = ainda em aberto.</summary>
    public DateOnly? DataBaixa { get; set; }

    /// <summary>Número/código real da guia gerada no sistema do convênio.</summary>
    public string? NumeroGuiaReal { get; set; }

    /// <summary>
    /// A guia de consulta no padrão ANS conferida na baixa (nov/2026) — só existe nas guias cujo
    /// convênio pede a conferência (hoje, as consultas da Saúde Petrobras). Nula nas demais.
    /// </summary>
    public GuiaTissConsulta? GuiaAns { get; set; }

    public string? UsuarioBaixa { get; set; }
    public string? ObservacaoBaixa { get; set; }

    // ---------- Observação da pendência (por que ainda não foi baixada) ----------

    /// <summary>
    /// Anotação do responsável quando a guia NÃO pôde ser baixada na hora (ex.: "portal
    /// da Unimed fora do ar", "aguardando o paciente enviar o QR Code"). Fica visível na
    /// pendência para, no futuro, saber por que o caso continua em aberto. Independe da
    /// baixa — é sobre o que está impedindo a baixa.
    /// </summary>
    public string? ObservacaoPendencia { get; set; }

    /// <summary>Quando a observação da pendência foi anotada/atualizada (para exibir "há N dias").</summary>
    public DateTime? ObservacaoPendenciaEm { get; set; }

    // ---------- Não conformidade (fechamento de ciclo — "rodar as pendências") ----------

    /// <summary>
    /// Justificativa registrada quando, ao rodar as pendências, a guia não pôde ser baixada dentro do
    /// prazo do ciclo. Marcar como não conformidade SILENCIA a pendência (sai do painel e dos avisos)
    /// e deixa o motivo documentado no relatório. Só volta a ser pendência se for reaberta manualmente.
    /// </summary>
    public string? NaoConformidadeJustificativa { get; set; }

    /// <summary>Quando a guia foi marcada como não conformidade (para exibir no relatório).</summary>
    public DateTime? NaoConformidadeEm { get; set; }

    // ---------- Lote TISS (exportação à operadora) ----------

    /// <summary>Lote TISS em que a guia foi exportada. Nulo = ainda não entrou em lote.</summary>
    public int? LoteTissId { get; set; }
    public LoteTiss? Lote { get; set; }

    // ---------- Glosa (recusa do convênio) ----------

    public StatusGlosa Glosa { get; set; } = StatusGlosa.SemGlosa;
    public DateOnly? DataGlosa { get; set; }
    public string? MotivoGlosa { get; set; }

    /// <summary>Código do motivo na tabela de glosas da ANS (padroniza o registro).</summary>
    public string? MotivoGlosaCodigo { get; set; }

    /// <summary>Data-limite para recorrer da glosa junto à operadora (prazo contratual, padrão 30 dias).</summary>
    public DateOnly? DataLimiteRecurso { get; set; }

    public DateOnly? DataReapresentacao { get; set; }

    /// <summary>True quando a baixa já foi registrada.</summary>
    public bool Baixado => DataBaixa.HasValue;

    /// <summary>
    /// O código JÁ FOI OBTIDO? Hoje é a baixa (<see cref="DataBaixa"/>) OU o número real da guia
    /// preenchido: o 2º código da eletro é obtido +24h depois (<see cref="DataPrevistaFaturamento"/>)
    /// e nem sempre baixado no mesmo ato. Só leitura, derivado (sem coluna, sem migration). Hoje NINGUÉM
    /// no código de produção lê este campo (D40): a previsão de recebimento e o repasse da sessão com
    /// eletro, que o liam (#15, 17/12/2026), passaram a contar a eletro pelo atendimento (726fe9be).
    /// Fica para quem precisar de "o código já foi obtido?" sem refazer a regra; só o teste
    /// EletroEPetrobrasDoConveniosTests o confere.
    /// </summary>
    public bool CodigoObtido => DataBaixa.HasValue || !string.IsNullOrWhiteSpace(NumeroGuiaReal);

    /// <summary>Glosas ativas (glosada ou reapresentada, ainda não recuperadas).</summary>
    public bool GlosaEmAberto => Glosa is StatusGlosa.Glosada or StatusGlosa.Reapresentada;

    /// <summary>Guia dispensada da pendência por ter sido justificada como não conformidade numa rodada.</summary>
    public bool EmNaoConformidade => Status == StatusCodigo.NaoConformidade;

    /// <summary>
    /// Está pendente quando ainda não teve baixa, é faturável e sua data prevista já chegou (na data de referência).
    /// Códigos NaoAplicavel (não faturáveis) e NaoConformidade (justificados na rodada) nunca são pendência.
    /// </summary>
    public bool EstaPendente(DateOnly referencia) =>
        !Baixado && Status != StatusCodigo.NaoAplicavel && Status != StatusCodigo.NaoConformidade
        && DataPrevistaFaturamento <= referencia;

    /// <summary>
    /// O prazo de decisão da rodada venceu: a guia continua pendente e já se passaram
    /// <paramref name="prazoDias"/> dias (padrão 10) desde que ela VIROU PENDENTE
    /// (<see cref="DataPrevistaFaturamento"/>). A partir daí o sistema EXIGE uma decisão — baixa ou
    /// não conformidade — e bloqueia o uso até que ela seja tomada.
    ///
    /// A contagem começa na data prevista, e não no atendimento, porque antes dela a guia sequer podia
    /// ser resolvida: o 2º código só existe +24h depois. Contar do atendimento daria ao 2º código um
    /// prazo real menor que o do 1º, cobrando decisão sobre uma guia que ninguém tinha como tirar.
    /// (<see cref="EstaPendente"/> usa a mesma data — as duas noções ficam ancoradas no mesmo ponto.)
    ///
    /// <paramref name="ativacao"/> é a data em que a rodada passou a valer (1ª execução nesta versão).
    /// Guias que viraram pendentes ANTES dela contam o prazo a partir da ativação — assim o backlog
    /// acumulado ganha um período de carência e não bloqueia tudo de uma vez logo na primeira abertura.
    /// Null (testes/legado) = conta puramente pela data prevista.
    /// </summary>
    public bool PrazoDecisaoVencido(DateOnly referencia, int prazoDias, DateOnly? ativacao = null)
    {
        if (!EstaPendente(referencia)) return false;
        var origem = DataPrevistaFaturamento;
        // Backlog anterior à ativação: o prazo só começa a contar a partir da ativação (carência).
        if (ativacao is { } inicio && origem < inicio)
            origem = inicio;
        return referencia.DayNumber - origem.DayNumber >= prazoDias;
    }

    /// <summary>Aplica a baixa (registro de faturamento).</summary>
    public void DarBaixa(DateOnly data, string? numeroGuia, string? usuario, string? observacao)
    {
        // Glosa numa guia que ainda não tem baixa só existe por estorno feito antes de 11/12/2026,
        // quando o estorno não a encerrava. Ela é da guia antiga (está na trilha da guia) e não pode
        // nascer presa ao número desta baixa, como se a operadora tivesse glosado a guia nova.
        if (!Baixado && Glosa != StatusGlosa.SemGlosa)
            EncerrarGlosa();
        DataBaixa = data;
        NumeroGuiaReal = numeroGuia;
        UsuarioBaixa = usuario;
        ObservacaoBaixa = observacao;
        Status = StatusCodigo.Baixado;
    }

    /// <summary>
    /// Registra (ou limpa) a observação sobre por que a guia ainda não foi baixada.
    /// Texto vazio limpa a anotação. Carimba a data para a pendência mostrar desde quando.
    /// </summary>
    public void RegistrarObservacaoPendencia(string? observacao)
    {
        var texto = string.IsNullOrWhiteSpace(observacao) ? null : observacao.Trim();
        ObservacaoPendencia = texto;
        ObservacaoPendenciaEm = texto is null ? null : DateTime.Now;
    }

    /// <summary>
    /// Marca a guia como não conformidade ao rodar as pendências: registra a justificativa e SILENCIA
    /// a pendência (deixa de aparecer no painel e nos avisos). Só é possível numa guia ainda em aberto.
    /// </summary>
    public void MarcarNaoConformidade(string justificativa)
    {
        if (Baixado)
            throw new InvalidOperationException("Uma guia já baixada não pode virar não conformidade.");
        if (string.IsNullOrWhiteSpace(justificativa))
            throw new InvalidOperationException("A não conformidade exige uma justificativa.");

        Status = StatusCodigo.NaoConformidade;
        NaoConformidadeJustificativa = justificativa.Trim();
        NaoConformidadeEm = DateTime.Now;
    }

    /// <summary>
    /// Reabre uma não conformidade (quando aparece solução): a guia volta a ser pendência e pode ser
    /// baixada. Limpa os dados da não conformidade — a trilha de auditoria guarda o histórico.
    /// </summary>
    public void ReabrirNaoConformidade()
    {
        if (Status != StatusCodigo.NaoConformidade) return;
        Status = StatusCodigo.Aberto;
        NaoConformidadeJustificativa = null;
        NaoConformidadeEm = null;
    }

    /// <summary>
    /// Estorna a baixa (reabre a pendência) — usado quando a baixa foi feita por engano.
    /// Limpa os dados de baixa e registra a nota de estorno para auditoria.
    /// </summary>
    public void EstornarBaixa(string? motivo, string? usuario)
    {
        if (!Baixado) return;

        var guiaAnterior = NumeroGuiaReal;
        var loteAnterior = LoteTissId;
        DataBaixa = null;
        NumeroGuiaReal = null;
        UsuarioBaixa = null;
        Status = StatusCodigo.Aberto;

        // O vínculo com o lote TISS sai JUNTO da baixa. Sem isto, a guia estornada e
        // baixada de novo com o número certo ficava presa para sempre fora das candidatas
        // (a guarda de "guia exportada não entra em outro lote" virava a que impedia o
        // faturamento), e o número corrigido nunca chegava à operadora. O lote antigo é
        // história: fica registrado na observação, não no vínculo.
        LoteTissId = null;

        // A glosa também sai (retestes de 11/12/2026): ela é a recusa da operadora àquela guia,
        // com aquele número. Deixada no código, ela ficava numa "guia sem número" que travava o
        // recurso e reaparecia presa ao número NOVO na baixa seguinte, como se a operadora
        // tivesse glosado a guia corrigida. Como o lote, ela vira história na observação.
        var glosaTxt = Glosa == StatusGlosa.SemGlosa ? ""
            : $"; glosa anterior: {RotuloGlosa(Glosa)} em {DataGlosa:dd/MM/yyyy}"
              + (string.IsNullOrWhiteSpace(MotivoGlosaCodigo) ? "" : $", código {MotivoGlosaCodigo}")
              + (string.IsNullOrWhiteSpace(MotivoGlosa) ? "" : $", {MotivoGlosa}");
        EncerrarGlosa();

        var quem = string.IsNullOrWhiteSpace(usuario) ? "?" : usuario;
        var quando = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
        var motivoTxt = string.IsNullOrWhiteSpace(motivo) ? "" : $" — {motivo}";
        var loteTxt = loteAnterior is null ? "" : $"; lote anterior: {loteAnterior}";
        ObservacaoBaixa = $"[Estornado em {quando} por {quem}{motivoTxt}] (guia anterior: {guiaAnterior}{loteTxt}{glosaTxt})";
    }

    /// <summary>
    /// D44 (homologação 11/12/2026): a guia que voltou a pendente por ESTORNO, lida da nota que
    /// <see cref="EstornarBaixa"/> grava ("[Estornado em 11/12/2026 05:09 por …] (guia anterior: 777000111…").
    /// Null quando a guia está baixada ou nunca foi estornada. Sem isto, a guia estornada era uma
    /// linha idêntica às outras sete do mesmo paciente e dia, e a baixa refeita ia para a guia errada.
    /// </summary>
    public (DateOnly Em, string? GuiaAnterior)? EstornoDaBaixa
    {
        get
        {
            if (Baixado || ObservacaoBaixa is not { } obs) return null;
            var m = System.Text.RegularExpressions.Regex.Match(obs,
                @"^\[Estornado em (?<data>\d{2}/\d{2}/\d{4})[^\]]*\] \(guia anterior: (?<guia>[^;)]*)");
            if (!m.Success || !DateOnly.TryParseExact(m.Groups["data"].Value, "dd/MM/yyyy",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var em))
                return null;
            var guia = m.Groups["guia"].Value.Trim();
            return (em, guia.Length == 0 ? null : guia);
        }
    }

    private void EncerrarGlosa()
    {
        Glosa = StatusGlosa.SemGlosa;
        DataGlosa = null;
        MotivoGlosa = null;
        MotivoGlosaCodigo = null;
        DataLimiteRecurso = null;
        DataReapresentacao = null;
    }

    private static string RotuloGlosa(StatusGlosa g) => g switch
    {
        StatusGlosa.Glosada => "glosada",
        StatusGlosa.Reapresentada => "reapresentada",
        StatusGlosa.Recuperada => "recuperada",
        _ => "sem glosa"
    };

    /// <summary>Registra a glosa de uma guia já faturada (baixada).</summary>
    public void RegistrarGlosa(DateOnly data, string? motivo, string? motivoCodigo = null, int prazoRecursoDias = 30)
    {
        if (!Baixado)
            throw new InvalidOperationException("Só é possível glosar uma guia já faturada (com baixa).");
        Glosa = StatusGlosa.Glosada;
        DataGlosa = data;
        MotivoGlosa = motivo;
        MotivoGlosaCodigo = motivoCodigo;
        DataLimiteRecurso = data.AddDays(prazoRecursoDias);
        DataReapresentacao = null;
    }

    /// <summary>Dias restantes do prazo de recurso (negativo = prazo estourado). Nulo quando não há glosa em aberto
    /// ou quando a data da glosa é inválida (<see cref="DataGlosaInvalida"/>): contar dias dela dá número absurdo.</summary>
    public int? DiasParaFimRecurso(DateOnly referencia)
        => GlosaEmAberto && !DataGlosaInvalida && DataLimiteRecurso is { } limite ? limite.DayNumber - referencia.DayNumber : null;

    /// <summary>
    /// A data da glosa (ou o prazo dela) foi gravada com ano antes de 2000 — a glosa salva com a
    /// data vazia antes da trava do B10 (homologação 11/12/2026) ficou em 01/01/0001 e a tela
    /// mostrava "prazo vencido há 739930 dias". As telas dizem "data inválida — corrija" e não
    /// contam dias dela; registrar a glosa de novo (Faturados) grava a data certa.
    /// </summary>
    public bool DataGlosaInvalida => GlosaEmAberto
        && (DataGlosa is { } d && d.Year < Regras.DatasDigitadas.AnoMinimo
            || DataLimiteRecurso is { } l && l.Year < Regras.DatasDigitadas.AnoMinimo);

    /// <summary>Marca a guia glosada como reapresentada ao convênio.</summary>
    public void Reapresentar(DateOnly data)
    {
        if (Glosa != StatusGlosa.Glosada)
            throw new InvalidOperationException("Só é possível reapresentar uma guia glosada.");
        Glosa = StatusGlosa.Reapresentada;
        DataReapresentacao = data;
    }

    /// <summary>
    /// Desfaz a reapresentação marcada por engano (D23, homologação 11/12/2026): a guia volta a
    /// "Glosada", com o mesmo prazo de recurso. Só vale para a reapresentada — a recuperada é
    /// outro desfecho.
    /// </summary>
    public void DesfazerReapresentacao()
    {
        if (Glosa != StatusGlosa.Reapresentada)
            throw new InvalidOperationException("Só é possível desfazer a reapresentação de uma guia reapresentada.");
        Glosa = StatusGlosa.Glosada;
        DataReapresentacao = null;
    }

    /// <summary>Marca a glosa como recuperada (aceita após reapresentação).</summary>
    public void MarcarGlosaRecuperada()
    {
        if (Glosa is StatusGlosa.SemGlosa or StatusGlosa.Recuperada)
            return;
        Glosa = StatusGlosa.Recuperada;
    }
}
