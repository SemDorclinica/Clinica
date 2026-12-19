using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D85 (homologação 19/12/2026, caso F10.6): "Confirmou" clicado numa sessão sem aviso enviado deixava a linha com
/// "WhatsApp enviado". O serviço copia a hora da resposta no EnviadoEm e o Canal fica no padrão (WhatsApp); o aviso
/// de verdade grava quem enviou. A linha agora diz que a resposta entrou sem aviso, sem citar canal.
/// </summary>
public class ConfirmouSemAvisoTests
{
    private static readonly DateOnly Dia = new(2026, 12, 24);

    private static ContatoCampanha Contato(DateTime? enviado, string? enviadoPor, DateTime? respondido) => new()
    {
        Id = 1, PacienteId = 1, Status = StatusContato.Respondido, Canal = CanalContato.WhatsApp,
        EnviadoEm = enviado, EnviadoPor = enviadoPor, RespondidoEm = respondido,
        Comentario = null,
        Paciente = new Paciente { Id = 1, Nome = "Paciente Fictícia" },
        AgendamentoId = 10,
        Agendamento = new Agendamento { Id = 10, DataHora = Dia.ToDateTime(new TimeOnly(9, 0)), ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples }
    };

    [Fact]
    public void Confirmou_sem_aviso_nao_diz_WhatsApp_enviado()
    {
        var agora = new DateTime(2026, 12, 19, 3, 18, 0);
        // O que o CampanhaService.Responder grava quando nada foi avisado: EnviadoEm = RespondidoEm, sem quem enviou.
        ConfirmacoesNaTela.Linha(Contato(agora, null, agora), Dia).Aviso.Should().Be(ConfirmacoesNaTela.RespostaSemAviso);
    }

    [Fact]
    public void Confirmou_depois_do_aviso_segue_dizendo_o_canal()
    {
        var avisado = new DateTime(2026, 12, 19, 3, 0, 0);
        ConfirmacoesNaTela.Linha(Contato(avisado, "hml.recepcionista", avisado.AddMinutes(18)), Dia).Aviso
            .Should().Be(RodadaDeConfirmacao.Canal(CanalContato.WhatsApp));
    }
}
