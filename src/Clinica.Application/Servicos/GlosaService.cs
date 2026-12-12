using Clinica.Application.Abstracoes;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;

namespace Clinica.Application.Servicos;

/// <summary>
/// Controle de glosas: registra quando o convênio recusa uma guia faturada, acompanha a
/// reapresentação e a recuperação — para não perder o faturamento.
/// </summary>
public sealed class GlosaService
{
    private readonly IClinicaRepositorio _repo;
    private readonly ParametrosService? _parametros;

    public GlosaService(IClinicaRepositorio repo, ParametrosService? parametros = null)
    {
        _repo = repo;
        _parametros = parametros;
    }

    public Task<IReadOnlyList<CodigoFaturamento>> ListarAsync(bool somenteEmAberto, CancellationToken ct = default)
        => _repo.CodigosGlosadosAsync(somenteEmAberto, ct);

    public async Task RegistrarAsync(int codigoId, DateOnly dataGlosa, string? motivo,
        string? motivoCodigo = null, string? operador = null, CancellationToken ct = default)
    {
        var codigo = await Obter(codigoId, ct);
        // B3/B10 (homologação 11/12/2026): a data vazia virava 01/01/0001 (prazo de recurso já
        // vencido) e 2030 dava 1271 dias para recorrer. A glosa chega depois da baixa e nunca no futuro.
        DatasDigitadas.Exigir(dataGlosa, "a data da glosa", DateOnly.FromDateTime(DateTime.Today),
            naoAntesDe: codigo.DataBaixa, nomeDoLimite: "a baixa");
        // A4: "9999 — Outro motivo" sem o complemento não diz nada à operadora nem a quem recorre.
        if (motivoCodigo?.Trim() == MotivosGlosa.CodigoOutros && string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException(
                "Com o motivo 9999 (Outro motivo), descreva no complemento o que a operadora informou.");
        var prazo = _parametros is null
            ? ParametrosService.PrazoRecursoGlosaPadrao
            : await _parametros.ObterPrazoRecursoGlosaAsync(ct);
        codigo.RegistrarGlosa(dataGlosa, motivo, motivoCodigo, prazo);
        await Auditar(codigo, operador, "Glosa",
            $"Glosa em {dataGlosa:dd/MM/yyyy}" +
            (string.IsNullOrWhiteSpace(motivoCodigo) ? "" : $", motivo ANS {motivoCodigo}") +
            (string.IsNullOrWhiteSpace(motivo) ? "" : $" — {motivo}"), ct);
        await _repo.SalvarAsync(ct);
    }

    public async Task ReapresentarAsync(int codigoId, DateOnly data, string? operador = null, CancellationToken ct = default)
    {
        var codigo = await Obter(codigoId, ct);
        codigo.Reapresentar(data);
        await Auditar(codigo, operador, "GlosaReapresentada", $"Reapresentada em {data:dd/MM/yyyy}", ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>D23: desfaz a reapresentação marcada por engano — a guia volta a "Glosada", com trilha.</summary>
    public async Task DesfazerReapresentacaoAsync(int codigoId, string? operador = null, CancellationToken ct = default)
    {
        var codigo = await Obter(codigoId, ct);
        var quando = codigo.DataReapresentacao;
        codigo.DesfazerReapresentacao();
        await Auditar(codigo, operador, "GlosaReapresentacaoDesfeita",
            quando is { } q ? $"Reapresentação de {q:dd/MM/yyyy} desfeita; a guia volta a glosada" : "Reapresentação desfeita; a guia volta a glosada", ct);
        await _repo.SalvarAsync(ct);
    }

    public async Task MarcarRecuperadaAsync(int codigoId, string? operador = null, CancellationToken ct = default)
    {
        var codigo = await Obter(codigoId, ct);
        codigo.MarcarGlosaRecuperada();
        await Auditar(codigo, operador, "GlosaRecuperada", null, ct);
        await _repo.SalvarAsync(ct);
    }

    private Task Auditar(CodigoFaturamento codigo, string? operador, string acao, string? detalhe, CancellationToken ct)
        => _repo.RegistrarAuditoriaAsync(new EventoAuditoria
        {
            Operador = string.IsNullOrWhiteSpace(operador) ? "?" : operador,
            Acao = acao,
            Detalhe = detalhe,
            CodigoId = codigo.Id,
            PacienteId = codigo.Atendimento?.PacienteId
        }, ct);

    private async Task<CodigoFaturamento> Obter(int codigoId, CancellationToken ct)
        => await _repo.ObterCodigoAsync(codigoId, ct)
           ?? throw new InvalidOperationException($"Código {codigoId} não encontrado.");
}
