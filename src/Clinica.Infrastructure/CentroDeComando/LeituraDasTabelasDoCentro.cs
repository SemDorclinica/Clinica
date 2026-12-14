using Clinica.Application.CentroDeComando;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// As tabelas da previsão pela agenda: SÓ CONSULTA, sem rastreamento, sem SaveChanges. Preços
/// ATIVOS (a vigência é decidida no dia, pelo motor), os pacotes dos pacientes do mês com os
/// consumos (o saldo é derivado deles) e o nome de cada profissional. Em fila, no mesmo contexto.
/// </summary>
public sealed class LeituraDasTabelasDoCentro(ClinicaDbContext db) : ILeituraDasTabelasDoCentro
{
    public async Task<TabelasDoCentro> LerAsync(IReadOnlyCollection<int> pacientes, CancellationToken ct = default)
    {
        var particular = await db.PrecosParticular.AsNoTracking().Where(p => p.Ativo).ToListAsync(ct);
        var convenio = await db.PrecosConvenio.AsNoTracking().Where(p => p.Ativo).ToListAsync(ct);

        var ids = pacientes.Distinct().ToList();
        var pacotes = ids.Count == 0 ? []
            : await db.PacotesPaciente.AsNoTracking()
                .Include(p => p.Consumos)
                .Where(p => ids.Contains(p.PacienteId))
                .AsSingleQuery()
                .ToListAsync(ct);

        var profissionais = await db.Profissionais.AsNoTracking()
            .Select(p => new { p.Id, p.Nome, p.NomeCurto })
            .ToListAsync(ct);

        return new TabelasDoCentro(particular, convenio, pacotes,
            profissionais.ToDictionary(p => p.Id, p => string.IsNullOrWhiteSpace(p.NomeCurto) ? p.Nome : p.NomeCurto!));
    }
}
