using Clinica.Application.Modelos;
using Clinica.Domain;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>
/// A faixa "Sessões sem regra" da tela de Regras de repasse (Gestão, dez/2026). Conta o item do
/// repasse do mês que não tem regra, por médico, convênio e tipo, e a sessão uma vez por grupo.
/// </summary>
public class SessoesSemRegraTests
{
    private static readonly DateOnly Dia = new(2026, 12, 10);

    private static ItemDoRepasseDoMes Item(int atendimento, string convenio, string codigo, TipoCodigo? tipo, string? regra = null, DateOnly? dia = null)
        => new(atendimento, dia ?? Dia, "Paciente", convenio, tipo?.ToString() ?? "Particular", 100m, regra is null ? 0m : 50m,
            regra, codigo, tipo);

    private static LinhaDoRepasseDoMes Linha(int id, string nome, params ItemDoRepasseDoMes[] itens)
        => new(id, nome, itens, null);

    [Fact]
    public void Conta_so_os_itens_sem_regra_por_medico_convenio_e_tipo()
    {
        var linhas = new[]
        {
            Linha(1, "Dra. Ana",
                Item(10, "Sul América", "SULAMERICA", TipoCodigo.Consulta),
                Item(11, "Sul América", "SULAMERICA", TipoCodigo.Consulta),
                Item(12, "Amil", "AMIL", TipoCodigo.Acupuntura, regra: "Amil · acupuntura")),
            Linha(2, "Dr. Marcos", Item(20, "Petrobras", "PETROBRAS", TipoCodigo.Consulta))
        };

        var grupos = SessoesSemRegraNaTela.Agrupar(linhas);

        grupos.Should().HaveCount(2);
        var ana = grupos.Single(g => g.ProfissionalId == 1);
        ana.Convenios.Should().ContainSingle()
            .Which.Should().Be(new SessoesSemRegraDeConvenio("SULAMERICA", "Sul América", TipoCodigo.Consulta, 2, Dia),
                "a Amil tem regra e não entra; as duas sessões da Sul América são o grupo");
        grupos.Single(g => g.ProfissionalId == 2).Convenios.Should().ContainSingle()
            .Which.Sessoes.Should().Be(1);
    }

    [Fact]
    public void Medico_sem_nada_sem_regra_nao_aparece()
    {
        var grupos = SessoesSemRegraNaTela.Agrupar([
            Linha(1, "Dra. Ana", Item(10, "Amil", "AMIL", TipoCodigo.Consulta, regra: "Amil · consulta"))
        ]);

        grupos.Should().BeEmpty();
    }

    [Fact]
    public void Sessao_com_dois_codigos_do_mesmo_tipo_conta_uma_vez()
    {
        // Um atendimento com duas guias do mesmo tipo (dois itens) é UMA sessão naquele grupo.
        var grupos = SessoesSemRegraNaTela.Agrupar([
            Linha(1, "Dra. Ana",
                Item(10, "Amil", "AMIL", TipoCodigo.Acupuntura),
                Item(10, "Amil", "AMIL", TipoCodigo.Acupuntura))
        ]);

        grupos.Single().Convenios.Single().Sessoes.Should().Be(1);
    }

    [Fact]
    public void Sessao_com_tipos_diferentes_conta_em_cada_grupo()
    {
        var grupos = SessoesSemRegraNaTela.Agrupar([
            Linha(1, "Dra. Ana",
                Item(10, "Amil", "AMIL", TipoCodigo.Consulta),
                Item(10, "Amil", "AMIL", TipoCodigo.Preventivo))
        ]);

        grupos.Single().Convenios.Should().HaveCount(2);
        grupos.Single().Convenios.Should().OnlyContain(c => c.Sessoes == 1);
    }

    [Fact]
    public void Particular_sem_tipo_entra_com_o_codigo_do_particular()
    {
        var grupos = SessoesSemRegraNaTela.Agrupar([
            Linha(1, "Dra. Ana", Item(10, "Particular", "PARTICULAR", null))
        ]);

        var c = grupos.Single().Convenios.Single();
        c.Tipo.Should().BeNull();
        c.ConvenioCodigo.Should().Be("PARTICULAR");
    }

    [Fact]
    public void D83_o_grupo_guarda_o_dia_da_primeira_sessao_sem_regra()
    {
        // O atalho começa a vigência nesse dia: a sessão com regra (dia 2) não puxa o início para trás.
        var grupos = SessoesSemRegraNaTela.Agrupar([
            Linha(1, "Dra. Ana",
                Item(10, "Amil", "AMIL", TipoCodigo.Consulta, dia: new DateOnly(2026, 12, 18)),
                Item(11, "Amil", "AMIL", TipoCodigo.Consulta, dia: new DateOnly(2026, 12, 4)),
                Item(12, "Amil", "AMIL", TipoCodigo.Consulta, regra: "Amil · consulta", dia: new DateOnly(2026, 12, 2)))
        ]);

        grupos.Single().Convenios.Single().PrimeiraSessao.Should().Be(new DateOnly(2026, 12, 4));
    }

    [Fact]
    public void Rotulo_nao_fala_de_guia_e_pluraliza_pelas_sessoes()
    {
        SessoesSemRegraNaTela.Rotulo(new SessoesSemRegraDeConvenio("SULAMERICA", "Sul América", TipoCodigo.Consulta, 2, Dia))
            .Should().Be("Sul América · Consulta (2 sessões)");
        SessoesSemRegraNaTela.Rotulo(new SessoesSemRegraDeConvenio("AMIL", "Amil", null, 1, Dia))
            .Should().Be("Amil (1 sessão)");
    }
}
