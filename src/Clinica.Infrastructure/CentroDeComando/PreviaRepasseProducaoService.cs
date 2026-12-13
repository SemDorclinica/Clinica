using Clinica.Application.Abstracoes;
using Clinica.Application.CentroDeComando;
using Clinica.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// Prévia de repasse pelo PRODUZIDO. Lê a produção do mês, as regras, os horários e — só para
/// comparar — os itens já fechados pelo recebido. Não grava nada: repetir a leitura não cria
/// item, estorno nem ordem de pagamento.
/// </summary>
public sealed class PreviaRepasseProducaoService(ClinicaDbContext db, IClinicaRepositorio repo) : IPreviaRepasseProducaoService
{
    public async Task<ResultadoPreviaProducao> PreviaAsync(DateOnly competencia, CancellationToken ct = default)
    {
        SessaoUsuario.Atual.Exigir(Permissao.VerFinanceiro, "ver a prévia de repasse");
        var mes = new DateOnly(competencia.Year, competencia.Month, 1);

        var lida = await new ProducaoDoMes(db, repo).LerAsync(mes, ct);
        var regras = await repo.RegrasRepasseAsync(null, ct);
        var apurados = (await repo.RepassesApuradosAsync(null, ct)).Where(a => a.CanceladoEm == null).ToList();
        var profissionais = await db.Profissionais.AsNoTracking()
            .Select(p => new { p.Id, p.Nome }).ToDictionaryAsync(p => p.Id, p => p.Nome, ct);

        IReadOnlyList<ItemJaFechado>? fechados;
        string? semComparacao = null;
        try
        {
            fechados = await FechadosAsync(lida, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A produção não depende do Financeiro: sem a comparação, a prévia sai assim mesmo.
            fechados = null;
            semComparacao = "Não foi possível ler os fechamentos do Financeiro agora; a produção abaixo continua valendo.";
        }

        return PreviaRepasseProducao.Calcular(new EntradaPreviaProducao(
            mes, lida.Producao, lida.Horarios, regras, apurados, profissionais, fechados, lida.Estornados, semComparacao));
    }

    /// <summary>Itens de repasse (crédito e estorno) das sessões do mês, inclusive as estornadas.</summary>
    internal async Task<IReadOnlyList<ItemJaFechado>> FechadosAsync(ProducaoDoMes.Lida lida, CancellationToken ct)
    {
        var ids = lida.Producao.Select(p => p.AtendimentoId).Concat(lida.Estornados).Distinct().ToList();
        if (ids.Count == 0) return [];
        return await db.ItensRepasse.AsNoTracking()
            .Where(i => ids.Contains(i.AtendimentoId))
            .Select(i => new ItemJaFechado(
                i.Id, i.Chave, i.Natureza, i.ItemEstornadoId, i.Fechamento!.ProfissionalId, i.Fechamento.ProfissionalNome,
                i.Fechamento.Competencia, i.Valor, i.AtendimentoId, i.PacienteNome, i.DataAtendimento, i.ConvenioNome,
                i.Descricao, i.CanceladoEm != null || i.Fechamento.CanceladoEm != null))
            .ToListAsync(ct);
    }
}
