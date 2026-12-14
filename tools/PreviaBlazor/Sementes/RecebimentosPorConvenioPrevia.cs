// Dados FICTÍCIOS da prévia — nenhum depósito, convênio contratado ou valor real.
using Clinica.Domain.Entities.CentroDeComando;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// Os depósitos de convênio do centro de comando (dez/2026) — a tela "Recebimentos por
/// convênio". O produzido vem das sessões que as sementes anteriores já criaram (RepasseMedico,
/// RepassesResultado); aqui entram só os depósitos: dois com a competência do mês passado (um
/// com descontos e referência), um deste mês e um SEM competência, que aparece como "recebido
/// sem identificação". A tela "Repasse pelo produzido" não precisa de semente própria: ela lê a
/// mesma agenda e as mesmas regras.
///
/// A tabela é nova e só existe depois que a migration do centro de comando entrar: sem ela no
/// modelo, a semente não faz nada (a prévia e o TelasBlazorAbremTests continuam abrindo).
/// </summary>
public sealed class SementeRecebimentosPorConvenio : ISemente
{
    public int Ordem => 210;

    public void Semear(ClinicaDbContext db)
    {
        if (db.Model.FindEntityType(typeof(RecebimentoConvenio)) is null) return;
        if (db.Set<RecebimentoConvenio>().Any()) return;

        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var inicioMes = new DateOnly(hoje.Year, hoje.Month, 1);
        var mesPassado = inicioMes.AddMonths(-1);
        // O depósito nunca é no futuro.
        DateOnly NoMes(int dia) => inicioMes.AddDays(Math.Min(dia, hoje.Day) - 1);
        var agora = DateTime.Now;

        RecebimentoConvenio Deposito(string codigo, string nome, DateOnly data, DateOnly? competencia, decimal valor,
            decimal descontos, string? referencia = null, string? observacao = null) => new()
        {
            ConvenioCodigo = codigo, ConvenioNome = nome, DataRecebimento = data, Competencia = competencia,
            Valor = valor, Descontos = descontos, ComprovanteReferencia = referencia, Observacao = observacao,
            RegistradoEm = agora, RegistradoPor = "gerente.previa"
        };

        db.AddRange(
            Deposito("Amil", "Amil", NoMes(5), mesPassado, 1180.00m, 62.40m, "Demonstrativo 000123", "Depósito do lote do mês passado"),
            Deposito("SulAmericaPrevia", "Sul América Saúde", NoMes(8), mesPassado, 540.00m, 0m, "Extrato 7781"),
            Deposito("Amil", "Amil", NoMes(10), inicioMes, 260.00m, 13.75m),
            Deposito("SulAmericaPrevia", "Sul América Saúde", NoMes(12), null, 315.50m, 0m, observacao: "Sem demonstrativo: competência a confirmar"));
        db.SaveChanges();
    }
}
