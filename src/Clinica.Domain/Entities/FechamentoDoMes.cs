namespace Clinica.Domain.Entities;

/// <summary>
/// O "Fechar o mês" da Gestão (Contas a pagar/receber, aba Conferir, dez/2026). Um registro por fechamento: guarda a
/// fotografia do mês (o que entrou e o que saiu — fluxo, nunca saldo) e quem fechou. Reabrir NÃO apaga: marca este com o
/// motivo, e fechar de novo grava outro. O que vale é o que está com <see cref="ReabertoEm"/> vazio; o banco só aceita um
/// por mês (índice único filtrado), mesmo com duas pessoas clicando juntas.
/// </summary>
public class FechamentoDoMes
{
    public int Id { get; set; }

    /// <summary>O primeiro dia do mês fechado.</summary>
    public DateOnly Mes { get; set; }

    public decimal Entrou { get; set; }
    public decimal Saiu { get; set; }
    public decimal TaxasDoCartao { get; set; }
    public decimal Glosas { get; set; }

    /// <summary>O que era do mês e ainda faltava receber quando ele foi fechado.</summary>
    public decimal AReceber { get; set; }

    /// <summary>O que a conferência ainda apontava quando a pessoa fechou assim mesmo (nada, quando estava tudo certo).</summary>
    public string? Pendencias { get; set; }

    public DateTime FechadoEm { get; set; } = DateTime.Now;
    public string? FechadoPor { get; set; }

    /// <summary>Preenchido quando alguém reabriu o mês: este fechamento deixa de valer e fica no histórico.</summary>
    public DateTime? ReabertoEm { get; set; }
    public string? ReabertoPor { get; set; }
    public string? MotivoReabertura { get; set; }
}

/// <summary>
/// A diferença que a clínica aceitou perder num convênio e mês de atendimento: o convênio pagou menos do que a tabela, e
/// alguém marcou "não vai pagar". Enquanto ninguém marca, a diferença continua em aberto. Não mexe no atendimento, no
/// pagamento nem no repasse. Desfazer não apaga: preenche <see cref="DesfeitaEm"/>, e ela deixa de contar.
/// </summary>
public class GlosaDoConvenioNoMes
{
    public int Id { get; set; }
    public string ConvenioCodigo { get; set; } = string.Empty;

    /// <summary>O primeiro dia do mês dos atendimentos.</summary>
    public DateOnly Mes { get; set; }

    public decimal Valor { get; set; }
    public string Motivo { get; set; } = string.Empty;

    public DateTime CriadaEm { get; set; } = DateTime.Now;
    public string? CriadaPor { get; set; }
    public DateTime? DesfeitaEm { get; set; }
    public string? DesfeitaPor { get; set; }
}
