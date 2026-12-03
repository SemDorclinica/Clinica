using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Microsoft.Extensions.DependencyInjection;

namespace Clinica.Ui.Blazor.Hospedagem;

/// <summary>
/// As duas PERGUNTAS da regra do "Chegou" (dez/2026), para as telas do balcão não baterem na recusa do
/// serviço: a decisão é do <see cref="AgendaService"/> (a mesma que a gravação usa); aqui só se pergunta.
/// Com a chave de Configurações desligada, as duas respondem "siga" sem perguntar nada.
/// </summary>
public static class ChegadaNaTela
{
    /// <summary>
    /// Antes de o balcão concluir: falta a chegada de HOJE → diz para registrar e para; falta a de OUTRO
    /// dia → pede o motivo e registra a chegada agora (hora do relógio, motivo na auditoria).
    /// </summary>
    public static async Task<bool> GarantirAntesDeConcluirAsync(
        Func<IServiceScope> escopo, Dialogos dialogos, Notificacoes notificacoes,
        int agendamentoId, string paciente, string operador)
    {
        using var e = escopo();
        var agenda = e.ServiceProvider.GetRequiredService<AgendaService>();
        switch (await agenda.ChegadaQueFaltaAsync(agendamentoId))
        {
            case RegraDaChegada.Falta.Nada:
                return true;
            case RegraDaChegada.Falta.ChegadaDeHoje:
                notificacoes.Erro($"{paciente} ainda não tem a chegada registrada. Clique em \"Chegou\" antes de concluir a sessão.");
                return false;
            default:
                var motivo = await dialogos.PerguntarTextoAsync("Chegada não registrada no dia",
                    $"O horário de {paciente} ficou sem a chegada registrada. Por que ela está entrando só agora? O motivo fica na auditoria.");
                if (string.IsNullOrWhiteSpace(motivo)) return false;
                await agenda.RegistrarChegadaAsync(agendamentoId, operador, motivo: motivo.Trim());
                return true;
        }
    }

    /// <summary>
    /// Antes de marcar falta ou cancelar: quem JÁ CHEGOU pede o motivo. <c>Seguir</c> falso = a pessoa
    /// desistiu da pergunta (Cancelar não é resposta em branco); <c>Motivo</c> nulo = não era preciso.
    /// </summary>
    public static async Task<(bool Seguir, string? Motivo)> MotivoAoDesmarcarAsync(
        Func<IServiceScope> escopo, Dialogos dialogos, int agendamentoId, string paciente, bool falta)
    {
        bool obrigatorio;
        using (var e = escopo())
            obrigatorio = await e.ServiceProvider.GetRequiredService<AgendaService>().MotivoObrigatorioAoDesmarcarAsync(agendamentoId);
        if (!obrigatorio) return (true, null);
        var motivo = await dialogos.PerguntarTextoAsync(falta ? "Falta de quem já chegou" : "Cancelar quem já chegou",
            $"{paciente}: {RegraDaChegada.PerguntaDoMotivo}");
        return string.IsNullOrWhiteSpace(motivo) ? (false, null) : (true, motivo.Trim());
    }
}
