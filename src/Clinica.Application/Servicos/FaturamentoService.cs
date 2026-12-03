using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>Registra a BAIXA de uma guia (faturamento efetivado). Não trata de recebimento/recebíveis.</summary>
public sealed class FaturamentoService
{
    private readonly IClinicaRepositorio _repo;

    public FaturamentoService(IClinicaRepositorio repo) => _repo = repo;

    /// <param name="guiaAns">
    /// A guia de consulta no padrão ANS conferida no formulário de baixa. OBRIGATÓRIA quando a
    /// guia a exige (<see cref="GuiaAnsNaBaixa.Exige(CodigoFaturamento)"/>: consulta da Saúde
    /// Petrobras) e ignorada nas demais. Fica por último, depois do <paramref name="ct"/>, para
    /// não mudar a chamada de nenhuma porta que já existia.
    /// </param>
    public async Task DarBaixaAsync(
        int codigoId, DateOnly dataBaixa, string? numeroGuia, string? usuario, string? observacao,
        CancellationToken ct = default, DadosGuiaConsultaAns? guiaAns = null)
    {
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct)
            ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");

        // A crítica de formato mora AQUI, e não em cada tela, porque a baixa tem quatro
        // portas e três caminhos até este método: a tela de baixa (uma guia), a baixa em lote
        // do painel e a rodada de pendências — esta com duas telas, o formulário do painel e
        // a janela bloqueante da abertura do app. O Gerente dá baixa por essas mesmas telas.
        // Validar na tela cobriria uma; validar no caminho único cobre as quatro.
        // O número é NORMALIZADO antes da crítica e gravado normalizado: a senha da Amil com
        // "C0" no lugar de "CO" é corrigida aqui (dez/2026), para as quatro portas ao mesmo tempo,
        // e a correção fica na trilha da baixa.
        var formato = FormatoDaGuia(codigo);
        var normalizado = RegraNumeroGuia.Normalizar(numeroGuia, formato);
        if (RegraNumeroGuia.Criticar(normalizado.Valor, formato, codigo.Tipo) is { } critica)
            throw new InvalidOperationException(critica);
        numeroGuia = normalizado.Valor;

        // ===== A MESMA SENHA NAS DUAS SESSÕES DO DIA É RECUSADA (dez/2026) =====
        // A conferência das GRDs achou a senha colada no atendimento errado quando o paciente tinha
        // duas sessões no mesmo dia: a operadora paga uma e glosa a outra. Outra guia do MESMO
        // atendimento pode repetir o número (a eletro e a acupuntura da mesma sessão); outra SESSÃO
        // do mesmo paciente no mesmo dia, não. Em outro dia é só aviso (AvisoDeNumeroRepetidoAsync).
        if (numeroGuia is not null && codigo.Atendimento is { } sessao)
        {
            var outraSessao = (await _repo.UsosDoNumeroDaGuiaAsync([numeroGuia], [codigo.Id], ct))
                .FirstOrDefault(u => u.PacienteId == sessao.PacienteId && u.DataAtendimento == sessao.Data
                                     && u.AtendimentoId != sessao.Id);
            if (outraSessao is not null)
                throw new InvalidOperationException(
                    $"O número {numeroGuia} já está na outra sessão de {outraSessao.Paciente} em {outraSessao.DataAtendimento:dd/MM/yyyy} "
                    + $"({RotulosEnum.De(outraSessao.Tipo)}). Cada sessão tem a sua senha: confira no portal qual é a desta guia.");
        }

        // A guia ANS (nov/2026) segue a mesma lógica: a exigência mora no caminho ÚNICO. A tela de
        // baixa traz a guia conferida; o lote e a rodada não têm formulário por guia, e a recusa
        // daqui é a rede para o que escapar das conferências deles (que avisam ANTES de gravar).
        var exigeGuiaAns = GuiaAnsNaBaixa.Exige(codigo);
        if (exigeGuiaAns)
        {
            if (guiaAns is null)
                throw new InvalidOperationException(GuiaAnsNaBaixa.RecusaSemGuia);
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
                      (exigeGuiaAns ? ", guia ANS de consulta conferida" : "") +
                      (normalizado.Aviso is { } corrigida ? $". {corrigida}" : ""),
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// O aviso de NÚMERO REPETIDO antes da baixa (nulo = número novo), dez/2026. Não recusa: há
    /// senha que cobre mais de uma sessão, e quem sabe é a pessoa com o portal aberto. Mas a
    /// conferência das GRDs achou a mesma senha da Amil em dois atendimentos de um paciente com
    /// quatro semanas de distância — uma das duas guias foi cobrada com a senha da outra.
    ///
    /// Compara o número NORMALIZADO com o formato desta guia: o "C0…" digitado acha o "CO…" gravado.
    /// </summary>
    public async Task<string?> AvisoDeNumeroRepetidoAsync(int codigoId, string? numeroGuia, CancellationToken ct = default)
    {
        var codigo = await _repo.ObterCodigoAsync(codigoId, ct);
        if (codigo is null) return null;
        var numero = RegraNumeroGuia.Normalizar(numeroGuia, FormatoDaGuia(codigo)).Valor;
        if (numero is null) return null;
        var usos = await _repo.UsosDoNumeroDaGuiaAsync([numero], [codigoId], ct);
        return FraseDoNumeroRepetido(numero, usos);
    }

    /// <summary>As guias já baixadas com estes números (fora as <paramref name="ignorar"/>), numa consulta só.</summary>
    public Task<IReadOnlyList<UsoDoNumeroDaGuia>> UsosDoNumeroDaGuiaAsync(
        IReadOnlyCollection<string> numeros, IReadOnlyCollection<int> ignorar, CancellationToken ct = default)
        => _repo.UsosDoNumeroDaGuiaAsync(numeros, ignorar, ct);

    /// <summary>A frase do número já usado (nula = nenhum uso). Uma só, para a baixa e para o lote.</summary>
    public static string? FraseDoNumeroRepetido(string numero, IReadOnlyList<UsoDoNumeroDaGuia> usos)
    {
        if (usos.Count == 0) return null;
        var onde = string.Join("; ", usos.Take(3).Select(u =>
            $"{u.Paciente}, {RotulosEnum.De(u.Tipo)} de {u.DataAtendimento:dd/MM/yyyy}"));
        var mais = usos.Count > 3 ? $" e mais {usos.Count - 3}" : "";
        return $"O número {numero} já foi usado na baixa de outra guia ({onde}{mais}). "
               + "Confira no portal se esta guia tem senha própria antes de confirmar.";
    }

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
