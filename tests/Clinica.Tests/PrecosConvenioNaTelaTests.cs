using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a tela TABELA DE PREÇO POR CONVÊNIO afirma (Blazor desde out/2026, etapa 6) — antes no
/// <c>PrecosConvenioViewModel</c> e no <c>PrecoEdicaoViewModel</c> do WPF.
/// </summary>
public class PrecosConvenioNaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 18);

    private static LinhaDePrecoConvenio Linha(string convenio, bool valendo, int id = 1)
        => new(id, convenio, "Acupuntura", "R$ 145,00", "sem prazo", valendo, valendo ? "valendo agora" : "inativo");

    [Fact]
    public void Aviso_do_complemento_da_eletro_usa_o_preco_da_acupuntura_do_convenio_e_o_106_33_so_sem_preco()
    {
        var comPreco = PrecosConvenioNaTela.AvisoDoComplementoDaEletro("UnimedPadrao", 120.00m);
        comPreco.Should().Contain("230,00").And.Contain("120,00").And.NotContain("106,33").And.NotContain("243,67");

        foreach (var semPreco in new decimal?[] { null, 0m })
            PrecosConvenioNaTela.AvisoDoComplementoDaEletro("UnimedPadrao", semPreco).Should().NotContainAny("243,67", "106,33", "R$");
    }

    [Fact]
    public void D125_o_complemento_usa_a_sessao_com_eletro_deste_convenio_e_sem_ela_da_so_a_regra()
    {
        // A Unimed continua dando 243,67.
        PrecosConvenioNaTela.AvisoDoComplementoDaEletro("UnimedPadrao", 106.33m).Should().Contain("243,67").And.Contain("350,00");

        // Outro convênio: o sistema não tem a sessão com eletro dele — nada do número da Unimed.
        PrecosConvenioNaTela.AvisoDoComplementoDaEletro("Petrobras", 120.00m).Should().NotContainAny("R$", "350,00", "230,00");

        PrecosConvenioNaTela.AvisoDoComplementoDaEletro("UnimedIntercambio", 120.00m).Should().NotContain("R$");

        // Acupuntura acima da sessão: nunca um complemento negativo.
        PrecosConvenioNaTela.AvisoDoComplementoDaEletro("UnimedPadrao", 380.00m).Should().NotContainAny("R$", "-");
    }

    [Fact]
    public void D212_cada_aviso_do_complemento_diz_o_que_falta_de_verdade()
    {
        const string cadastre = "Cadastre primeiro o preço da acupuntura";
        const string nunca = "Nunca cadastre aqui o valor da sessão inteira.";

        // Sem a acupuntura na tabela, é ela que falta, em qualquer convênio.
        foreach (var convenio in new[] { "Petrobras", "UnimedPadrao" })
            foreach (var semPreco in new decimal?[] { null, 0m })
                PrecosConvenioNaTela.AvisoDoComplementoDaEletro(convenio, semPreco).Should().Contain(cadastre).And.EndWith(nunca);

        // Com ela cadastrada, o que falta é o valor da sessão com eletro deste convênio.
        foreach (var convenio in new[] { "Petrobras", "UnimedIntercambio" })
            PrecosConvenioNaTela.AvisoDoComplementoDaEletro(convenio, 120.00m).Should()
                .NotContain(cadastre).And.Contain("não tem o valor da sessão com eletro deste convênio").And.EndWith(nunca);

        // A acupuntura que já alcança a sessão pede conferência, não cadastro.
        foreach (var acupuntura in new[] { 350.00m, 380.00m })
            PrecosConvenioNaTela.AvisoDoComplementoDaEletro("UnimedPadrao", acupuntura).Should()
                .NotContain(cadastre).And.Contain("confira o preço da acupuntura").And.EndWith(nunca);
    }

    [Fact]
    public void Linha_escreve_o_rotulo_do_enum_e_o_valor_em_pt_BR()
    {
        var p = new PrecoConvenio
        {
            Id = 7, ConvenioCodigo = "Amil", Tipo = TipoCodigo.ConsultaEspecialidade,
            Especialidade = Especialidade.ClinicaDaDor, Valor = 1250.5m, VigenteDe = new DateOnly(2026, 1, 1)
        };
        var l = PrecosConvenioNaTela.LinhaDe(p, Hoje);
        l.PrecoId.Should().Be(7);
        l.Convenio.Should().Be(CatalogoConvenios.Nome("Amil"));
        l.Descricao.Should().NotContain("ConsultaEspecialidade").And.NotContain("ClinicaDaDor");
        l.Descricao.Should().Contain("(Clínica da dor)");
        l.Valor.Should().Be("R$ 1.250,50");
        l.Vigencia.Should().Be("desde 01/01/2026");
        l.ValendoAgora.Should().BeTrue();
        l.Situacao.Should().Be("valendo agora");
    }

    [Fact]
    public void Situacao_diz_por_que_o_preco_esta_fora_de_vigencia()
    {
        PrecosConvenioNaTela.Situacao(new PrecoConvenio { Ativo = false }, Hoje).Should().Be("inativo");
        PrecosConvenioNaTela.Situacao(new PrecoConvenio { VigenteDe = Hoje.AddDays(1) }, Hoje).Should().Be("ainda não vale");
        PrecosConvenioNaTela.Situacao(new PrecoConvenio { VigenteAte = Hoje.AddDays(-1) }, Hoje).Should().Be("vigência encerrada");
        PrecosConvenioNaTela.Situacao(new PrecoConvenio { VigenteDe = Hoje, VigenteAte = Hoje }, Hoje).Should().Be("valendo agora");
        // Inativo vence a data: o preço desligado não "ainda vai valer".
        PrecosConvenioNaTela.Situacao(new PrecoConvenio { Ativo = false, VigenteDe = Hoje.AddDays(9) }, Hoje).Should().Be("inativo");
    }

    [Fact]
    public void Opcoes_so_trazem_operadoras_com_preco_em_ordem_e_comecam_por_todos()
    {
        var opcoes = PrecosConvenioNaTela.OpcoesDeConvenio([Linha("Unimed", true), Linha("Amil", false), Linha("Unimed", false)]);
        opcoes.Should().Equal(PrecosConvenioNaTela.TodosConvenios, "Amil", "Unimed");
    }

    [Fact]
    public void Atualizar_preserva_a_escolha_que_ainda_existe()
    {
        var opcoes = new[] { PrecosConvenioNaTela.TodosConvenios, "Amil" };
        PrecosConvenioNaTela.ManterEscolha("Amil", opcoes).Should().Be("Amil");
        PrecosConvenioNaTela.ManterEscolha("Unimed", opcoes).Should().Be(PrecosConvenioNaTela.TodosConvenios);
        PrecosConvenioNaTela.ManterEscolha(null, opcoes).Should().Be(PrecosConvenioNaTela.TodosConvenios);
    }

    [Fact]
    public void Filtro_por_convenio_e_por_vigencia()
    {
        var todas = new[] { Linha("Amil", true, 1), Linha("Amil", false, 2), Linha("Unimed", true, 3) };
        PrecosConvenioNaTela.Filtrar(todas, PrecosConvenioNaTela.TodosConvenios, false).Should().HaveCount(3);
        PrecosConvenioNaTela.Filtrar(todas, "Amil", false).Select(l => l.PrecoId).Should().Equal(1, 2);
        PrecosConvenioNaTela.Filtrar(todas, null, true).Select(l => l.PrecoId).Should().Equal(1, 3);
        PrecosConvenioNaTela.Filtrar(todas, "Amil", true).Select(l => l.PrecoId).Should().Equal(1);
        PrecosConvenioNaTela.FiltroAtivo(PrecosConvenioNaTela.TodosConvenios, false).Should().BeFalse();
        PrecosConvenioNaTela.FiltroAtivo("Amil", false).Should().BeTrue();
        PrecosConvenioNaTela.FiltroAtivo(null, true).Should().BeTrue();
    }

    [Fact]
    public void Resumo_diz_que_esta_filtrado_e_conta_o_valendo_hoje_do_total()
    {
        var todas = new[] { Linha("Amil", true, 1), Linha("Amil", false, 2), Linha("Unimed", true, 3) };
        PrecosConvenioNaTela.Resumo(todas, 3, false).Should().Be("3 preço(s) cadastrado(s) · 2 valendo hoje.");
        PrecosConvenioNaTela.Resumo(todas, 1, true).Should().Be("1 de 3 preço(s) no filtro · 2 valendo hoje no total.");
        PrecosConvenioNaTela.Resumo([], 0, false).Should().StartWith("Nenhum preço cadastrado");
    }

    [Fact]
    public void Vazio_separa_sem_tabela_de_nada_bate_com_o_filtro()
    {
        PrecosConvenioNaTela.Vazio(false).Should().Be(PrecosConvenioNaTela.VazioSemTabela);
        PrecosConvenioNaTela.Vazio(true).Should().Be(PrecosConvenioNaTela.VazioComFiltro);
        PrecosConvenioNaTela.Concluido(true).Should().Be(PrecosConvenioNaTela.Cadastrado);
        PrecosConvenioNaTela.Concluido(false).Should().Be(PrecosConvenioNaTela.Atualizado);
    }

    [Fact]
    public void Pergunta_de_excluir_nomeia_a_linha_e_manda_encerrar_pela_vigencia()
    {
        var p = PrecosConvenioNaTela.PerguntaDeExcluir(Linha("Amil", true));
        p.Should().StartWith("Apagar o preço de Amil (Acupuntura)?");
        p.Should().Contain("ENCERRAR pela vigência");
    }

    [Fact]
    public void Formulario_confere_na_ordem_do_WPF_e_le_o_valor_pela_mesma_leitura()
    {
        PrecosConvenioNaTela.Conferir(null, "145", out _, out var e1).Should().BeFalse();
        e1.Should().Be("Escolha o convênio.");
        PrecosConvenioNaTela.Conferir("Amil", "", out _, out var e2).Should().BeFalse();
        e2.Should().Contain("145,00");
        PrecosConvenioNaTela.Conferir("Amil", "0", out _, out _).Should().BeFalse("preço zero é não ter tabela");
        PrecosConvenioNaTela.Conferir("Amil", "abc", out _, out _).Should().BeFalse();

        PrecosConvenioNaTela.Conferir("Amil", "1.250,00", out var v1, out var ok).Should().BeTrue();
        v1.Should().Be(1250m);
        ok.Should().BeNull();
        PrecosConvenioNaTela.Conferir("Amil", "R$ 62,5", out var v2, out _).Should().BeTrue();
        v2.Should().Be(62.5m);
    }

    [Fact]
    public void Valor_volta_ao_campo_em_pt_BR()
    {
        PrecosConvenioNaTela.ParaCampo(145m).Should().Be("145");
        PrecosConvenioNaTela.ParaCampo(62.5m).Should().Be("62,5");
    }

    [Fact]
    public void Formulario_oferece_os_ativos_e_o_convenio_desligado_do_proprio_preco()
    {
        var catalogo = new[]
        {
            new ConvenioCadastro { Codigo = "Amil", Nome = "Amil", Ativo = true },
            new ConvenioCadastro { Codigo = "Velha", Nome = "Velha Saúde", Ativo = false },
        };
        PrecosConvenioNaTela.ConveniosDoFormulario(catalogo, null).Select(c => c.Codigo).Should().Equal("Amil");
        PrecosConvenioNaTela.ConveniosDoFormulario(catalogo, "velha").Select(c => c.Codigo).Should().Equal("Amil", "Velha");
    }

    [Fact]
    public void D127_o_preco_novo_lista_so_convenio_que_gera_guia_e_a_regra_de_repasse_segue_com_o_particular()
    {
        var catalogo = new[]
        {
            new ConvenioCadastro { Codigo = "Amil", Nome = "Amil", Ativo = true },
            ConvenioCadastro.Particular(),
            ConvenioCadastro.ADefinir(),
        };

        PrecosConvenioNaTela.ConveniosDoFormulario(catalogo, null, soQuemGeraGuia: true).Select(c => c.Codigo).Should().Equal("Amil");
        // O Editar de um preço antigo do convênio sem guia abre com o convênio dele, para encerrar a vigência.
        PrecosConvenioNaTela.ConveniosDoFormulario(catalogo, "ADefinir", soQuemGeraGuia: true).Select(c => c.Codigo)
            .Should().Equal("Amil", "ADefinir");
        // A Regra de repasse continua oferecendo o Particular.
        PrecosConvenioNaTela.ConveniosDoFormulario(catalogo, null).Should().Contain(c => c.Codigo == ConvenioCadastro.CodigoParticular);
    }

    // ---------------- Prazos (homologação 21/12/2026) ----------------

    /// <summary>
    /// A Mesa dizia 4 convênios sem prazo e esta aba "5 de 5 sem prazo", com o "Personalizado", que não teve atendimento
    /// no mês. A aba lista TODA operadora ativa que gera guia; a frase diz quais delas a Mesa cita.
    /// </summary>
    [Fact]
    public void O_resumo_dos_prazos_diz_quais_das_sem_prazo_a_Mesa_cita()
    {
        PrecosConvenioNaTela.ResumoDosPrazos(5, 0, []).Should().Be("Todas com prazo informado.");
        PrecosConvenioNaTela.ResumoDosPrazos(5, 5, ["Amil", "Bradesco", "SulAmérica", "Unimed"])
            .Should().Be("5 de 5 sem prazo. 4 tiveram atendimento neste mês e aparecem na Visão geral: Amil, Bradesco, "
                         + "SulAmérica, Unimed. A outra só entra na Mesa quando tiver atendimento.");
        PrecosConvenioNaTela.ResumoDosPrazos(5, 2, ["Amil", "Unimed"])
            .Should().Be("2 de 5 sem prazo. Todas tiveram atendimento neste mês e aparecem na Visão geral: Amil, Unimed.");
        PrecosConvenioNaTela.ResumoDosPrazos(5, 1, ["Amil"])
            .Should().Be("1 de 5 sem prazo. Ela teve atendimento neste mês e aparece na Visão geral: Amil.");
        PrecosConvenioNaTela.ResumoDosPrazos(5, 3, [])
            .Should().Be("3 de 5 sem prazo. Nenhuma delas teve atendimento neste mês, e a Visão geral não as cita.");
        PrecosConvenioNaTela.ResumoDosPrazos(5, 3, ["Amil"])
            .Should().EndWith("1 teve atendimento neste mês e aparece na Visão geral: Amil. As outras só entram lá quando tiverem atendimento.");
    }

    [Fact]
    public void O_subtitulo_dos_prazos_diz_a_mesma_regra_da_Mesa()
        => PrecosConvenioNaTela.SubtituloDosPrazos.Should().Contain("como a receber no próprio mês").And.NotContain("em aberto");
}
