using Clinica.Application.Abstracoes;
using Clinica.Application.CentroDeComando;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// A PRODUÇÃO de um mês, lida da agenda e dos atendimentos (não da baixa): sessão com data no
/// mês, realizada e não estornada. Convênio = uma unidade por guia aplicável; particular =
/// uma por sessão (o casal conta na titular). A base vem da guia conferida, senão da tabela
/// do dia. Só leitura; leituras em FILA (o mesmo DbContext não aceita duas ao mesmo tempo).
/// </summary>
internal sealed class ProducaoDoMes(ClinicaDbContext db, IClinicaRepositorio repo)
{
    public sealed record Lida(
        IReadOnlyList<SessaoProduzida> Producao,
        ILookup<int, HorarioDoAtendimento> Horarios,
        IReadOnlySet<int> Estornados);

    public async Task<Lida> LerAsync(DateOnly competencia, CancellationToken ct)
    {
        var (inicio, fim) = FechamentoRepasseService.Mes(competencia);

        var atendimentos = await db.Atendimentos.AsNoTracking()
            .Where(a => a.Data >= inicio && a.Data <= fim && a.RealizadoEm != null && a.EstornadoEm == null)
            .Select(a => new
            {
                a.Id, a.PacienteId, a.Data, a.Modalidade, a.ModalidadeCodigo, a.EspecialidadeConsulta,
                a.EspecialidadeConsultaCodigo, a.Particular, a.CasalTitularAtendimentoId,
                Paciente = a.Paciente!.Nome, a.Paciente.Convenio, a.Paciente.ConvenioCodigo
            })
            .ToListAsync(ct);

        var estornados = (await db.Atendimentos.AsNoTracking()
                .Where(a => a.Data >= inicio && a.Data <= fim && a.EstornadoEm != null)
                .Select(a => a.Id).ToListAsync(ct))
            .ToHashSet();

        var guias = (await db.Codigos.AsNoTracking()
                .Where(c => c.Atendimento!.Data >= inicio && c.Atendimento.Data <= fim
                            && c.Atendimento.RealizadoEm != null && c.Atendimento.EstornadoEm == null
                            && c.Status != StatusCodigo.NaoAplicavel)
                .Select(c => new
                {
                    c.Id, c.AtendimentoId, c.Tipo, c.Especialidade, c.NumeroGuiaReal,
                    Conferido = c.GuiaAns != null ? c.GuiaAns.ValorProcedimento : (decimal?)null
                })
                .ToListAsync(ct))
            .ToLookup(g => g.AtendimentoId);

        var ids = atendimentos.Select(a => a.Id).ToList();
        var deConsumo = ids.Count == 0
            ? new HashSet<int>()
            : (await db.ConsumosPacote.AsNoTracking()
                    .Where(c => c.AtendimentoId != null && c.CanceladoEm == null && ids.Contains(c.AtendimentoId.Value))
                    .Select(c => c.AtendimentoId!.Value).ToListAsync(ct))
                .ToHashSet();

        var horarios = ids.Count == 0
            ? Enumerable.Empty<HorarioDoAtendimento>().ToLookup(h => h.AtendimentoId)
            : (await repo.HorariosDosAtendimentosAsync(ids, ct)).ToLookup(h => h.AtendimentoId);

        var precosConvenio = new PrecoConvenioService(repo);
        var precosParticular = new PrecoParticularService(repo);
        var particulares = atendimentos
            .Where(a => SessaoParticular.Eh(new Paciente { Convenio = a.Convenio, ConvenioCodigo = a.ConvenioCodigo }, a.Particular))
            .Select(a => a.Id).ToHashSet();

        var producao = new List<SessaoProduzida>();
        foreach (var a in atendimentos)
        {
            var ficha = string.IsNullOrWhiteSpace(a.ConvenioCodigo) ? a.Convenio.ToString() : a.ConvenioCodigo!;
            if (particulares.Contains(a.Id))
            {
                // Casal: a titular é a unidade econômica; o parceiro só conta sem ela no mês.
                string? notaCasal = null;
                if (a.CasalTitularAtendimentoId is { } titular)
                {
                    if (particulares.Contains(titular)) continue;
                    notaCasal = "Parceiro de casal sem a sessão da titular neste mês: confira a agenda do casal.";
                }
                var (profissionalId, _, horario) = PreviaRepasseProducao.QuemAtendeu(horarios[a.Id]);
                var modalidade = string.IsNullOrWhiteSpace(horario?.ModalidadeCodigo) ? a.ModalidadeCodigo : horario!.ModalidadeCodigo;
                var preco = await precosParticular.ResolverAsync(modalidade, a.Modalidade, a.EspecialidadeConsultaCodigo, a.Data, ct,
                    profissionalId == 0 ? null : profissionalId);
                var codigos = CatalogoConvenios.GeraGuia(ficha)
                    ? new[] { FechamentoRepasseService.CodigoParticular }
                    : new[] { FechamentoRepasseService.CodigoParticular, ficha };
                producao.Add(new SessaoProduzida(
                    $"P:{a.Id}", OrigemItemRepasse.Particular, a.Id, null, a.PacienteId, a.Paciente, a.Data,
                    FechamentoRepasseService.CodigoParticular, "Particular", codigos, null,
                    CatalogoModalidades.Nome(a.ModalidadeCodigo, a.Modalidade), null, a.ModalidadeCodigo, a.Modalidade,
                    preco?.Valor, preco is null ? OrigemBaseProducao.SemValor : OrigemBaseProducao.TabelaParticular,
                    notaCasal, deConsumo.Contains(a.Id), 0));
                continue;
            }

            var daSessao = guias[a.Id].ToList();
            foreach (var g in daSessao)
            {
                var tabela = await precosConvenio.ResolverAsync(ficha, g.Tipo, a.Data, g.Especialidade ?? a.EspecialidadeConsulta, ct);
                decimal? valor;
                OrigemBaseProducao origem;
                string? nota = null;
                if (g.Conferido is > 0m)
                {
                    valor = g.Conferido;
                    origem = OrigemBaseProducao.GuiaConferida;
                    if (tabela is not null && tabela.Valor != g.Conferido)
                        nota = $"Tabela do dia {Dinheiro(tabela.Valor)}, guia conferida {Dinheiro(g.Conferido.Value)}: vale a guia.";
                }
                else if (tabela is not null)
                {
                    valor = tabela.Valor;
                    origem = OrigemBaseProducao.TabelaConvenio;
                }
                else
                {
                    valor = null;
                    origem = OrigemBaseProducao.SemValor;
                }
                producao.Add(new SessaoProduzida(
                    $"G:{g.Id}", OrigemItemRepasse.Convenio, a.Id, g.Id, a.PacienteId, a.Paciente, a.Data,
                    ficha, CatalogoConvenios.NomeOuCodigo(ficha), [ficha], g.Tipo, RotulosEnum.De(g.Tipo),
                    g.NumeroGuiaReal, a.ModalidadeCodigo, a.Modalidade, valor, origem, nota, false, daSessao.Count));
            }
        }

        return new Lida(producao, horarios, estornados);
    }

    private static string Dinheiro(decimal v) => v.ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
}
