using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

/// <summary>"Como foi?" — os quatro desfechos de rotina, mais o de encerrar.</summary>
public enum DesfechoContato { NaoRespondeu, PediuOutraData, AguardandoPlano, QuerMarcar, NaoQuerVoltar }

/// <summary>O que o desfecho grava: a etapa, o próximo contato e se encerra.</summary>
public sealed record GravacaoDoDesfecho(EtapaAcompanhamento Etapa, DateOnly? ProximoContato, bool Encerrar);

/// <summary>
/// O que se AFIRMA de um caso do acompanhamento (recall e novo BSV) na conversa do WhatsApp: o selo da
/// situação e o que cada desfecho do "Como foi?" grava. A tela que listava os casos (a Fila 360) saiu do
/// sistema em dez/2026 (docs/fila-360.md); o caso continua na conversa do paciente.
/// </summary>
public static class AcompanhamentoNaTela
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    /// <summary>Quanto tempo "não respondeu" espera até a próxima tentativa, em dias ÚTEIS.</summary>
    public const int DiasAteNovaTentativa = 2;

    /// <summary>Quanto tempo se espera pela autorização do plano antes de cobrar de novo, em dias úteis.</summary>
    public const int DiasAteCobrarOPlano = 3;

    /// <summary>
    /// O selo da situação e o tom dele ("perigo", "aviso", "sucesso", "info" ou "" neutro).
    /// O atraso vence tudo o que ainda pede ação: é a ligação que já devia ter sido feita.
    /// </summary>
    public static (string Texto, string Tom) Selo(LinhaAcompanhamento l, DateOnly hoje)
    {
        if (l.VoltouEm is { } voltou) return (l.Tipo == TipoAcompanhamento.NovoBsv ? $"Fez a 1ª sessão em {voltou.ToString("dd/MM", PtBr)}" : $"Voltou em {voltou.ToString("dd/MM", PtBr)}", "sucesso");
        if (!l.Pendente)
            return l.AgendadoPara is { } quando && l.MotivoEncerramento is null
                ? ($"Agendado {quando.ToString("dd/MM 'às' HH:mm", PtBr)}", "info")
                : ($"Encerrado{(string.IsNullOrWhiteSpace(l.Motivo) ? "" : " · " + l.Motivo)}", "");
        if (l.Atrasado)
        {
            var dias = hoje.DayNumber - l.ProximoContato.DayNumber;
            return ($"Atrasado {dias} dia{(dias == 1 ? "" : "s")}", "perigo");
        }
        if (string.IsNullOrWhiteSpace(l.Telefone)) return ("Sem telefone", "aviso");
        if (!l.Consentimento) return ("Mensagem não autorizada", "aviso");
        // D93: o passo que o paciente combinou no contato ("Pediu outra data", "Quer marcar", "Aguardando o plano")
        // é o que a Situação mostra; a sessão cancelada ou a falta só aparece quando não há passo combinado.
        if (l.Etapa is EtapaAcompanhamento.RetornarNaData or EtapaAcompanhamento.ProntoParaAgendar or EtapaAcompanhamento.AguardandoPlano)
            return SeloDaEtapa(l, hoje);
        if (l.Cancelou) return ("Cancelou a sessão", "aviso");
        if (l.Faltou) return ("Faltou à sessão", "aviso");
        if (l.Situacao == "Conferir comparecimento") return ("Conferir comparecimento", "aviso");
        return SeloDaEtapa(l, hoje);
    }

    private static (string Texto, string Tom) SeloDaEtapa(LinhaAcompanhamento l, DateOnly hoje)
        => l.Etapa switch
        {
            EtapaAcompanhamento.ProntoParaAgendar => ("Quer marcar", "sucesso"),
            EtapaAcompanhamento.AguardandoPlano => ("Aguardando o plano", "info"),
            EtapaAcompanhamento.RetornarNaData => (l.ProximoContato > hoje ? $"Retornar em {l.ProximoContato.ToString("dd/MM", PtBr)}" : "Retornar hoje", "info"),
            EtapaAcompanhamento.SemResposta => ($"Sem resposta · {l.Tentativas}ª tentativa", "info"),
            _ => ("A contatar", "")
        };

    /// <summary>
    /// O próximo dia útil N dias à frente — "tentar de novo em 2 dias" pedido numa sexta cai
    /// na terça, não no domingo, em que ninguém abre o sistema.
    /// </summary>
    public static DateOnly DiasUteis(DateOnly hoje, int dias)
    {
        var d = hoje;
        for (var i = 0; i < dias;)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) i++;
        }
        return d;
    }

    /// <summary>A data que o desfecho propõe para o próximo contato (a tela deixa trocar).</summary>
    public static DateOnly? DataProposta(DesfechoContato d, DateOnly hoje) => d switch
    {
        DesfechoContato.NaoRespondeu => DiasUteis(hoje, DiasAteNovaTentativa),
        DesfechoContato.AguardandoPlano => DiasUteis(hoje, DiasAteCobrarOPlano),
        DesfechoContato.QuerMarcar => hoje,
        DesfechoContato.PediuOutraData => null, // a pessoa diz a data — inventá-la mentiria sobre o combinado
        _ => null
    };

    /// <summary>
    /// O que o desfecho grava. Devolve a frase do impedimento (nulo = pode gravar): "pediu
    /// outra data" sem data seria um retorno combinado para dia nenhum.
    /// </summary>
    public static (GravacaoDoDesfecho? Gravacao, string? Impedimento) Gravar(DesfechoContato d, DateOnly hoje, DateOnly? data)
    {
        if (d == DesfechoContato.NaoQuerVoltar) return (new(EtapaAcompanhamento.AContatar, null, true), null);
        var proximo = data ?? DataProposta(d, hoje);
        if (proximo is null) return (null, "Escolha o dia do próximo contato combinado com o paciente.");
        if (proximo < hoje) return (null, "O próximo contato não pode ser no passado.");
        var etapa = d switch
        {
            DesfechoContato.NaoRespondeu => EtapaAcompanhamento.SemResposta,
            DesfechoContato.PediuOutraData => EtapaAcompanhamento.RetornarNaData,
            DesfechoContato.AguardandoPlano => EtapaAcompanhamento.AguardandoPlano,
            _ => EtapaAcompanhamento.ProntoParaAgendar
        };
        return (new(etapa, proximo, false), null);
    }

    public static string Rotulo(DesfechoContato d) => d switch
    {
        DesfechoContato.NaoRespondeu => "Não respondeu",
        DesfechoContato.PediuOutraData => "Pediu outra data",
        DesfechoContato.AguardandoPlano => "Aguardando o plano",
        DesfechoContato.QuerMarcar => "Quer marcar",
        _ => "Não quer voltar"
    };

    public static string Explicacao(DesfechoContato d) => d switch
    {
        DesfechoContato.NaoRespondeu => $"Tentar de novo em {DiasAteNovaTentativa} dias úteis (dá para trocar a data)",
        DesfechoContato.PediuOutraData => "Escolher o dia que o paciente pediu",
        DesfechoContato.AguardandoPlano => $"Cobrar a autorização em {DiasAteCobrarOPlano} dias úteis",
        DesfechoContato.QuerMarcar => "Grava e abre a agenda já com o paciente",
        _ => "Encerrar com motivo — fica no histórico do acompanhamento"
    };
}
