using Clinica.Application.Abstracoes;
using Clinica.Application.Modelos;

namespace Clinica.Application.Servicos;

/// <summary>
/// A leitura de Equipe e repasse › Profissionais (nova Gestão, 21/12/2026). Só junta o que já existe: o cadastro, a agenda
/// fechada, as folgas e férias e os valores do repasse. Gravar continua nos serviços de cada um.
/// </summary>
public sealed class EquipeDaClinicaService(IClinicaRepositorio repo, EquipeService equipe, BloqueioAgendaService bloqueios, RepasseService repasses)
{
    /// <summary><paramref name="comRepasse"/>: quem não vê o financeiro não recebe o resumo dos valores.</summary>
    public async Task<PainelDosProfissionais> LerAsync(DateTime agora, bool comRepasse, CancellationToken ct = default)
    {
        // Leituras em FILA no mesmo DbContext.
        var profissionais = await equipe.ProfissionaisAsync(ct);
        var salas = await equipe.SalasAsync(ct);
        var doAno = await bloqueios.NoPeriodoAsync(new DateTime(agora.Year, 1, 1), new DateTime(agora.Year + 1, 1, 1), ct);
        // Pelo relógio de quem chama (o da clínica): ListarAsync corta pelo do computador, e o servidor web está em outro fuso.
        var abertos = await repo.BloqueiosAsync(agora.Date, ct);
        var marcados = await bloqueios.MarcadosDentroDeCadaAsync(abertos, ct);
        var uso = (await repo.AgendamentosNoPeriodoParaLeituraAsync(
                agora.Date.AddDays(-EquipeDaClinicaNaTela.DiasDaAgenda), agora.Date.AddDays(EquipeDaClinicaNaTela.DiasDaAgenda + 1), ct))
            .Where(a => a.ProfissionalId is not null && a.SalaId is not null)
            .Select(a => new UsoDaSala(a.ProfissionalId!.Value, a.SalaId!.Value))
            .ToList();
        var valores = comRepasse
            ? ValoresDoRepasseNaTela.Montar(profissionais, await repasses.RegrasAsync(ct: ct), DateOnly.FromDateTime(agora))
            : null;

        // As férias que começam em dezembro e viram o ano estão nas duas listas; as de janeiro, só na de hoje em diante.
        var daEquipe = doAno.Concat(abertos).Where(b => b.ProfissionalId is not null).DistinctBy(b => b.Id).ToList();
        var ausencias = FolgasDaEquipe.Montar(agora.Year, profissionais, daEquipe, marcados.ToDictionary(m => m.Key, m => m.Value.Count), agora);
        return EquipeDaClinicaNaTela.Montar(profissionais, salas, uso, ausencias,
            abertos.Select(b => new FechamentoNaLista(b, marcados.TryGetValue(b.Id, out var dentro) ? dentro : [])).ToList(), valores);
    }
}
