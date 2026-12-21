using Clinica.Application.Formatacao;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que o DETALHE DO ATENDIMENTO afirma (nov/2026): as regras da busca, que não falam de
/// guia (dez/2026), e as duas fronteiras de leitura (prontuário de fora, valor só para o financeiro).
/// A leitura do banco é executada em <c>CircuitoParticularTests</c>.
/// </summary>
public class DetalheDoAtendimentoNaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 11, 13);

    [Fact]
    public void Numero_busca_em_qualquer_data_e_nome_fica_no_periodo()
    {
        DetalheDoAtendimentoNaTela.EhBuscaPorNumero("2026-000123").Should().BeTrue();
        DetalheDoAtendimentoNaTela.EhBuscaPorNumero("#417").Should().BeTrue();
        DetalheDoAtendimentoNaTela.EhBuscaPorNumero("12").Should().BeFalse("com dois dígitos viria a clínica inteira");
        DetalheDoAtendimentoNaTela.EhBuscaPorNumero("maria 123").Should().BeFalse("com letra é nome: fica no período");
        DetalheDoAtendimentoNaTela.EhBuscaPorNumero(null).Should().BeFalse();

        DetalheDoAtendimentoNaTela.TermoDeNumero(" #417 ").Should().Be("417");
        DetalheDoAtendimentoNaTela.Normalizar("  JOÃO Conceição ").Should().Be("joao conceicao");
    }

    [Fact]
    public void O_resumo_da_busca_diz_que_vale_para_qualquer_data_e_quando_bateu_no_teto()
    {
        DetalheDoAtendimentoNaTela.ResumoDaBuscaPorNumero("417", 0, 50).Should().Contain("em nenhuma data");
        DetalheDoAtendimentoNaTela.ResumoDaBuscaPorNumero("417", 3, 50).Should().StartWith("3 atendimento(s)").And.Contain("qualquer data");
        DetalheDoAtendimentoNaTela.ResumoDaBuscaPorNumero("417", 50, 50).Should().Contain("mais dígitos");
        foreach (var n in new[] { 0, 3, 50 })
            DetalheDoAtendimentoNaTela.ResumoDaBuscaPorNumero("417", n, 50).Should().NotContainEquivalentOf("guia");
    }

    [Fact]
    public void Atendimento_sem_horario_nao_afirma_nada_sobre_o_prontuario_e_o_estornado_diz_por_que()
    {
        var a = new Atendimento
        {
            Id = 9, PacienteId = 1, Data = Hoje, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            Paciente = new Paciente { Id = 1, Nome = "Fulana de Tal", Convenio = Convenio.UnimedPadrao },
            EstornadoEm = new DateTime(2026, 11, 13, 10, 0, 0), EstornadoPor = "Ana", MotivoEstorno = "lançado em dobro"
        };
        var d = DetalheDoAtendimentoNaTela.Montar(new DadosDoDetalheDoAtendimento(a, null, [], null, [], false), true, Hoje);

        d.Numero.Should().Be("#9");
        d.Estorno.Should().Contain("ESTORNADO").And.Contain("Ana").And.Contain("lançado em dobro");
        d.OQueFoiFeito.Should().Contain(c => c.Rotulo == "Quem atendeu" && c.Valor.Contains("sem horário"));
        d.OQueFoiFeito.Should().Contain(c => c.Rotulo == "Evolução do profissional" && c.Valor.StartsWith("não se aplica"));
        d.ResumoDaCobranca.Should().StartWith("Atendimento estornado");
    }

    [Fact]
    public void Convenio_sem_receita_nao_fala_de_guia()
    {
        var a = new Atendimento
        {
            Id = 10, PacienteId = 1, Data = Hoje, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
            Paciente = new Paciente { Id = 1, Nome = "Fulana de Tal", Convenio = Convenio.UnimedPadrao },
            Codigos = [new CodigoFaturamento { Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, Status = StatusCodigo.Aberto, DataPrevistaFaturamento = Hoje }]
        };
        var d = DetalheDoAtendimentoNaTela.Montar(new DadosDoDetalheDoAtendimento(a, null, [], null, [], false), true, Hoje);

        d.ResumoDaCobranca.Should().StartWith("Nenhuma receita lançada ainda").And.NotContainEquivalentOf("guia");
    }
}
