using Clinica.Application.Abstracoes;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// Recibo e orçamento — os dois documentos da página 21 que faltavam depois da parcela 3.
///
/// Seguem as MESMAS regras dos documentos clínicos, porque o problema é o mesmo: papel
/// entregue existe no mundo. Não se apaga nem se reescreve — cancela-se com motivo e
/// emite-se outro; e os valores ficam gravados na emissão, para a segunda via não sair
/// diferente da primeira porque a tabela de preços mudou.
/// </summary>
public sealed class DocumentoFinanceiroService
{
    private readonly IClinicaRepositorio _repo;

    private const string AlfabetoCodigo = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Validade padrão de um orçamento, em dias.</summary>
    public const int ValidadePadraoOrcamentoDias = 30;

    public DocumentoFinanceiroService(IClinicaRepositorio repo) => _repo = repo;

    public Task<DocumentoFinanceiro?> ObterAsync(int documentoId, CancellationToken ct = default)
        => _repo.ObterDocumentoFinanceiroAsync(documentoId, ct);

    /// <summary>
    /// O recibo ou orçamento cujo rodapé traz este código de "Conferência" (B13, homologação
    /// 11/12/2026: a conferência só procurava documento clínico e dizia que um recibo
    /// verdadeiro "não saiu deste sistema").
    /// </summary>
    public Task<DocumentoFinanceiro?> PorCodigoAsync(string codigo, CancellationToken ct = default)
        => _repo.ObterDocumentoFinanceiroPorCodigoAsync((codigo ?? string.Empty).Trim().ToUpperInvariant(), ct);

    public Task<IReadOnlyList<DocumentoFinanceiro>> DoPeriodoAsync(
        DateOnly inicio, DateOnly fim, CancellationToken ct = default)
        => _repo.DocumentosFinanceirosAsync(inicio, fim, ct);

    /// <summary>Emite um recibo ou orçamento com as linhas informadas.</summary>
    public async Task<DocumentoFinanceiro> EmitirAsync(
        DocumentoFinanceiro dados, string? operador = null, CancellationToken ct = default)
    {
        var itens = dados.Itens
            .Where(i => !string.IsNullOrWhiteSpace(i.Descricao))
            .ToList();

        if (itens.Count == 0)
            throw new InvalidOperationException(
                dados.Tipo == TipoDocumentoFinanceiro.Recibo
                    ? "Um recibo sem nenhuma linha não comprova nada: diga do que ele é."
                    : "Um orçamento precisa de ao menos um item.");

        if (itens.Any(i => i.ValorUnitario < 0 || i.Quantidade <= 0))
            throw new InvalidOperationException(
                "Quantidade tem de ser maior que zero e valor não pode ser negativo.");

        var paciente = dados.PacienteId is { } pacienteId
            ? await _repo.ObterPacienteAsync(pacienteId, ct)
              ?? throw new InvalidOperationException("Paciente não encontrado.")
            : null;

        // Quem paga nem sempre é o paciente (pai, empresa, plano) — mas alguém tem de
        // ser: recibo sem destinatário não vale para quem precisa dele.
        var destinatario = string.IsNullOrWhiteSpace(dados.Destinatario)
            ? paciente?.Nome
            : dados.Destinatario.Trim();

        if (string.IsNullOrWhiteSpace(destinatario))
            throw new InvalidOperationException("Informe para quem o documento está sendo emitido.");

        var data = dados.Data == default ? DateOnly.FromDateTime(DateTime.Today) : dados.Data;

        // Tipado explicitamente: com `var`, o compilador não acha tipo comum entre
        // DateOnly e null (CS0173). Recibo não tem validade; orçamento sempre tem.
        DateOnly? validoAte = dados.Tipo == TipoDocumentoFinanceiro.Orcamento
            ? dados.ValidoAte ?? data.AddDays(ValidadePadraoOrcamentoDias)
            : null;

        if (validoAte is { } limite && limite < data)
            throw new InvalidOperationException("A validade do orçamento é anterior à emissão.");

        var documento = new DocumentoFinanceiro
        {
            Numero = await NumerarAsync(data.Year, dados.Tipo, ct),
            CodigoVerificacao = GerarCodigo(),
            Tipo = dados.Tipo,
            PacienteId = dados.PacienteId,
            Destinatario = destinatario!,
            DocumentoDestinatario = Limpar(dados.DocumentoDestinatario) ?? paciente?.Documento,
            Data = data,
            ValidoAte = validoAte,
            Titulo = Limpar(dados.Titulo),
            Corpo = Limpar(dados.Corpo),
            Observacoes = Limpar(dados.Observacoes),
            FormaPagamento = dados.FormaPagamento,
            LancamentoFinanceiroId = dados.LancamentoFinanceiroId,
            CriadoEm = DateTime.Now,
            CriadoPor = operador
        };

        var ordem = 1;
        foreach (var i in itens)
            documento.Itens.Add(new ItemDocumentoFinanceiro
            {
                Ordem = ordem++,
                Descricao = i.Descricao.Trim(),
                Quantidade = i.Quantidade,
                ValorUnitario = i.ValorUnitario
            });

        await _repo.AdicionarDocumentoFinanceiroAsync(documento, ct);
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "DocumentoFinanceiroEmitido",
            Detalhe = $"{documento.Numero} — {destinatario} — {documento.ValorTotal:C}",
            PacienteId = documento.PacienteId
        }, ct);

        await _repo.SalvarAsync(ct);
        return documento;
    }

    /// <summary>
    /// A receita é o pagamento do CONVÊNIO por uma guia (A39): não cabe recibo ao paciente.
    /// A tela usa a mesma pergunta para não oferecer o botão.
    /// </summary>
    public static bool ReceitaDeConvenio(LancamentoFinanceiro l)
        => l.Tipo == TipoLancamento.Entrada
           && (l.CodigoFaturamentoId is not null || l.FormaPagamento == FormaPagamento.Convenio);

    /// <summary>
    /// O recibo vigente que o <see cref="EmitirReciboDoLancamentoAsync"/> devolveria como 2ª via
    /// (D50, 11/12/2026): a tela consulta ANTES de perguntar "Para quem é o recibo?" — perguntar
    /// e depois ignorar o nome digitado era o defeito. Null quando ainda não há recibo.
    /// </summary>
    public async Task<DocumentoFinanceiro?> ReciboVigenteDoLancamentoAsync(int lancamentoId, CancellationToken ct = default)
    {
        var lancamento = await _repo.ObterLancamentoAsync(lancamentoId, ct);
        if (lancamento is null) return null;
        var vigentes = await _repo.RecibosVigentesDoLancamentoAsync(lancamentoId, ct);
        return vigentes.FirstOrDefault(d => d.PacienteId == lancamento.PacienteId) ?? vigentes.FirstOrDefault();
    }

    /// <summary>
    /// Recibo a partir de um lançamento já realizado no caixa. É o caminho normal: o
    /// dinheiro entrou, o papel comprova aquele dinheiro — e fica apontando para ele,
    /// para ninguém emitir dois recibos do mesmo pagamento sem perceber.
    /// </summary>
    public Task<DocumentoFinanceiro> EmitirReciboDoLancamentoAsync(
        int lancamentoId, string? destinatario = null, string? operador = null,
        CancellationToken ct = default)
        => _repo.ExecutarGestaoAtomicaAsync(async () =>
    {
        var lancamento = await _repo.ObterLancamentoAsync(lancamentoId, ct)
            ?? throw new InvalidOperationException("Lançamento não encontrado.");

        if (lancamento.Tipo != TipoLancamento.Entrada)
            throw new InvalidOperationException("Só se dá recibo de dinheiro que entrou.");

        if (lancamento.Status != StatusLancamento.Realizado)
            throw new InvalidOperationException("Recibo só pode ser emitido após o recebimento do pagamento.");

        // A39 (homologação 11/12/2026): a guia paga pelo convênio virava recibo "recebemos de
        // <paciente>" — o paciente não pagou nada. Quem pagou foi a operadora.
        if (ReceitaDeConvenio(lancamento))
            throw new InvalidOperationException(
                "Esta receita é o pagamento do convênio, não do paciente: não há recibo ao paciente por ela.");

        // A SEGUNDA VIA: o recibo vigente (no "de cada um" do casal, o de quem pagou).
        var vigentes = await _repo.RecibosVigentesDoLancamentoAsync(lancamentoId, ct);
        if ((vigentes.FirstOrDefault(d => d.PacienteId == lancamento.PacienteId) ?? vigentes.FirstOrDefault()) is { } existente)
            return existente;

        // O CASAL (dez/2026, §3.9): um recibo no nome de quem pagou, com uma linha por pessoa.
        var partes = await CasalSeparacao.PartesDoReciboAsync(_repo, lancamento, ct);
        return await EmitirAsync(new DocumentoFinanceiro
        {
            Tipo = TipoDocumentoFinanceiro.Recibo,
            PacienteId = lancamento.PacienteId,
            Destinatario = destinatario ?? string.Empty,
            Data = lancamento.DataPagamento ?? lancamento.Data,
            FormaPagamento = lancamento.FormaPagamento,
            LancamentoFinanceiroId = lancamento.Id,
            Corpo = DocumentosFinanceirosPdfService.CorpoDoRecibo,
            Observacoes = await ParteDaContaAsync(lancamento, ct),
            Itens = partes is { Count: > 0 }
                ? [.. partes.Select(p => new ItemDocumentoFinanceiro
                    { Descricao = Modelos.CasalNaAgenda.ItemDoRecibo(p.Nome), Quantidade = 1, ValorUnitario = p.Valor })]
                : [new ItemDocumentoFinanceiro { Descricao = lancamento.Descricao, Quantidade = 1, ValorUnitario = lancamento.Valor }]
        }, operador, ct);
    }, ct);

    /// <summary>
    /// Na conta paga em partes, o recibo diz também quanto ela valia e quanto falta (dez/2026): o papel de R$ 100,00 de uma
    /// conta de R$ 220,00 não pode parecer quitação. Nulo na conta paga de uma vez.
    /// </summary>
    private async Task<string?> ParteDaContaAsync(LancamentoFinanceiro lancamento, CancellationToken ct)
    {
        if (lancamento.GrupoObrigacao is not { } grupo || lancamento.ValorOriginalObrigacao is not { } original) return null;
        var outras = (await _repo.LancamentosDaObrigacaoAsync(grupo, ct)).Where(l => l.Id != lancamento.Id).ToList();
        return Modelos.DinheiroDaClinica.LinhaDoRecibo(original, lancamento.Valor,
            outras.Where(l => l.Status == StatusLancamento.Realizado).Sum(l => l.Valor),
            outras.Where(l => l.Status == StatusLancamento.Previsto).Sum(l => l.Valor));
    }

    /// <summary>
    /// "Recibo de cada um" (casal, dez/2026, §3.9 — decidido em 07/12, botão opcional): dois recibos ligados à MESMA
    /// entrada, cada um com a parte e o nome de uma pessoa. Recusa se já há o recibo único do casal (cancele-o antes:
    /// dois papéis do mesmo dinheiro sem um cancelado seriam três comprovantes). Já emitidos, devolve os mesmos.
    /// </summary>
    public Task<IReadOnlyList<DocumentoFinanceiro>> EmitirRecibosDeCadaUmAsync(
        int lancamentoId, string? operador = null, CancellationToken ct = default)
        => _repo.ExecutarGestaoAtomicaAsync(async () =>
    {
        var lancamento = await _repo.ObterLancamentoAsync(lancamentoId, ct)
            ?? throw new InvalidOperationException("Lançamento não encontrado.");
        if (lancamento.Tipo != TipoLancamento.Entrada || lancamento.Status != StatusLancamento.Realizado)
            throw new InvalidOperationException("Recibo só pode ser emitido após o recebimento do pagamento.");
        var partes = await CasalSeparacao.PartesDoReciboAsync(_repo, lancamento, ct);
        if (partes is not { Count: 2 })
            throw new InvalidOperationException(Modelos.CasalNaAgenda.RecusaReciboDeCadaUm);

        var vigentes = await _repo.RecibosVigentesDoLancamentoAsync(lancamentoId, ct);
        if (vigentes.Count >= 2) return vigentes;
        if (vigentes.FirstOrDefault(d => d.Itens.Count > 1) is { } unico)
            throw new InvalidOperationException(Modelos.CasalNaAgenda.RecusaReciboDeCadaUmComUnico(unico.Numero));

        var emitidos = new List<DocumentoFinanceiro>();
        foreach (var parte in partes)
            emitidos.Add(vigentes.FirstOrDefault(d => d.PacienteId == parte.PacienteId) ?? await EmitirAsync(new DocumentoFinanceiro
            {
                Tipo = TipoDocumentoFinanceiro.Recibo,
                PacienteId = parte.PacienteId,
                Destinatario = parte.Nome,
                Data = lancamento.DataPagamento ?? lancamento.Data,
                FormaPagamento = lancamento.FormaPagamento,
                LancamentoFinanceiroId = lancamento.Id,
                Corpo = DocumentosFinanceirosPdfService.CorpoDoRecibo,
                Itens = [new ItemDocumentoFinanceiro { Descricao = Modelos.CasalNaAgenda.ItemDoRecibo(parte.Nome), Quantidade = 1, ValorUnitario = parte.Valor }]
            }, operador, ct));
        return (IReadOnlyList<DocumentoFinanceiro>)emitidos;
    }, ct);

    /// <summary>
    /// Quais destes lançamentos são a entrada de um casal, com os nomes curtos ("Luana e Diego") — a tela oferece o
    /// "Recibo de cada um" só a eles e escreve a linha como "Consulta de casal · Luana e Diego".
    /// </summary>
    public async Task<IReadOnlyDictionary<int, string>> EntradasDeCasalAsync(IEnumerable<LancamentoFinanceiro> lancamentos, CancellationToken ct = default)
        => (await EntradasDeCasalComHorarioAsync(lancamentos, ct)).ToDictionary(p => p.Key, p => p.Value.Nomes);

    /// <summary>
    /// O mesmo de <see cref="EntradasDeCasalAsync"/>, com o HORÁRIO da sessão do casal (D27, homologação 11/12/2026):
    /// duas consultas de casal no mesmo dia só se distinguem pela hora.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, (string Nomes, DateTime Sessao)>> EntradasDeCasalComHorarioAsync(
        IEnumerable<LancamentoFinanceiro> lancamentos, CancellationToken ct = default)
    {
        var casais = new Dictionary<int, (string, DateTime)>();
        // ⚠️ SEQUENCIAL: o mesmo DbContext.
        foreach (var l in lancamentos.Where(l => l.Tipo == TipoLancamento.Entrada && (l.AtendimentoId ?? l.AgendamentoId) is not null))
            if (await CasalSeparacao.CasalDaEntradaAsync(_repo, l, ct) is var (titular, parceiro))
                casais[l.Id] = (Modelos.CasalNaTela.NomesCurtos(titular.Paciente?.Nome, parceiro.Paciente?.Nome), titular.DataHora);
        return casais;
    }

    /// <summary>
    /// D27 (homologação 11/12/2026): as consultas de casal em que este paciente é o PARCEIRO — a cobrança delas está na
    /// ficha da titular, e a lista de pagamentos dele dizia "Nenhuma cobrança registrada". Devolve uma frase por
    /// sessão (a mais recente primeiro, no máximo <paramref name="limite"/>); horário cancelado fica de fora.
    /// </summary>
    public async Task<IReadOnlyList<string>> CasaisCobradosNaFichaDaTitularAsync(int pacienteId, int limite = 5, CancellationToken ct = default)
    {
        var frases = new List<string>();
        // ⚠️ SEQUENCIAL: o mesmo DbContext. A lista já vem da mais recente para a mais antiga.
        foreach (var ag in (await _repo.AgendamentosDoPacienteAsync(pacienteId, ct))
                     .Where(a => a.CasalId is not null && a.CasalTitular != true && a.Status != StatusAgendamento.Cancelado))
        {
            if (frases.Count >= limite) break;
            var titular = (await CasalSeparacao.DoisAsync(_repo, ag, ct)).FirstOrDefault(a => a.Id != ag.Id && a.CasalTitular == true);
            if (titular is null) continue;
            frases.Add(Modelos.CasalNaTela.CobradaNaFichaDaTitular(titular.DataHora,
                (titular.Paciente ?? await _repo.ObterPacienteAsync(titular.PacienteId, ct))?.Nome));
        }
        return frases;
    }

    /// <summary>Orçamento de um pacote do catálogo — a proposta que o balcão entrega.</summary>
    public async Task<DocumentoFinanceiro> EmitirOrcamentoDoPacoteAsync(
        int catalogoId, int? pacienteId = null, string? destinatario = null,
        string? operador = null, CancellationToken ct = default)
    {
        var pacote = await _repo.ObterPacoteCatalogoAsync(catalogoId, ct)
            ?? throw new InvalidOperationException("Pacote não encontrado no catálogo.");

        var descricao = pacote.SessoesIncluidas is { } sessoes
            ? $"{pacote.Nome} — {sessoes} sessões"
            : pacote.Nome;

        return await EmitirAsync(new DocumentoFinanceiro
        {
            Tipo = TipoDocumentoFinanceiro.Orcamento,
            PacienteId = pacienteId,
            Destinatario = destinatario ?? string.Empty,
            Data = DateOnly.FromDateTime(DateTime.Today),
            Corpo = pacote.ValidadeDias is { } dias
                ? $"Proposta para o pacote abaixo. Após a compra, o pacote vale por {dias} dias."
                : "Proposta para o pacote abaixo.",
            Itens =
            [
                new ItemDocumentoFinanceiro
                {
                    Descricao = descricao,
                    Quantidade = 1,
                    ValorUnitario = pacote.Valor
                }
            ]
        }, operador, ct);
    }

    /// <summary>Cancela o documento. Não apaga: a via entregue continua existindo.</summary>
    public async Task CancelarAsync(
        int documentoId, string motivo, string? operador = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Diga por que o documento está sendo cancelado.");

        var documento = await _repo.ObterDocumentoFinanceiroAsync(documentoId, ct)
            ?? throw new InvalidOperationException("Documento não encontrado.");

        if (documento.Cancelado)
            throw new InvalidOperationException("Este documento já foi cancelado.");

        // R17-A3 (decisão do dono, dez/2026): cancelar orçamento é do gerente, não da recepção.
        PapeisDaRecepcao.ExigirCancelarFinanceiro(SessaoUsuario.Atual, documento.Tipo);

        documento.CanceladoEm = DateTime.Now;
        documento.MotivoCancelamento = motivo.Trim();

        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = "DocumentoFinanceiroCancelado",
            Detalhe = $"{documento.Numero} — {motivo.Trim()}",
            PacienteId = documento.PacienteId
        }, ct);

        await _repo.SalvarAsync(ct);
    }

    private async Task<string> NumerarAsync(int ano, TipoDocumentoFinanceiro tipo, CancellationToken ct)
    {
        var sequencial = await _repo.ProximoNumeroDocumentoFinanceiroAsync(ano, tipo, ct);
        return $"{DocumentoFinanceiro.Prefixo(tipo)} {ano}/{sequencial:0000}";
    }

    /// <summary>Código curto de conferência da via em papel, vindo de um Guid.</summary>
    private static string GerarCodigo()
    {
        var bytes = Guid.NewGuid().ToByteArray();
        var letras = new char[11];
        var origem = 0;

        for (var i = 0; i < letras.Length; i++)
            letras[i] = i == 5 ? '-' : AlfabetoCodigo[bytes[origem++] % AlfabetoCodigo.Length];

        return new string(letras);
    }

    private static string? Limpar(string? valor)
        => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}
