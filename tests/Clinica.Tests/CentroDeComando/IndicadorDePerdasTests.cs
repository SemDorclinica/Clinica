using Clinica.Application.CentroDeComando;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;

namespace Clinica.Tests.CentroDeComando;

/// <summary>Indicador de perdas da agenda: cancelados, faltas, encaixes e oportunidade não recuperada. Dados fictícios.</summary>
public class IndicadorDePerdasTests
{
    private static readonly IndicadorDePerdasService Servico = new();
    private static readonly PagadorInformado Amil = new(TipoPagador.Convenio, Convenio.Amil, "AMIL", "Amil");

    private static HorarioDaAgenda H(int id, string quando, StatusAgendamento status = StatusAgendamento.Agendado, int? prof = 10,
        bool encaixe = false, int? remarcadoPara = null, PagadorInformado? pag = null, int paciente = 1) =>
        new(id, paciente, DateTime.Parse(quando), status, ModalidadeAtendimento.AcupunturaSimples, pag ?? PagadorInformado.Particular,
            ProfissionalId: prof, Encaixe: encaixe, RemarcadoParaId: remarcadoPara);

    private static LeituraDaAgenda L(params HorarioDaAgenda[] horarios) =>
        new(horarios, [], [new PrecoParticularVigente(1, 180m, new DateOnly(2026, 1, 1))], [new PrecoConvenioVigente(1, "AMIL", TipoCodigo.Acupuntura, 70m, new DateOnly(2026, 1, 1))]);

    [Fact]
    public void Conta_cancelados_e_faltas_com_o_valor_da_vaga()
    {
        var r = Servico.Calcular(L(H(1, "2026-12-03 09:00", StatusAgendamento.Cancelado), H(2, "2026-12-04 09:00", StatusAgendamento.Faltou, pag: Amil),
            H(3, "2026-12-05 09:00")), 2026, 12);

        r.Cancelados.Should().Be(1);
        r.Faltas.Should().Be(1);
        r.ValorPerdidoFirme.Should().Be(250m);
        r.OportunidadeNaoRecuperadaFirme.Should().Be(250m);
        r.PorConvenio.Select(a => a.Chave).Should().Equal("Amil", "Particular");
    }

    [Fact]
    public void Encaixe_do_mesmo_profissional_no_mesmo_dia_recupera_uma_vaga()
    {
        var r = Servico.Calcular(L(
            H(1, "2026-12-03 09:00", StatusAgendamento.Cancelado),
            H(2, "2026-12-03 10:00", StatusAgendamento.Faltou),
            H(3, "2026-12-03 15:00", encaixe: true, paciente: 9),
            H(4, "2026-12-03 16:00", encaixe: true, prof: 11, paciente: 8),  // outro profissional: não recupera
            H(5, "2026-12-04 09:00", encaixe: true, paciente: 7)), 2026, 12); // outro dia: não recupera

        r.RecuperadasComEncaixe.Should().Be(1);
        r.Perdas.Single(p => p.AgendamentoId == 1).RecuperadaPorEncaixeId.Should().Be(3, "o primeiro horário perdido leva o encaixe");
        r.NaoRecuperadas.Should().Be(1);
        r.OportunidadeNaoRecuperadaFirme.Should().Be(180m);
        r.ValorPerdidoFirme.Should().Be(360m);
    }

    [Fact]
    public void Encaixe_cancelado_nao_recupera_e_vaga_sem_profissional_fica_nao_recuperada()
    {
        var r = Servico.Calcular(L(
            H(1, "2026-12-03 09:00", StatusAgendamento.Cancelado, prof: null),
            H(2, "2026-12-03 10:00", StatusAgendamento.Faltou),
            H(3, "2026-12-03 15:00", StatusAgendamento.Cancelado, encaixe: true, paciente: 9)), 2026, 12);

        r.RecuperadasComEncaixe.Should().Be(0);
        r.Cancelados.Should().Be(2, "o encaixe cancelado também é vaga perdida");
        r.PorProfissional.Select(a => a.Chave).Should().Contain(PrevisaoPelaAgendaService.SemProfissional);
    }

    [Fact]
    public void Remarcacao_nunca_conta_como_perda()
    {
        // Fluxo normal: o mesmo horário muda de data e continua Agendado.
        var movido = Servico.Calcular(L(H(1, "2027-01-12 09:00")), 2026, 12);
        movido.Perdas.Should().BeEmpty();

        // Fluxo que cancela e cria outro horário: o cancelado aponta para o destino ativo.
        var recriado = Servico.Calcular(L(H(1, "2026-12-10 09:00", StatusAgendamento.Cancelado, remarcadoPara: 2), H(2, "2027-01-05 09:00")), 2026, 12);
        recriado.Perdas.Should().BeEmpty();
        recriado.Remarcacoes.Should().Be(1);
    }

    [Fact]
    public void Remarcacao_cujo_destino_tambem_caiu_volta_a_ser_perda()
    {
        var r = Servico.Calcular(L(H(1, "2026-12-10 09:00", StatusAgendamento.Cancelado, remarcadoPara: 2),
            H(2, "2026-12-20 09:00", StatusAgendamento.Cancelado)), 2026, 12);

        r.Remarcacoes.Should().Be(0);
        r.Cancelados.Should().Be(2);
    }

    [Fact]
    public void Vaga_sem_preco_nao_vira_zero_e_vai_para_sem_valor_completo()
    {
        var leitura = new LeituraDaAgenda([H(1, "2026-12-03 09:00", StatusAgendamento.Faltou)], [], [], []);

        var r = Servico.Calcular(leitura, 2026, 12);

        r.Faltas.Should().Be(1);
        r.ValorPerdidoFirme.Should().Be(0m);
        r.PerdasSemValorCompleto.Should().Be(1);
        r.Perdas.Single().Valor.Confianca.Should().Be(Confianca.Pendente);
    }
}
