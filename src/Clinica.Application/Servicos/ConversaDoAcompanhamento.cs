using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>
/// O "COMO FOI?" de um caso do acompanhamento: o que ele exige e o pedido que ele monta, puro e testado. As
/// regras do serviço (versão, idempotência, quem pode encerrar sem tentativa) continuam sendo do serviço; aqui
/// fica o que a conversa do WhatsApp decide ANTES de chamá-lo.
/// </summary>
public static class ConversaDoAcompanhamento
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    /// <summary>Mínimo de letras da justificativa de encerrar — o MESMO do serviço.</summary>
    public const int MinimoJustificativa = 5;

    /// <summary>
    /// O desfecho pede por onde se falou? "Não respondeu", "pediu outra data" e "quer marcar"
    /// são respostas a um CONTATO — sem canal, o serviço grava uma etapa sem tentativa, e o
    /// contador de tentativas (que decide o "Tentar de novo") ficaria mentindo. "Aguardando o
    /// plano" é conversa com a operadora, e "não quer voltar" pode ser decisão da gestão.
    /// </summary>
    public static bool ExigeCanal(DesfechoContato d)
        => d is DesfechoContato.NaoRespondeu or DesfechoContato.PediuOutraData or DesfechoContato.QuerMarcar;

    /// <summary>A observação é obrigatória (encerrar exige justificativa e motivo; o resto é opcional).</summary>
    public static bool ExigeObservacao(DesfechoContato d) => d == DesfechoContato.NaoQuerVoltar;

    /// <summary>
    /// Monta o pedido do "Registrar". Devolve a frase do impedimento quando falta algo — a
    /// tela a mostra INLINE, perto do campo, e não grava nada.
    /// </summary>
    public static (AtualizarAcompanhamento? Pedido, string? Impedimento) Pedido(LinhaAcompanhamento linha,
        DesfechoContato? desfecho, DateOnly hoje, DateOnly? data, CanalContato? canal, string? observacao,
        int? motivoId, int usuarioId, Guid idempotencia)
    {
        if (desfecho is not { } d) return (null, "Escolha como foi o contato.");
        if (linha.MotivoEncerramento is not null) return (null, "Este acompanhamento está encerrado e não recebe novos registros. Ele volta à fila se o paciente retomar o tratamento e parar de novo.");
        var obs = observacao?.Trim() ?? string.Empty;
        // D90: as opções que a tela mostra (o contato novo não tem Telefone desde nov/2026).
        if (ExigeCanal(d) && canal is null) return (null, "Diga por onde foi o contato: WhatsApp, presencial ou e-mail.");
        if (d == DesfechoContato.NaoQuerVoltar)
        {
            if (motivoId is null) return (null, "Escolha o motivo do encerramento.");
            if (obs.Length < MinimoJustificativa) return (null, $"Escreva a justificativa do encerramento (pelo menos {MinimoJustificativa} letras).");
        }
        var (gravacao, impedimento) = AcompanhamentoNaTela.Gravar(d, hoje, data);
        if (gravacao is null) return (null, impedimento);
        return (new AtualizarAcompanhamento(idempotencia, linha.Versao, usuarioId, gravacao.ProximoContato,
            gravacao.Etapa, canal, obs, gravacao.Encerrar, motivoId), null);
    }

    /// <summary>"Você" para quem está usando; o primeiro nome para os outros; "ninguém" sem dono.</summary>
    public static string Dono(LinhaAcompanhamento l, int usuarioId)
        => l.ResponsavelId is null ? "ninguém" : l.ResponsavelId == usuarioId ? "Você" : PrimeiroNome(l.Responsavel);

    /// <summary>As iniciais do avatar do responsável (duas letras).</summary>
    public static string Iniciais(string nome)
    {
        var partes = nome.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => char.IsLetter(p[0]) && (p.Length > 2 || char.IsUpper(p[0]))).ToArray();
        if (partes.Length == 0) return "?";
        return partes.Length == 1 ? partes[0][..1].ToUpper(PtBr) : (partes[0][..1] + partes[^1][..1]).ToUpper(PtBr);
    }

    /// <summary>"Sem vir" da linha: dias sem retornar (recall) ou há quanto foi indicado (BSV).</summary>
    public static string TempoTexto(LinhaAcompanhamento l) => l.Dias == 1 ? "1 dia" : $"{l.Dias} dias";

    private static string PrimeiroNome(string nome)
        => nome.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? nome;
}
