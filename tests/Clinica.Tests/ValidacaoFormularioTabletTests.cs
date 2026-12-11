using Clinica.Application.Tablet;
using Clinica.Domain.Entities;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação dez/2026, Clínico A1: o portal devolvia "Confira os dados informados." para
/// problema sem descrição, exame vazio, cancelamento sem motivo e evolução vazia ou EVA 11.
/// A mensagem só chega à pessoa quando a exceção é marcada como pública.
/// </summary>
public class ValidacaoFormularioTabletTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 8);

    private static string Publica(Action acao)
    {
        var erro = Assert.Throws<InvalidOperationException>(acao);
        Assert.True(ErroFormularioTablet.EhPublico(erro));
        return erro.Message;
    }

    [Theory] // R1-A4/R1-A8(f), homologação 11/12/2026: o posto emitiu atestado de 400 dias
    [InlineData(400)]
    [InlineData(366)]
    [InlineData(0)]
    [InlineData(-3)]
    public void Atestado_fora_de_1_a_365_dias_diz_o_limite(int dias)
    {
        Assert.Equal("Os dias de afastamento vão de 1 a 365.", Publica(() => ValidacaoFormularioTablet.Atestado(dias)));
    }

    [Fact]
    public void Atestado_dentro_do_limite_passa_e_sem_dias_pede_os_dias()
    {
        ValidacaoFormularioTablet.Atestado(1);
        ValidacaoFormularioTablet.Atestado(365);
        Assert.Contains("dias de afastamento", Publica(() => ValidacaoFormularioTablet.Atestado(null)));
    }

    [Fact]
    public void Problema_sem_descricao_ou_com_inicio_futuro_diz_o_campo()
    {
        Assert.Contains("Descreva o problema", Publica(() => ValidacaoFormularioTablet.Problema(" ", null, Hoje)));
        Assert.Contains("data futura", Publica(() => ValidacaoFormularioTablet.Problema("Dor lombar fictícia", Hoje.AddDays(1), Hoje)));
        ValidacaoFormularioTablet.Problema("Dor lombar fictícia", Hoje, Hoje);
    }

    [Fact]
    public void Exame_vazio_ou_futuro_diz_o_campo()
    {
        Assert.Contains("nome", Publica(() => ValidacaoFormularioTablet.Exame("", "1", Hoje, Hoje)));
        Assert.Contains("resultado", Publica(() => ValidacaoFormularioTablet.Exame("Hemograma", " ", Hoje, Hoje)));
        Assert.Contains("futura", Publica(() => ValidacaoFormularioTablet.Exame("Hemograma", "Normal", Hoje.AddDays(1), Hoje)));
        Assert.Contains("ano", Publica(() => ValidacaoFormularioTablet.Exame("Hemograma", "Normal", new(1800, 1, 1), Hoje)));
        ValidacaoFormularioTablet.Exame("Hemograma", "Normal", Hoje, Hoje);
    }

    [Fact]
    public void Cancelar_rascunho_sem_motivo_pede_o_motivo()
    {
        Assert.Contains("por que", Publica(() => ValidacaoFormularioTablet.MotivoCancelamento("  ")));
        ValidacaoFormularioTablet.MotivoCancelamento("Prescrição feita no paciente errado");
    }

    [Fact]
    public void Evolucao_vazia_ou_EVA_fora_da_escala_diz_o_que_falta()
    {
        Assert.Contains("0 a 10", Publica(() => ValidacaoFormularioTablet.EvolucaoClinica(new Evolucao { EvaAntes = 11, TextoEvolucao = "x" }, null)));
        Assert.Contains("ao menos", Publica(() => ValidacaoFormularioTablet.EvolucaoClinica(new Evolucao(), null)));
        Assert.Contains("ao menos", Publica(() => ValidacaoFormularioTablet.EvolucaoClinica(new Evolucao(), new MapaClinicoTablet([], " "))));
        // O mapa sozinho é registro (como no ProntuarioService).
        ValidacaoFormularioTablet.EvolucaoClinica(new Evolucao(), new MapaClinicoTablet([], "Pontos fictícios"));
        ValidacaoFormularioTablet.EvolucaoClinica(new Evolucao { EvaAntes = 7, EvaDepois = 3 }, null);
    }
}

/// <summary>Clínico A4: documento substituído e cancelado têm rótulos diferentes no histórico.</summary>
public class SituacaoDocumentoTabletTests
{
    [Theory]
    [InlineData("Substituído pela nova versão 2026/0033.", SituacaoDocumentoTablet.Substituido)]
    [InlineData("Substituído pelo documento 2026/0033: dose fictícia", SituacaoDocumentoTablet.Substituido)]
    [InlineData("Emitido no paciente errado", SituacaoDocumentoTablet.Cancelado)]
    [InlineData(null, SituacaoDocumentoTablet.Cancelado)]
    public void Rotulo_segue_o_motivo(string? motivo, string esperado)
        => Assert.Equal(esperado, SituacaoDocumentoTablet.DoCancelamento(motivo));
}

/// <summary>Clínico A3: volume total da diluição única com número positivo; vazio continua aceito.</summary>
public class VolumeTotalInfusaoTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("250 mL", true)]
    [InlineData("completar 500 mL", true)]
    [InlineData("-5", false)]
    [InlineData("- 5 mL", false)]
    [InlineData("abc", false)]
    // Homologação 11/12/2026: R2-A1/R2-A2 (volume 0) e R1-A5 (99999 = 100 litros).
    [InlineData("0", false)]
    [InlineData("0 mL", false)]
    [InlineData("99999", false)]
    [InlineData("1 L", true)]
    [InlineData("1,5 litro", true)]
    [InlineData("10 L", false)]
    public void Volume_total_precisa_de_numero_positivo(string? volume, bool valido)
        => Assert.Equal(valido, Clinica.Application.Servicos.PrescricaoInternaService.VolumeTotalValido(volume));

    [Theory]
    [InlineData(null, true)]
    [InlineData("1 ampola", true)]
    [InlineData("500 mg", true)]
    [InlineData("conforme bula", true)]
    [InlineData("-3 ampolas", false)]
    [InlineData("0 mg", false)]
    public void Dose_nao_e_negativa_nem_zero(string? dose, bool valida)
        => Assert.Equal(valida, Clinica.Application.Servicos.PrescricaoInternaService.DoseValida(dose));

    [Theory]
    [InlineData(null, true)]
    [InlineData("q.s.p.", true)]
    [InlineData("250 mL", true)]
    [InlineData("0", false)]
    [InlineData("99999 mL", false)]
    [InlineData("-10 mL", false)]
    public void Volume_do_item_sem_numero_passa_e_com_numero_tem_limite(string? volume, bool valido)
        => Assert.Equal(valido, Clinica.Application.Servicos.PrescricaoInternaService.VolumeDoItemValido(volume));

    [Theory]
    [InlineData(null, true)]
    [InlineData("bolus", true)]
    [InlineData("30 min", true)]
    [InlineData("2 h", true)]
    [InlineData("24 horas", true)]
    [InlineData("999 horas", false)]
    [InlineData("2000 min", false)]
    [InlineData("-1 h", false)]
    public void Tempo_de_infusao_ate_24_horas(string? tempo, bool valido)
        => Assert.Equal(valido, Clinica.Application.Servicos.PrescricaoInternaService.TempoDeInfusaoValido(tempo));
}
