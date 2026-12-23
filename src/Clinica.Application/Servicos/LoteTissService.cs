using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>
/// Controle de lotes TISS: cria o lote a partir das guias baixadas ainda sem lote,
/// acompanha o envio (protocolo da operadora) e registra o retorno (demonstrativo
/// de análise), aplicando as glosas guia a guia. Fecha o ciclo que antes terminava
/// na exportação do XML.
/// </summary>
public sealed class LoteTissService
{
    /// <summary>
    /// A coluna "Glosadas" da lista de lotes. Lote ainda só GERADO não foi à operadora, então
    /// não tem glosa DELE: uma guia glosada à mão antes (em Faturados) não conta ali, senão quem
    /// lê pensa que a operadora já glosou o lote (homologação 11/12/2026, D39).
    /// </summary>
    public static int GlosadasParaMostrar(LoteTiss lote)
        => lote.Status == StatusLoteTiss.Gerado ? 0 : lote.Codigos.Count(c => c.Glosa != Domain.StatusGlosa.SemGlosa);

    private readonly IClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;

    public LoteTissService(IClinicaRepositorio repo, ParametrosService parametros)
    {
        _repo = repo;
        _parametros = parametros;
    }

    /// <summary>Guias baixadas do período que ainda não entraram em nenhum lote (candidatas ao próximo).</summary>
    public Task<IReadOnlyList<CodigoFaturamento>> CandidatasAsync(DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => _repo.CodigosBaixadosSemLoteAsync(inicio, fim, ct);

    /// <summary>
    /// O código de convênio (catálogo) de uma guia candidata — o do PACIENTE, com a
    /// família como caminho de baixo para cadastros anteriores ao catálogo dinâmico.
    /// É a MESMA resolução de <c>CatalogoConvenios.Nome(codigo, familia)</c>, e mora
    /// aqui porque agrupar por outro critério na tela criaria dois lotes "da mesma"
    /// operadora ou fundiria duas que só compartilham a regra.
    /// </summary>
    public static string ConvenioDaGuia(CodigoFaturamento c)
        => c.Atendimento?.Paciente is { } p
            ? p.ConvenioCodigo ?? p.Convenio.ToString()
            // Guia sem paciente carregado não tem operadora conhecida — ela não entra em
            // lote POR operadora (e a consulta de candidatas sempre carrega o paciente).
            : string.Empty;

    /// <summary>
    /// Cria o lote com as guias baixadas do período que ainda não foram exportadas,
    /// consumindo o próximo número da sequência TISS. Nulo se não houver guia nova.
    ///
    /// O lote é POR OPERADORA (<paramref name="convenioCodigo"/>): o XML tem UM destino,
    /// e um lote "do período" com todas as operadoras dentro mandava as guias das demais
    /// para o registro ANS errado — e, pior, a guarda de duplicidade passava a escondê-las
    /// de todo lote futuro. Nulo mantém o comportamento antigo (todas), para a clínica de
    /// operadora única e para os testes do fluxo legado.
    /// </summary>
    public async Task<LoteTiss?> CriarAsync(DateOnly inicio, DateOnly fim, string? registroAnsOperadora,
        string? operador = null, string? convenioCodigo = null, CancellationToken ct = default,
        IReadOnlyCollection<int>? somenteCodigos = null)
    {
        var codigos = await _repo.CodigosBaixadosSemLoteAsync(inicio, fim, ct);
        if (convenioCodigo is not null)
            codigos = codigos.Where(c => ConvenioDaGuia(c) == convenioCodigo).ToList();
        // D56: o lote de UM modelo de guia (consulta ou SP/SADT) da operadora — a tela separa.
        if (somenteCodigos is not null)
            codigos = codigos.Where(c => somenteCodigos.Contains(c.Id)).ToList();
        if (codigos.Count == 0)
            return null;

        var numero = await _parametros.ObterProximoNumeroLoteTissAsync(ct);
        var lote = new LoteTiss
        {
            Numero = numero,
            DataGeracao = DateOnly.FromDateTime(DateTime.Today),
            RegistroAnsOperadora = registroAnsOperadora,
            ConvenioCodigo = convenioCodigo
        };
        foreach (var c in codigos)
            lote.Codigos.Add(c);

        await _repo.AdicionarLoteAsync(lote, ct);
        await Auditar(operador, "LoteCriado",
            $"Lote nº {numero} com {Plural.Contar(codigos.Count, "guia", "guias")}, período {inicio:dd/MM} a {fim:dd/MM/yyyy}"
            + (convenioCodigo is null ? "" : $", convênio {CatalogoConvenios.Nome(convenioCodigo)}"), ct);
        await _repo.SalvarAsync(ct);
        await _parametros.ConfirmarNumeroLoteTissAsync(numero, ct);
        return lote;
    }

    /// <summary>Todos os lotes, do mais recente ao mais antigo, com as guias carregadas.</summary>
    public Task<IReadOnlyList<LoteTiss>> ListarAsync(CancellationToken ct = default)
        => _repo.LotesTissAsync(ct);

    /// <summary>Lote com guias, atendimentos e pacientes carregados (para retorno e regeração do XML).</summary>
    public async Task<LoteTiss> ObterAsync(int loteId, CancellationToken ct = default)
        => await _repo.ObterLoteTissAsync(loteId, ct)
           ?? throw new InvalidOperationException($"Lote {loteId} não encontrado.");

    /// <summary>Marca o lote como entregue à operadora, guardando o protocolo devolvido.</summary>
    public async Task MarcarEnviadoAsync(int loteId, DateOnly data, string? protocolo,
        string? operador = null, CancellationToken ct = default)
    {
        var lote = await ObterAsync(loteId, ct);
        // A6 (homologação 11/12/2026): a data vazia gravava 01/01/0001 e 2099 passava. O envio
        // acontece entre a geração do lote e hoje.
        Domain.Regras.DatasDigitadas.Exigir(data, "a data do envio", DateOnly.FromDateTime(DateTime.Today),
            naoAntesDe: lote.DataGeracao, nomeDoLimite: "a geração do lote");
        // A1: o estorno de baixa tira a guia do lote; lote sem guia não tem o que enviar.
        if (lote.Codigos.Count == 0)
            throw new InvalidOperationException(
                $"O lote nº {lote.Numero} está vazio (as guias saíram dele por estorno da baixa). Não há o que enviar.");
        // D74: o protocolo fora do formato que o recurso de glosa exige é recusado aqui, com a frase do recurso.
        protocolo = string.IsNullOrWhiteSpace(protocolo) ? null : protocolo.Trim();
        if (TissExportService.RecusaDoProtocolo(lote.Numero, protocolo) is { } recusa)
            throw new InvalidOperationException(recusa);
        lote.MarcarEnviado(data, protocolo);
        await Auditar(operador, "LoteEnviado",
            $"Lote nº {lote.Numero} enviado em {data:dd/MM/yyyy}" +
            (string.IsNullOrWhiteSpace(protocolo) ? "" : $", protocolo {protocolo}"), ct, lote.Id);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// D74: corrige o protocolo de um lote já enviado (Enviado ou Processado), com auditoria. É a saída do lote que
    /// entrou com o protocolo errado: sem isso, o recurso de glosa dele nunca saía pelo sistema.
    /// </summary>
    public async Task CorrigirProtocoloAsync(int loteId, string? protocolo, string? operador = null, CancellationToken ct = default)
    {
        var lote = await ObterAsync(loteId, ct);
        protocolo = protocolo?.Trim();
        if (string.IsNullOrEmpty(protocolo))
            throw new InvalidOperationException("Informe o protocolo que a operadora deu ao receber o lote.");
        if (TissExportService.RecusaDoProtocolo(lote.Numero, protocolo) is { } recusa)
            throw new InvalidOperationException(recusa);
        var antes = lote.ProtocoloOperadora;
        if (antes == protocolo) return;
        lote.CorrigirProtocolo(protocolo);
        await Auditar(operador, "LoteProtocoloCorrigido",
            $"Lote nº {lote.Numero}: protocolo {(string.IsNullOrWhiteSpace(antes) ? "vazio" : $"\"{antes}\"")} corrigido para \"{protocolo}\"", ct, lote.Id);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>
    /// Registra o demonstrativo de análise do lote: guias marcadas como glosadas recebem a
    /// glosa (com motivo da tabela ANS e prazo de recurso); as demais são consideradas aceitas.
    ///
    /// D210 (homologação do PR 112, 21/12/2026): a guia que já tem glosa em aberto (o formulário a traz
    /// pré-marcada) MANTÉM a data, o prazo de recurso e a situação de antes (a reapresentada continua
    /// reapresentada). Registrar o retorno de novo recomeçava o prazo, e quem controla o recurso pelo
    /// sistema achava que tinha mais dias do que a operadora dá. Só o motivo é corrigido, quando a pessoa
    /// o trocou; a glosa NOVA de uma guia que já tinha glosa vai pelo Registrar glosa (GlosaForm), que pede a
    /// troca e então recomeça o prazo (D75).
    /// A glosa com data inválida (<see cref="CodigoFaturamento.DataGlosaInvalida"/>) é registrada de
    /// novo, que é como ela se corrige. E o retorno refeito com uma data MAIS ANTIGA que a da glosa (a
    /// primeira vez foi com a data de hoje, que o formulário traz) antecipa a data e o prazo: a glosa fica
    /// sempre com a data mais antiga, que é a do demonstrativo.
    /// </summary>
    public async Task RegistrarRetornoAsync(int loteId, DateOnly dataRetorno,
        IReadOnlyList<RetornoGuiaDecisao> decisoes, string? observacao,
        string? operador = null, CancellationToken ct = default)
    {
        var lote = await ObterAsync(loteId, ct);
        // A6: o retorno chega depois do envio e nunca no futuro.
        Domain.Regras.DatasDigitadas.Exigir(dataRetorno, "a data do retorno", DateOnly.FromDateTime(DateTime.Today),
            naoAntesDe: lote.DataEnvio ?? lote.DataGeracao, nomeDoLimite: lote.DataEnvio is null ? "a geração do lote" : "o envio");
        // A5: guia marcada como glosada sem motivo não diz nada a quem vai recorrer (o mesmo
        // critério do Registrar glosa avulso: código ANS, e o complemento quando é 9999).
        foreach (var d in decisoes.Where(d => d.Glosada))
        {
            if (string.IsNullOrWhiteSpace(d.MotivoCodigo) && string.IsNullOrWhiteSpace(d.MotivoTexto))
                throw new InvalidOperationException("Informe o motivo da glosa de cada guia marcada como glosada.");
            if (d.MotivoCodigo?.Trim() == MotivosGlosa.CodigoOutros && string.IsNullOrWhiteSpace(d.MotivoTexto))
                throw new InvalidOperationException(
                    "Com o motivo 9999 (Outro motivo), descreva no complemento o que a operadora informou.");
        }
        var prazo = await _parametros.ObterPrazoRecursoGlosaAsync(ct);

        var glosadas = 0;
        var mantidas = new List<string>();
        foreach (var d in decisoes.Where(d => d.Glosada))
        {
            var codigo = lote.Codigos.FirstOrDefault(c => c.Id == d.CodigoId)
                ?? throw new InvalidOperationException($"A guia {d.CodigoId} não pertence ao lote {lote.Numero}.");
            glosadas++;
            if (codigo.GlosaEmAberto && !codigo.DataGlosaInvalida)
            {
                var motivoCodigo = Limpo(d.MotivoCodigo);
                var motivoTexto = Limpo(d.MotivoTexto);
                var trocouMotivo = motivoCodigo != Limpo(codigo.MotivoGlosaCodigo) || motivoTexto != Limpo(codigo.MotivoGlosa);
                if (trocouMotivo)
                {
                    codigo.MotivoGlosaCodigo = motivoCodigo;
                    codigo.MotivoGlosa = motivoTexto;
                }
                // O retorno refeito com a data certa do demonstrativo (o formulário abre com a data de hoje)
                // ANTECIPA a glosa: o prazo corre do demonstrativo, e a data mais antiga é a que a operadora deu.
                // O prazo anda o mesmo tanto, sem recalcular pelo parâmetro de hoje.
                var dataAntes = codigo.DataGlosa;
                if (dataAntes is { } atual && dataRetorno < atual)
                {
                    codigo.DataLimiteRecurso = codigo.DataLimiteRecurso?.AddDays(dataRetorno.DayNumber - atual.DayNumber)
                                               ?? dataRetorno.AddDays(prazo);
                    codigo.DataGlosa = dataRetorno;
                }
                var antecipou = codigo.DataGlosa != dataAntes;
                mantidas.Add($"guia {(string.IsNullOrWhiteSpace(codigo.NumeroGuiaReal) ? codigo.Id.ToString() : codigo.NumeroGuiaReal)} " +
                             (antecipou ? $"(glosa de {dataAntes:dd/MM/yyyy} antecipada para {codigo.DataGlosa:dd/MM/yyyy}"
                                        : $"(glosa de {codigo.DataGlosa:dd/MM/yyyy}") +
                             (trocouMotivo ? $", motivo corrigido para {motivoCodigo ?? motivoTexto}" : "") + ")");
                continue;
            }
            codigo.RegistrarGlosa(dataRetorno, d.MotivoTexto, d.MotivoCodigo, prazo);
        }

        lote.RegistrarRetorno(dataRetorno, observacao);
        await Auditar(operador, "LoteRetorno",
            $"Retorno do lote nº {lote.Numero} em {dataRetorno:dd/MM/yyyy}: {Plural.Contar(glosadas, "glosada", "glosadas")} de {lote.Codigos.Count}" +
            (mantidas.Count switch
            {
                0 => "",
                1 => $"; já estava em aberto e manteve a data e o prazo: {mantidas[0]}",
                _ => $"; já estavam em aberto e mantiveram a data e o prazo: {string.Join(", ", mantidas)}"
            }), ct, lote.Id);
        await _repo.SalvarAsync(ct);
    }

    private static string? Limpo(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private Task Auditar(string? operador, string acao, string detalhe, CancellationToken ct, int? loteId = null)
        => _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = acao,
            Detalhe = detalhe,
            LoteTissId = loteId
        }, ct);
}
