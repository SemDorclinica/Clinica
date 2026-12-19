using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261219;

/// <summary>
/// D105 (F11.6): no registro de infusão com orientação externa, a sessão aparecia "10:00 · sessão #332 ·", sem o
/// nome, e escolhê-la limpava o médico sem aviso: o médico da sessão é quem registra e não está na lista de quem valida.
/// </summary>
public sealed class SessaoDaInfusaoExternaDizDeQuemETests
{
    private static readonly Profissional Gerente = new() { Id = 10, Nome = "TESTE 108 Dr. Médico Gerente" };
    private static readonly Profissional DraTeste = new() { Id = 20, Nome = "Dra. Teste HML" };

    [Fact]
    public void A_sessao_mostra_o_nome_do_profissional_e_sem_nome_nao_deixa_o_ponto_pendurado()
    {
        var quando = new DateTime(2026, 12, 19, 10, 0, 0);
        InfusaoExternaNaTela.RotuloDaSessao(quando, 332, Gerente.Rotulo).Should().Be("10:00 · sessão #332 · TESTE 108 Dr. Médico Gerente");
        InfusaoExternaNaTela.RotuloDaSessao(quando, 332, null).Should().Be("10:00 · sessão #332");
    }

    [Fact]
    public void Escolher_a_propria_sessao_mantem_o_medico_escolhido_e_diz_por_que()
    {
        var medicos = new[] { DraTeste };
        var propria = new OpcaoSessaoInfusao(332, Gerente.Id, "10:00 · sessão #332 · TESTE 108 Dr. Médico Gerente");

        var (medico, aviso) = InfusaoExternaNaTela.MedicoDaSessao(propria, medicos, DraTeste, Gerente.Id);

        medico.Should().BeSameAs(DraTeste);
        aviso.Should().Be(InfusaoExternaNaTela.SessaoDeQuemRegistra);
        aviso.Should().Contain("quem registra não valida o próprio registro");
        // A sessão de um médico da lista continua trazendo esse médico, calada.
        InfusaoExternaNaTela.MedicoDaSessao(new(333, DraTeste.Id, "x"), medicos, null, Gerente.Id).Should().Be((DraTeste, (string?)null));
        // O registro avulso não mexe no médico.
        InfusaoExternaNaTela.MedicoDaSessao(new(null, null, "Registro avulso do paciente"), medicos, DraTeste, Gerente.Id).Should().Be((DraTeste, (string?)null));
    }
}
