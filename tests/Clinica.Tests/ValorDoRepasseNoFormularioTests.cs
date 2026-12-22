using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>As frases do formulário do valor do repasse (homologação do PR 112: D214 e D225).</summary>
public class ValorDoRepasseNoFormularioTests
{
    [Theory]
    [InlineData(null, false, "Informe o valor padrão em reais e centavos (ex.: 80,00).")]
    [InlineData(null, true, "Informe o percentual padrão, maior que 0 e até 100 (ex.: 35).")]
    [InlineData("Petrobras", false, "Informe o valor de Petrobras em reais e centavos (ex.: 80,00).")]
    [InlineData("Petrobras", true, "Informe o percentual de Petrobras, maior que 0 e até 100 (ex.: 35).")]
    [InlineData("Amil, Psiquiatria", false, "Informe o valor de Amil, Psiquiatria em reais e centavos (ex.: 80,00).")]
    public void D214_a_recusa_diz_o_campo_sem_repetir_a_palavra_valor(string? deQuem, bool emPercentual, string frase)
        => ValorDoRepasseNoFormulario.Recusa(deQuem, emPercentual).Should().Be(frase);

    // ------------------------------------------------------------- D225: o que a especialidade em branco paga

    private static readonly DateOnly Dia = new(2026, 12, 22);
    private static readonly (string, string)[] Convenios = [("Amil", "Amil"), ("Petrobras", "Petrobras"), ("SulAmerica", "Sul América")];
    private const string Comeco = "Um valor por especialidade, para todos os convênios e o particular. Em branco, a consulta da especialidade segue ";

    private static RegraRepasse Regra(TipoCodigo? tipo, decimal valor, string? convenio = null, bool percentual = false) => new()
    {
        ProfissionalId = 7, TipoGuia = tipo, ConvenioCodigo = convenio, Ativa = true,
        Base = percentual ? BaseRepasse.PercentualDaReceita : BaseRepasse.ValorPorAtendimento,
        Percentual = percentual ? valor : null, ValorPorAtendimento = percentual ? null : valor
    };

    private static EspecialidadeEmBranco EmBranco(params RegraRepasse[] regras) => ValorDoRepasseNoFormulario.EmBranco(7, Dia, regras, Convenios);

    [Fact]
    public void D225_sem_excecao_a_dica_e_o_campo_dizem_o_padrao_da_consulta()
        => EmBranco(Regra(TipoCodigo.Consulta, 40m)).Should().Be(
            new EspecialidadeEmBranco(Comeco + "o valor padrão da consulta (40,00).", "segue 40,00"));

    [Fact]
    public void D225_com_excecao_a_dica_diz_cada_convenio_e_o_campo_nao_promete_um_valor_so()
        => EmBranco(Regra(TipoCodigo.Consulta, 40m), Regra(TipoCodigo.Consulta, 80m, "Petrobras"), Regra(TipoCodigo.Consulta, 65m, "Amil"),
                Regra(TipoCodigo.Consulta, 35m, "SulAmerica", percentual: true))
            .Should().Be(new EspecialidadeEmBranco(
                Comeco + "o valor padrão da consulta (40,00), menos nos convênios com valor próprio: Amil 65,00, Petrobras 80,00 e Sul América 35%.",
                "por convênio"));

    [Fact]
    public void D225_a_excecao_igual_ao_padrao_nao_vira_excecao_na_dica()
        => EmBranco(Regra(TipoCodigo.Consulta, 40m), Regra(TipoCodigo.Consulta, 40m, "Petrobras")).NoCampo.Should().Be("segue 40,00");

    [Fact]
    public void D225_so_com_excecao_a_dica_avisa_que_os_outros_ficam_sem_valor()
        => EmBranco(Regra(TipoCodigo.Consulta, 80m, "Petrobras")).Should().Be(
            new EspecialidadeEmBranco(Comeco + "os valores por convênio: Petrobras 80,00. Os outros ficam sem valor.", "por convênio"));

    [Fact]
    public void D225_sem_valor_nenhum_e_com_a_regra_de_outro_profissional_a_dica_fica_sem_numero()
    {
        var deOutro = Regra(TipoCodigo.Consulta, 99m, "Amil");
        deOutro.ProfissionalId = 8;
        EmBranco(deOutro).Should().Be(new EspecialidadeEmBranco(Comeco + "o valor padrão da consulta.", "segue a consulta"));
    }

    [Fact]
    public void D225_a_dica_diz_de_onde_vem_o_valor_quando_nao_e_da_consulta()
    {
        EmBranco(Regra(TipoCodigo.Consulta, 40m), Regra(TipoCodigo.ConsultaEspecialidade, 50m)).Aviso
            .Should().Be(Comeco + "o valor de Qualquer especialidade (50,00).");
        EmBranco(Regra(null, 30m, percentual: true)).Aviso.Should().Be(Comeco + "a regra antiga (30%).");
    }

    /// <summary>
    /// A dica pergunta à escolha da regra: o que ela diz de cada convênio é o que a conta paga, seja qual for o peso que a
    /// escolha dê à gravada antes da lista.
    /// </summary>
    [Fact]
    public void D225_a_dica_diz_o_mesmo_que_a_regra_escolhida_paga()
    {
        RegraRepasse[] regras =
        [
            Regra(TipoCodigo.Consulta, 40m), Regra(TipoCodigo.Consulta, 80m, "Petrobras"),
            Regra(TipoCodigo.ConsultaEspecialidade, 50m), Regra(TipoCodigo.ConsultaEspecialidade, 90m, "Amil")
        ];
        var dica = EmBranco(regras).Aviso;
        foreach (var (codigo, nome) in Convenios)
        {
            var paga = ContaDoPrecoERepasse.Regra(codigo, TipoCodigo.ConsultaEspecialidade, "Psiquiatria", Dia, regras, 7)!.ValorPorAtendimento!.Value;
            if (paga == 50m) dica.Should().NotContain(nome);
            else dica.Should().Contain($"{nome} {paga:N2}".Replace('.', ','));
        }
    }
}
