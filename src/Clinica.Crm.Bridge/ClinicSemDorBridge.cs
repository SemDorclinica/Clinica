using Clinica.Crm.Contracts;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Clinica.Application.Formatacao;

namespace Clinica.Crm.Bridge;

/// <summary>
/// O @SemDor nos apps (Clinica#307), SEM IA desde 17/12/2026: a ponte só recebe os avisos "Atenção" do
/// CRM — a lista inteira dos que valem agora substitui a anterior, e o que saiu dela sai do sino da
/// Recepção. A releitura de perguntas do chat saiu (as rotas de fila foram removidas; a tabela
/// PerguntasAoSemDor fica, sem uso). Sem chave de ligar aqui: quem decide é o CRM.
/// </summary>
public sealed class ClinicSemDorBridge(ClinicaDbContext db)
{
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Teto da lista: o sino mostra poucos, e um envio com centenas não é um dia normal.</summary>
    public const int MaximoDeAvisos = 50;

    /// <summary>
    /// Transição (20/12/2026): o CRM ainda sem o semdor-crm#3 continua lendo a fila de perguntas a cada
    /// 5 s, e na MESMA rodada manda os avisos do sino da Recepção. Se a rota sumisse, a rodada falharia
    /// antes dos avisos e o sino pararia. Por isso a fila responde sempre vazia (nada mais entra nela
    /// desde 17/12). Sai num PR próprio, depois do CRM #3 publicado ("expandir e depois contrair").
    /// </summary>
    public static StaffQuestion[] FilaDescontinuada() => [];

    /// <summary>Transição: nada a gravar; "stale" é a resposta que o CRM antigo já trata sem erro.</summary>
    public static ClinicDecisionResult RespostaDescontinuada(StaffRewrite _)
        => new("stale", "A releitura do chat saiu em 17/12/2026; nada foi gravado");

    public Task<ClinicDecisionResult> Alerts(SemDorAlerts input, CancellationToken ct)
        => TransacaoDaPonte.Executar(db, () => AlertsCore(input, DateTimeOffset.UtcNow, ct), ct);

    private async Task<ClinicDecisionResult> AlertsCore(SemDorAlerts input, DateTimeOffset agora, CancellationToken ct)
    {
        var avisos = Validar(input, agora);
        var gerado = Local(input.GeneratedAt);

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var estado = await db.SemDorNoCrm.SingleOrDefaultAsync(x => x.Id == SemDorNoCrm.Unico, ct);
        // Fora de ordem: a lista mais velha não pode trazer de volta um aviso já resolvido.
        if (estado?.AvisosRecebidosEm is { } ultimo && ultimo >= gerado)
            return new("stale", "Já há uma lista de avisos mais recente");
        if (estado is null) db.SemDorNoCrm.Add(estado = new SemDorNoCrm());
        estado.AvisosRecebidosEm = gerado;

        var chaves = avisos.Select(a => a.Chave).ToList();
        await db.AvisosDoSemDor.Where(a => !chaves.Contains(a.Chave)).ExecuteDeleteAsync(ct);
        var atuais = await db.AvisosDoSemDor.Where(a => chaves.Contains(a.Chave)).ToDictionaryAsync(a => a.Chave, ct);
        foreach (var a in avisos)
        {
            if (atuais.TryGetValue(a.Chave, out var linha))
            {
                linha.PrimeiroNome = a.PrimeiroNome; linha.Assunto = a.Assunto; linha.Em = a.Em; linha.Link = a.Link;
            }
            else db.AvisosDoSemDor.Add(a);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new("recorded", $"{Plural.Contar(avisos.Count, "aviso", "avisos")} do @SemDor no sino da Recepção");
    }

    /// <summary>
    /// Recusa a lista que não pode ser do CRM: chave fora do formato, link que não é https, data
    /// no futuro. Corta o nome no primeiro (o sino fica na tela do balcão) e os textos no teto.
    /// </summary>
    static List<AvisoDoSemDor> Validar(SemDorAlerts x, DateTimeOffset agora)
    {
        if (x.Alerts is null || x.Alerts.Length > MaximoDeAvisos || x.GeneratedAt > agora.AddMinutes(5))
            throw new InvalidOperationException("Lista de avisos do @SemDor inválida.");
        var lista = new List<AvisoDoSemDor>();
        foreach (var a in x.Alerts.DistinctBy(a => a.Key))
        {
            if (a.Key is not { Length: > 7 and <= 80 } || !a.Key.StartsWith("semdor:", StringComparison.Ordinal)
                || !Uri.TryCreate(a.Link, UriKind.Absolute, out var link) || link.Scheme != Uri.UriSchemeHttps || link.UserInfo != ""
                || a.Link.Length > 400 || a.At > agora.AddMinutes(5))
                throw new InvalidOperationException("Aviso do @SemDor inválido.");
            lista.Add(new AvisoDoSemDor
            {
                Chave = a.Key,
                PrimeiroNome = Cortar((a.FirstName ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Paciente", 60),
                Assunto = Cortar((a.Topic ?? "").Trim(), 60),
                Em = Local(a.At),
                Link = a.Link,
            });
        }
        return lista;
    }

    static string Cortar(string s, int teto) => s.Length > teto ? s[..teto] : s;

    static DateTime Local(DateTimeOffset quando) => TimeZoneInfo.ConvertTime(quando, Zone).DateTime;
}
