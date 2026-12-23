using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>Registra a BAIXA de uma guia (faturamento efetivado). Não trata de recebimento/recebíveis.</summary>
public sealed class FaturamentoService
{
    private readonly IClinicaRepositorio _repo;

    public FaturamentoService(IClinicaRepositorio repo) => _repo = repo;

    /// <summary>A recusa da baixa com data futura — a tela de baixa a mostra antes de pedir a confirmação.</summary>
    public const string RecusaBaixaFutura =
        "A data da baixa não pode ser futura: a baixa registra a guia que já foi gerada no sistema do convênio.";

    /// <summary>A recusa da segunda baixa da mesma guia (Homologação B6): diz quem baixou, quando e com que número.</summary>
    public static string RecusaJaBaixada(CodigoFaturamento codigo)
        => $"Esta guia já foi baixada em {codigo.DataBaixa:dd/MM/yyyy}" +
           (string.IsNullOrWhiteSpace(codigo.UsuarioBaixa) ? "" : $" por {codigo.UsuarioBaixa}") +
           (string.IsNullOrWhiteSpace(codigo.NumeroGuiaReal) ? "" : $" com o nº {codigo.NumeroGuiaReal}") +
           ". Atualize a tela. Para trocar o número, estorne a baixa em Faturados e dê a baixa de novo.";

    /// <summary>
    /// G6-A1 (decisão do dono, 12/12/2026): o paciente veio da importação sem sexo e ninguém o
    /// escolheu ainda. A guia de CONVÊNIO dele espera — nenhum dado inventado vai para a operadora
    /// (a regra da Petrobras, por exemplo, escolhe a especialidade pelo sexo). Particular não chega
    /// aqui (código não aplicável) e agenda e atendimento não passam por este serviço.
    /// </summary>
    public static bool SexoTravaAGuia(CodigoFaturamento codigo) => codigo.Atendimento?.Paciente?.SexoAConferir == true;

    /// <summary>A frase da trava (G6-A1): o que falta, quem resolve e onde.</summary>
    public static string RecusaSexoAConferir(string? paciente)
        => $"Falta o sexo de {(string.IsNullOrWhiteSpace(paciente) ? "o paciente" : paciente.Trim())} no cadastro: a ficha veio da importação "
           + "\"a conferir\". A recepção escolhe o sexo na ficha do paciente (Editar cadastro), e a guia fica liberada na hora.";

    /// <summary>
    /// Verdadeiro quando a data da baixa passa de hoje, pelo relógio da máquina. Máquina em UTC fica
    /// À FRENTE do horário de Brasília, então também não recusa o dia certo.
    /// </summary>
    public static bool BaixaNoFuturo(DateOnly dataBaixa) => dataBaixa > DateOnly.FromDateTime(DateTime.Today);

    /// <summary>
    /// D28: o 2º código (eletro) só existe a partir da data prevista — atendimento + 24 h. A baixa
    /// com data anterior é a linha errada: tira a guia de Pendências e ninguém pede o código no dia.
    /// </summary>
    public static string RecusaSegundoCodigoAntesDaLiberacao(DateOnly liberadoEm)
        => $"O 2º código só é liberado a partir de {liberadoEm.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}.";

    /// <summary>O 2º código ainda não liberado na data dada (D28).</summary>
    public static bool SegundoCodigoAindaNaoLiberado(CodigoFaturamento codigo, DateOnly data)
        => codigo.Ordem == OrdemCodigo.Segundo && data < codigo.DataPrevistaFaturamento;

    /// <summary>
    /// D28 e D29: a conferência da data da baixa, a mesma no formulário (ANTES da pergunta de
    /// confirmação) e no caminho único: futura, antes do atendimento, ou 2º código antes da
    /// liberação. Nula quando a data serve.
    /// </summary>
    public static string? ConferirDataDaBaixa(CodigoFaturamento codigo, DateOnly dataBaixa, DateOnly hoje)
    {
        if (dataBaixa > hoje) return RecusaBaixaFutura;
        if (DatasDigitadas.Conferir(dataBaixa, "a data da baixa", hoje,
                naoAntesDe: codigo.Atendimento?.Data, nomeDoLimite: "o atendimento") is { } erro)
            return erro;
        return SegundoCodigoAindaNaoLiberado(codigo, dataBaixa)
            ? RecusaSegundoCodigoAntesDaLiberacao(codigo.DataPrevistaFaturamento)
            : null;
    }

    /// <param name="guiaAns">
    /// A guia de consulta no padrão ANS conferida no formulário de baixa. OBRIGATÓRIA quando a
    /// guia a exige (<see cref="GuiaAnsNaBaixa.Exige(CodigoFaturamento)"/>: consulta da Saúde
    /// Petrobras) e ignorada nas demais. Fica por último, depois do <paramref name="ct"/>, para
    /// não mudar a chamada de nenhuma porta que já existia.
    /// </param>
    /// <returns>
    /// Aviso de número já usado em guia de OUTRO atendimento do mesmo convênio (A2, homologação
    /// 11/12/2026), ou nulo. É aviso e não recusa: a baixa é gravada — a operadora pode
    /// reaproveitar número, e quem decide é a faturista. O lote critica de novo antes de gerar.
    /// </returns>
    public async Task<string?> DarBaixaAsync(
        int codigoId, DateOnly dataBaixa, string? numeroGuia, string? usuario, string? observacao,
        CancellationToken ct = default, DadosGuiaConsultaAns? guiaAns = null)
    {
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct)
            ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");

        // A baixa registra a guia que JÁ foi gerada no sistema do convênio: data no futuro é
        // digitação errada (dez/2026, homologação — 01/05/2027 passava direto para o "Confirmar").
        // Mora no caminho único pelo mesmo motivo da crítica do número logo abaixo: as quatro
        // portas de baixa chegam aqui.
        if (BaixaNoFuturo(dataBaixa))
            throw new InvalidOperationException(RecusaBaixaFutura);

        // Homologação 11/12/2026 (B2): data apagada (01/01/0001), ano errado (2001 em vez de
        // 2026) ou antes do atendimento eram gravados — a guia sumia de Faturados e o tempo
        // médio de baixa ficava negativo no relatório da direção. Mesmo caminho único.
        DatasDigitadas.Exigir(dataBaixa, "a data da baixa", DateOnly.FromDateTime(DateTime.Today),
            naoAntesDe: codigo.Atendimento?.Data, nomeDoLimite: "o atendimento");

        // D28: a linha "A faturar em <amanhã>" de Consultar guias também chega aqui.
        if (SegundoCodigoAindaNaoLiberado(codigo, dataBaixa))
            throw new InvalidOperationException(RecusaSegundoCodigoAntesDaLiberacao(codigo.DataPrevistaFaturamento));

        // Homologação 11/12/2026 (B6): a mesma pendência aberta em duas abas (ou por duas
        // faturistas) gravava duas baixas, e o número da primeira sumia — inclusive o da capa já
        // impressa. Trocar o número de uma guia baixada é o caminho do ESTORNO, que pede motivo.
        if (codigo.Baixado)
            throw new InvalidOperationException(RecusaJaBaixada(codigo));

        // G6-A1: mesmo caminho único — as quatro portas de baixa (e o envio, que confere antes) param aqui.
        if (SexoTravaAGuia(codigo))
            throw new InvalidOperationException(RecusaSexoAConferir(codigo.Atendimento?.Paciente?.Nome));

        numeroGuia = RegraNumeroGuia.Normalizar(numeroGuia, FormatoDaGuia(codigo));

        // A crítica de formato mora AQUI, e não em cada tela, porque a baixa tem quatro
        // portas e três caminhos até este método: a tela de baixa (uma guia), a baixa em lote
        // do painel e a rodada de pendências — esta com duas telas, o formulário do painel e
        // a janela bloqueante da abertura do app. O Gerente dá baixa por essas mesmas telas.
        // Validar na tela cobriria uma; validar no caminho único cobre as quatro.
        if (RegraNumeroGuia.Criticar(numeroGuia, FormatoDaGuia(codigo)) is { } critica)
            throw new InvalidOperationException(critica);

        // A guia ANS (nov/2026) segue a mesma lógica: a exigência mora no caminho ÚNICO. A tela de
        // baixa traz a guia conferida; o lote e a rodada não têm formulário por guia, e a recusa
        // daqui é a rede para o que escapar das conferências deles (que avisam ANTES de gravar).
        var exigeGuiaAns = GuiaAnsNaBaixa.Exige(codigo);
        if (exigeGuiaAns)
        {
            if (guiaAns is null)
                throw new InvalidOperationException(GuiaAnsNaBaixa.RecusaSemGuia);
            // As regras da OPERADORA (token, carteira) valem pelo catálogo, não pelo que veio do formulário.
            guiaAns = GuiaAnsNaBaixa.ComRegrasDa(guiaAns, GuiaAnsNaBaixa.OperadoraDa(codigo));
            guiaAns = guiaAns with { Tipo = codigo.Tipo };
            var erros = GuiaAnsNaBaixa.Validar(guiaAns);
            if (erros.Count > 0)
                throw new InvalidOperationException("A guia ANS não pode ser gravada: " + string.Join(" ", erros.Values));
            GuiaAnsNaBaixa.Aplicar(codigo, guiaAns, usuario, DateTime.Now);
            await AuditarDivergenciaDaAutorizacaoAsync(codigo, guiaAns, usuario, ct);
        }

        codigo.DarBaixa(dataBaixa, numeroGuia, usuario, observacao);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(usuario) ? "?" : usuario,
            Acao = "BaixaGuia",
            Detalhe = $"Baixa em {dataBaixa:dd/MM/yyyy}" +
                      (string.IsNullOrWhiteSpace(numeroGuia) ? "" : $", guia {numeroGuia}") +
                      (exigeGuiaAns ? ", guia ANS de consulta conferida" : ""),
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);
        await _repo.SalvarAsync(ct);
        return await AvisoDeNumeroRepetidoAsync(codigo, numeroGuia, ct);
    }

    /// <summary>
    /// A2 (homologação 11/12/2026): três guias de atendimentos diferentes gravadas com o MESMO
    /// número, sem palavra, e o lote saiu com o numeroGuiaPrestador repetido. No TISS cada número
    /// identifica uma guia só. Duas guias do MESMO atendimento podem dividir o número (1º e 2º
    /// código na mesma guia), e convênio diferente tem numeração própria: nenhum dos dois avisa.
    /// </summary>
    public async Task<string?> AvisoDeNumeroRepetidoAsync(CodigoFaturamento codigo, string? numeroGuia, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(numeroGuia)) return null;
        var convenio = ConvenioDa(codigo);
        var outras = (await _repo.CodigosComNumeroDeGuiaAsync(numeroGuia.Trim(), codigo.Id, ct))
            .Where(c => c.AtendimentoId != codigo.AtendimentoId && (convenio is null || ConvenioDa(c) == convenio))
            .ToList();
        if (outras.Count == 0) return null;
        var onde = string.Join("; ", outras.Select(c =>
            $"{c.Atendimento?.Paciente?.Nome ?? "outro paciente"}, atendimento de {c.Atendimento?.Data:dd/MM/yyyy}"));
        return $"Atenção: o nº de guia {numeroGuia.Trim()} já está em outra guia ({onde}). " +
               "No TISS cada número identifica uma guia só: confira o número; se estiver errado, estorne a baixa e corrija.";
    }

    private static string? ConvenioDa(CodigoFaturamento c)
        => c.Atendimento?.Paciente is { } p ? p.ConvenioCodigo ?? p.Convenio.ToString() : null;

    /// <summary>
    /// A senha e o token vieram da autorização pedida pelo sistema e da recepção. Mudá-los na baixa é
    /// EXCEÇÃO: fica na trilha quem mudou e o quê — nunca o token em si (dado de autenticação do
    /// beneficiário). Mesmo salvamento da baixa.
    /// </summary>
    private async Task AuditarDivergenciaDaAutorizacaoAsync(CodigoFaturamento codigo, DadosGuiaConsultaAns guia, string? operador, CancellationToken ct)
    {
        if (guia.AutorizacaoId is not { } id || await _repo.ObterAutorizacaoTissAsync(id, ct) is not { } a) return;
        if (AutorizacaoTissService.DivergenciaNaBaixa(a, guia) is not { } detalhe) return;
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador.Trim(),
            Acao = "GuiaAnsDiferenteDaAutorizacao",
            Detalhe = detalhe,
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);
    }

    /// <summary>
    /// CONFERE a guia ANS sem dar baixa (nov/2026): grava a guia de consulta conferida para que ela
    /// possa ser ENVIADA à operadora pelo web service antes da baixa. A baixa continua sendo outro
    /// ato, depois — e continua exigindo a guia conferida, que então já estará gravada.
    ///
    /// Só para guia que pede a guia ANS (<see cref="GuiaAnsNaBaixa.Exige(CodigoFaturamento)"/>) e
    /// que ainda NÃO tem baixa: a de guia baixada só muda por estorno e nova baixa. Conferir de
    /// novo substitui a conferência anterior. A trilha vai no mesmo salvamento.
    /// </summary>
    public async Task ConferirGuiaAnsAsync(int codigoId, DadosGuiaConsultaAns guia, string? operador, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(operador))
            throw new InvalidOperationException("A conferência da guia ANS leva quem conferiu: faça login antes.");
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct)
            ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");
        if (codigo.Baixado)
            throw new InvalidOperationException("Esta guia já tem baixa: a guia ANS dela não é conferida de novo. Para corrigir, estorne a baixa.");
        if (codigo.Status != StatusCodigo.Aberto)
            throw new InvalidOperationException("Só guia em aberto é conferida para envio.");
        if (!GuiaAnsNaBaixa.Exige(codigo))
            throw new InvalidOperationException("Esta guia não pede a conferência no padrão ANS.");
        if (SexoTravaAGuia(codigo))
            throw new InvalidOperationException(RecusaSexoAConferir(codigo.Atendimento?.Paciente?.Nome));
        guia = GuiaAnsNaBaixa.ComRegrasDa(guia, GuiaAnsNaBaixa.OperadoraDa(codigo));
        guia = guia with { Tipo = codigo.Tipo };
        var erros = GuiaAnsNaBaixa.Validar(guia);
        if (erros.Count > 0)
            throw new InvalidOperationException("A guia ANS não pode ser gravada: " + string.Join(" ", erros.Values));

        GuiaAnsNaBaixa.Aplicar(codigo, guia, operador, DateTime.Now);
        await AuditarDivergenciaDaAutorizacaoAsync(codigo, guia, operador, ct);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = operador.Trim(),
            Acao = "GuiaAnsConferida",
            Detalhe = "Guia ANS de consulta conferida, sem baixa",
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Anota (ou atualiza/limpa) por que a guia ainda não foi baixada — a explicação fica
    /// visível na pendência para consulta futura. Não dá baixa: só registra a situação.
    /// </summary>
    public async Task RegistrarObservacaoPendenciaAsync(
        int codigoId, string? observacao, string? usuario, CancellationToken ct = default)
    {
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct)
            ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");

        var limpando = string.IsNullOrWhiteSpace(observacao);
        // Limpar o que já está vazio não é ato: sem isso a trilha ganhava "Observação removida"
        // numa pendência que nunca teve observação (homologação dez/2026, D7).
        if (limpando && string.IsNullOrWhiteSpace(codigo.ObservacaoPendencia)) return;
        codigo.RegistrarObservacaoPendencia(observacao);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(usuario) ? "?" : usuario,
            Acao = limpando ? "ObservacaoPendenciaRemovida" : "ObservacaoPendencia",
            Detalhe = limpando ? "Observação da pendência removida" : observacao!.Trim(),
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// O que o estorno leva junto, dito ANTES da confirmação (A1 e A33, homologação 11/12/2026):
    /// a guia sai do lote TISS em que está (e o lote pode ficar vazio), e a receita dela no
    /// Caixa NÃO é cancelada sozinha. Antes o diálogo só dizia "a pendência voltará ao painel".
    /// </summary>
    public async Task<IReadOnlyList<string>> ConsequenciasDoEstornoAsync(int codigoId, CancellationToken ct = default)
    {
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct)
            ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");
        var avisos = new List<string>();
        if (codigo.LoteTissId is { } loteId && await _repo.ObterLoteTissAsync(loteId, ct) is { } lote)
        {
            var restam = lote.Codigos.Count(c => c.Id != codigo.Id);
            var situacao = lote.Status == StatusLoteTiss.Gerado ? "ainda não enviado" : "já enviado à operadora";
            avisos.Add($"A guia está no lote nº {lote.Numero} ({situacao}) e sai dele."
                + (restam == 0 ? " O lote fica vazio e não poderá ser marcado como enviado." : $" O lote fica com {Plural.Contar(restam, "guia", "guias")}."));
        }
        // Retestes de 11/12/2026: a glosa é da guia com ESTE número; o estorno a encerra (fica na
        // observação) para ela não voltar presa ao número da próxima baixa.
        if (codigo.GlosaEmAberto)
            avisos.Add($"A guia tem glosa em aberto ({(codigo.Glosa == StatusGlosa.Reapresentada ? "reapresentada" : "glosada")} em {codigo.DataGlosa:dd/MM/yyyy}"
                + (string.IsNullOrWhiteSpace(codigo.MotivoGlosaCodigo) ? "" : $", código {codigo.MotivoGlosaCodigo}")
                + "). O estorno encerra essa glosa e o recurso dela: ela fica só no histórico da guia e não passa para o número da próxima baixa.");
        if (await _repo.ExisteEntradaVivaAsync(codigo.Id, null, ct))
            avisos.Add("A receita desta guia continua no Caixa: se o dinheiro não entrou, cancele-a lá.");
        return avisos;
    }

    /// <summary>Estorna a baixa de uma guia (reabre a pendência), quando foi baixada por engano.</summary>
    public async Task EstornarBaixaAsync(int codigoId, string? motivo, string? usuario, CancellationToken ct = default)
    {
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct)
            ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");

        var guiaAnterior = codigo.NumeroGuiaReal;
        codigo.EstornarBaixa(motivo, usuario);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(usuario) ? "?" : usuario,
            Acao = "EstornoBaixa",
            Detalhe = (string.IsNullOrWhiteSpace(motivo) ? "Estorno" : motivo) +
                      (string.IsNullOrWhiteSpace(guiaAnterior) ? "" : $" (guia anterior: {guiaAnterior})"),
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Formato do número da guia que vale para ESTA guia — o do convênio do paciente.
    ///
    /// Sem paciente carregado devolve <see cref="FormatoNumeroGuia.SemValidacao"/>: não dá
    /// para afirmar o formato de um convênio que não se sabe qual é, e recusar a baixa por
    /// isso travaria o faturamento por causa de um dado que falta no NOSSO lado.
    /// </summary>
    private static FormatoNumeroGuia FormatoDaGuia(CodigoFaturamento codigo)
    {
        var paciente = codigo.Atendimento?.Paciente;
        if (paciente is null) return FormatoNumeroGuia.SemValidacao;

        // ConvenioCodigo nulo significa convênio embutido, e aí o código é o nome da
        // família — a mesma convenção que o catálogo usa em todo o resto do sistema.
        return CatalogoConvenios.FormatoDoNumeroDaGuia(
            paciente.ConvenioCodigo ?? paciente.Convenio.ToString());
    }
}
