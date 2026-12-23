using System.Data.Common;
using Clinica.Application;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Infrastructure.Tablet;

/// <summary>
/// Quanto dura o login da equipe no portal e na gestão (dez/2026, pedido do dono: "deixar o login sempre
/// logado" na homologação, mesmo quando sai versão nova).
///
/// O PADRÃO, e o que vale na produção, é o de sempre: 2 horas contadas do login, sem renovação. Só a
/// HOMOLOGAÇÃO (dados fictícios) recebe a sessão longa, renovada pelo uso. Quem decide é <see cref="Do"/>:
/// fora da homologação a configuração é ignorada. A sessão do PACIENTE (modo "paciente", "encerrada" ou
/// "link") nunca é renovada.
/// </summary>
public sealed record DuracaoDaSessao(TimeSpan Total, bool RenovaComUso)
{
    /// <summary>A chave opcional, nos dois processos: dias da sessão longa. Zero desliga (volta às 2 h).</summary>
    public const string ChaveDias = "Portal:SessaoDias";
    public const int DiasNaHomologacao = 30, MaximoDeDias = 90;

    public static readonly DuracaoDaSessao Padrao = new(TimeSpan.FromHours(2), false);

    /// <summary>Só grava de novo depois de uma hora de uso: sem isto, cada clique seria um UPDATE.</summary>
    public static readonly TimeSpan Folga = TimeSpan.FromHours(1);

    public static DuracaoDaSessao Do(bool homologacao, int? dias)
        => !homologacao || dias is <= 0 ? Padrao : new(TimeSpan.FromDays(Math.Min(dias ?? DiasNaHomologacao, MaximoDeDias)), true);

    /// <summary>
    /// Empurra a validade de uma sessão de equipe que ACABOU de ser conferida. Devolve a validade que vale
    /// agora, ou nulo se a sessão foi encerrada entre a conferência e a gravação. A condição vai no próprio
    /// UPDATE: a sessão revogada, vencida ou entregue ao paciente não casa e, por isso, não ressuscita. A
    /// <c>Versao</c> não muda de propósito: renovar não pode dar 409 em quem está gravando na mesma sessão.
    /// </summary>
    internal async Task<long?> RenovarAsync(ClinicaDbContext db, string sessaoId, long expiraEm, long agora, CancellationToken ct)
    {
        var alvo = agora + (long)Total.TotalMilliseconds;
        var limite = alvo - (long)Folga.TotalMilliseconds;
        if (!RenovaComUso || expiraEm >= limite) return expiraEm;
        try
        {
            if (await db.SessoesTablet.Where(x => x.Id == sessaoId && x.Modo == "equipe" && x.ExpiraEm > agora && x.ExpiraEm < limite)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiraEm, alvo), ct) > 0) return alvo;
            // Ou outro pedido renovou primeiro, ou a sessão acabou neste instante.
            return await db.SessoesTablet.Where(x => x.Id == sessaoId && x.Modo == "equipe" && x.ExpiraEm > agora)
                .Select(x => (long?)x.ExpiraEm).SingleOrDefaultAsync(ct);
        }
        catch (DbException e)
        {
            // A sessão continua válida pelo prazo que já tinha; o próximo uso tenta de novo.
            Diagnostico.Registrar("Portal — não foi possível renovar a sessão", e);
            return expiraEm;
        }
    }
}
