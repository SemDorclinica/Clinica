using System.Globalization;
using Clinica.Application.Modelos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a tabela de regras ("Repasse médico") AFIRMA. A tela "Repasses" por guia recebida saiu inteira
/// em 18/12/2026 (direção: "nada se baseia por guia"), e os testes dela com ela. Sob a cultura
/// INVARIANTE de propósito — é a da prévia em Linux, e o pt-BR tem de sair fixo mesmo assim.
/// </summary>
public class RepasseNaTelaTests
{
    private static T SobInvariante<T>(Func<T> f)
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return f();
        }
        finally { CultureInfo.CurrentCulture = anterior; }
    }

    private static int _chave;

    // ==================== Tabela de regras ====================

    private static RegraRepasse Regra(decimal valor = 65m, bool ativa = true, DateOnly? de = null, DateOnly? ate = null,
        string? convenio = null, TipoCodigo? tipo = null) => new()
    {
        Id = ++_chave, ProfissionalId = 1, Profissional = new Profissional { Nome = "Dra. Helena Duarte", NomeCurto = "Dra. Helena" },
        Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor, Ativa = ativa, VigenteDe = de, VigenteAte = ate,
        ConvenioCodigo = convenio, TipoGuia = tipo
    };

    [Fact]
    public void Valor_da_regra_em_pt_BR_fixo_e_por_sessao_nunca_por_guia()
    {
        SobInvariante(() => RepasseNaTela.ValorDaRegra(Regra(65m))).Should().Be("R$ 65,00 por sessão");
        SobInvariante(() => RepasseNaTela.ValorDaRegra(new RegraRepasse { Base = BaseRepasse.PercentualDaReceita, Percentual = 37.5m }))
            .Should().Be("37,5% do valor da sessão");
        SobInvariante(() => RepasseNaTela.LinhaDe(Regra(65m), new DateOnly(2026, 12, 1)).Valor)
            .Should().Be("R$ 65,00 por sessão");
    }

    [Fact]
    public void Situacao_da_regra()
    {
        var hoje = new DateOnly(2026, 11, 20);
        RepasseNaTela.SituacaoDaRegra(Regra(), hoje).Should().Be(("Vale hoje", "sucesso"));
        RepasseNaTela.SituacaoDaRegra(Regra(ativa: false), hoje).Texto.Should().Be("Desativada");
        RepasseNaTela.SituacaoDaRegra(Regra(ate: new DateOnly(2026, 11, 30)), hoje).Texto.Should().Be("Vale hoje");
        RepasseNaTela.SituacaoDaRegra(Regra(ate: new DateOnly(2026, 11, 19)), hoje).Texto.Should().Be("Encerrada");
        RepasseNaTela.SituacaoDaRegra(Regra(de: new DateOnly(2026, 12, 1)), hoje).Should().Be(("Ainda não vale", "info"));
    }

    [Fact]
    public void Linha_da_regra_escreve_o_alcance_e_todos_quando_nao_restringe()
    {
        var hoje = new DateOnly(2026, 11, 20);
        var geral = RepasseNaTela.LinhaDe(Regra(), hoje);
        geral.Convenio.Should().Be(RepasseNaTela.TodosOsConvenios);
        geral.TipoGuia.Should().Be("Todos os tipos");
        geral.Modalidade.Should().Be("Todas");
        var amil = RepasseNaTela.LinhaDe(Regra(convenio: "Amil", tipo: TipoCodigo.Consulta), hoje);
        amil.Convenio.Should().Be("Amil");
        amil.TipoGuia.Should().Be("Consulta");
        amil.Profissional.Should().Be("Dra. Helena");
    }

    [Fact]
    public void Filtro_por_convenio_traz_tambem_a_regra_geral_do_medico()
    {
        var hoje = new DateOnly(2026, 11, 20);
        var linhas = new[]
        {
            RepasseNaTela.LinhaDe(Regra(convenio: "Amil"), hoje),
            RepasseNaTela.LinhaDe(Regra(convenio: "Petrobras"), hoje),
            RepasseNaTela.LinhaDe(Regra(), hoje),
            RepasseNaTela.LinhaDe(Regra(convenio: "Amil", ativa: false), hoje)
        };
        RepasseNaTela.Filtrar(linhas, RepasseNaTela.TodosOsProfissionais, "Amil", soVigentes: false).Should().HaveCount(3);
        RepasseNaTela.Filtrar(linhas, RepasseNaTela.TodosOsProfissionais, "Amil", soVigentes: true).Should().HaveCount(2);
        RepasseNaTela.OpcoesDeConvenio(linhas).Should().Equal(RepasseNaTela.TodosOsConvenios, "Amil", "Petrobras");
    }

    [Fact]
    public void Reajuste_diz_o_que_nao_muda()
        => SobInvariante(() => RepasseNaTela.ExplicacaoDoReajuste(Regra(65m), new DateOnly(2026, 12, 1)))
            .Should().Contain("até 30/11/2026").And.Contain("começa em 01/12/2026").And.Contain("O que já foi apurado não muda");
}
