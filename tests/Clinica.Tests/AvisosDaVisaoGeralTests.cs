using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Os avisos POR LINHA da Visão geral da agenda (dez/2026, o dono: "Preciso que apareça!") — o vencido e o casal,
/// com a MESMA regra da Agenda do dia (AvisosDeVencido e CasalNaAgenda). Dados todos fictícios.
/// </summary>
public class AvisosDaVisaoGeralTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 8);

    private static Agendamento Horario(int id, int pacienteId, string nome, StatusAgendamento status = StatusAgendamento.Agendado,
        string? casal = null, bool? titular = null, DateOnly? dia = null)
        => new()
        {
            Id = id, PacienteId = pacienteId, DataHora = (dia ?? Hoje).ToDateTime(new TimeOnly(9, 0)), DuracaoMinutos = 30,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples, Status = status,
            CasalId = casal, CasalTitular = titular, Paciente = new Paciente { Id = pacienteId, Nome = nome }
        };

    private static PendenciaCodigo Guia(int pacienteId, DateOnly prevista, int codigoId = 1)
        => new(codigoId, pacienteId, "Paciente Fictício", Convenio.UnimedIntercambio, default, OrdemCodigo.Segundo,
            prevista, default, Hoje.DayNumber - prevista.DayNumber, NivelUrgencia.Vermelho, null);

    [Fact]
    public void A_linha_com_guia_vencida_leva_o_selo_neon_e_a_marca_da_linha()
    {
        var horarios = new[] { Horario(1, 7, "Paciente Ficticio Um"), Horario(2, 8, "Paciente Ficticio Dois") };
        var v = AvisosDeVencido.Montar(horarios, [Guia(7, Hoje.AddDays(-12))], new Dictionary<int, StatusConsultaPaciente>(), 10, Hoje);

        var avisos = AvisosDaVisaoGeral.PorHorario(horarios, v);

        var um = AvisosDaVisaoGeral.Da(avisos, 1);
        um.Vencido.Should().BeTrue();
        um.SelosDeVencido.Should().ContainSingle().Which.Texto.Should().Be("Guia vencida · 12 dias");
        // O MESMO selo da Agenda do dia — não uma segunda regra.
        um.SelosDeVencido.Should().Equal(AvisosDeVencido.Selos(v.Do(1), 10));
        AvisosDaVisaoGeral.Da(avisos, 2).Should().Be(AvisosDaLinhaOcupacao.Nenhum);
    }

    [Theory]
    [InlineData(StatusAgendamento.Cancelado)]
    [InlineData(StatusAgendamento.Faltou)]
    public void Linha_cancelada_ou_falta_nao_e_vencida_mas_continua_dizendo_que_e_do_casal(StatusAgendamento status)
    {
        var horarios = new[]
        {
            Horario(1, 7, "HML Ana Ficticia", status, casal: "c1", titular: true),
            Horario(2, 8, "HML Beto Ficticio", casal: "c1", titular: false)
        };
        var v = AvisosDeVencido.Montar(horarios, [Guia(7, Hoje.AddDays(-30))], null, 10, Hoje);

        var titular = AvisosDaVisaoGeral.Da(AvisosDaVisaoGeral.PorHorario(horarios, v), 1);

        titular.Vencido.Should().BeFalse();
        titular.SelosDeVencido.Should().BeEmpty();
        titular.SeloDoCasal.Should().Be("Casal com HML Beto");
    }

    [Fact]
    public void As_duas_linhas_do_casal_dizem_com_quem_e_onde_fica_o_pagamento()
    {
        var horarios = new[]
        {
            Horario(1, 7, "Talita Ficticia Prado", casal: "c1", titular: true),
            Horario(2, 8, "Marcos Ficticio Lima", casal: "c1", titular: false),
            Horario(3, 9, "Sozinha Ficticia")
        };

        var avisos = AvisosDaVisaoGeral.PorHorario(horarios, VencidosDosHorarios.Nenhum);

        avisos[1].SeloDoCasal.Should().Be("Casal com Marcos");
        avisos[1].DicaDoCasal.Should().EndWith("O pagamento do casal fica neste horário.");
        avisos[2].SeloDoCasal.Should().Be("Casal com Talita");
        avisos[2].DicaDoCasal.Should().EndWith("fica no horário de Talita.");
        avisos.Should().NotContainKey(3);
    }

    [Fact]
    public void O_recorte_deixa_a_faixa_contar_so_o_dia_mesmo_lendo_o_periodo_inteiro()
    {
        var hoje = Horario(1, 7, "Paciente Ficticio Hoje");
        var amanha = Horario(2, 8, "Paciente Ficticio Amanha", dia: Hoje.AddDays(1));
        var v = AvisosDeVencido.Montar([hoje, amanha], [Guia(7, Hoje.AddDays(-20), 1), Guia(8, Hoje.AddDays(-20), 2)], null, 10, Hoje);

        var doDia = AvisosDaVisaoGeral.Recorte(v, [1]);

        v.HorariosVencidos.Should().Be(2);
        doDia.HorariosVencidos.Should().Be(1);
        doDia.Do(2).Should().BeNull();
        doDia.PrazoGuiaDias.Should().Be(10);
        doDia.NaoVerificado.Should().Be(v.NaoVerificado);
    }
}
