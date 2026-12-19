using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// O que a tela PREÇOS DO PARTICULAR afirma (Blazor desde out/2026) — antes no
/// <c>PrecosParticularViewModel</c> e no <c>PrecoParticularEdicaoViewModel</c> do WPF.
/// </summary>
public class PrecosParticularNaTelaTests
{
    private static readonly DateOnly Hoje = new(2026, 10, 18);

    private static LinhaDePrecoParticular Linha(bool valendo, int id = 1)
        => new(id, "Acupuntura", PrecosParticularNaTela.QualquerEspecialidade, "R$ 180,00", "sem prazo",
            valendo, valendo ? "valendo agora" : "inativo");

    [Fact]
    public void Linha_escreve_qualquer_especialidade_por_extenso_e_o_valor_em_pt_BR()
    {
        var p = new PrecoParticular { Id = 3, ModalidadeCodigo = "Acupuntura", Valor = 1180.5m, VigenteDe = new DateOnly(2026, 1, 1) };
        var l = PrecosParticularNaTela.LinhaDe(p, Hoje);
        l.PrecoId.Should().Be(3);
        l.Especialidade.Should().Be("qualquer especialidade", "vazio se lê como 'não preenchido'");
        l.Valor.Should().Be("R$ 1.180,50");
        l.Vigencia.Should().Be("desde 01/01/2026");
        l.ValendoAgora.Should().BeTrue();
        l.Situacao.Should().Be("valendo agora");
    }

    [Fact]
    public void D139_preco_futuro_diz_a_partir_de_quando_e_os_textos_do_pacote_falam_a_lingua_da_recepcao()
    {
        PrecosParticularNaTela.Situacao(new PrecoParticular { Ativo = true, VigenteDe = new DateOnly(2027, 12, 31) }, Hoje)
            .Should().Be("a partir de 31/12/2027");

        // Dois pacotes de mesmo nome: a pergunta de usar a sessão diz de qual compra e com que saldo.
        var maio = new LinhaDePacoteVendido(1, 7, "Fictícia D139", "Acupuntura 10", "8 de 10 sessões", "Ativo", "R$ 1.000,00",
            "10/05/2026", true, "pago", false, 8);
        var junho = maio with { Id = 2, Compra = "10/06/2026", Saldo = "10 de 10 sessões", SaldoSessoes = 10 };
        PacotesNaTela.PerguntaDeUsarSessao(maio).Should().Contain("comprado em 10/05/2026").And.Contain("8 de 10 sessões");
        PacotesNaTela.PerguntaDeUsarSessao(junho).Should().NotBe(PacotesNaTela.PerguntaDeUsarSessao(maio));

        PacotesNaTela.SubtituloDasSessoes.Should().NotContain("CANCELAR").And.NotContain("consumo").And.Contain("motivo");
    }

    [Fact]
    public void Situacao_diz_por_que_o_preco_esta_fora_de_vigencia()
    {
        PrecosParticularNaTela.Situacao(new PrecoParticular { Ativo = false }, Hoje).Should().Be("inativo");
        PrecosParticularNaTela.Situacao(new PrecoParticular { VigenteDe = Hoje.AddDays(1) }, Hoje).Should().Be("a partir de 19/10/2026");
        PrecosParticularNaTela.Situacao(new PrecoParticular { VigenteAte = Hoje.AddDays(-1) }, Hoje).Should().Be("vigência encerrada");
        PrecosParticularNaTela.Situacao(new PrecoParticular { VigenteAte = Hoje }, Hoje).Should().Be("valendo agora");
    }

    [Fact]
    public void Filtro_so_o_que_vale_hoje_e_o_resumo_que_diz_que_esta_filtrado()
    {
        var todas = new[] { Linha(true, 1), Linha(false, 2), Linha(true, 3) };
        PrecosParticularNaTela.Filtrar(todas, true).Select(l => l.PrecoId).Should().Equal(1, 3);
        PrecosParticularNaTela.Filtrar(todas, false).Should().HaveCount(3);
        PrecosParticularNaTela.Resumo(todas, 3, false).Should().Be("3 preço(s) cadastrado(s) · 2 valendo hoje.");
        PrecosParticularNaTela.Resumo(todas, 2, true).Should().Be("2 de 3 preço(s) valendo hoje.");
        PrecosParticularNaTela.Resumo([], 0, false).Should().Contain("Nenhum preço cadastrado");
    }

    [Fact]
    public void Vazio_separa_sem_tabela_de_nada_vale_hoje()
    {
        PrecosParticularNaTela.Vazio(false).Should().Be(PrecosParticularNaTela.VazioSemTabela);
        PrecosParticularNaTela.Vazio(true).Should().Be(PrecosParticularNaTela.VazioComFiltro);
        PrecosParticularNaTela.Concluido(true).Should().Be(PrecosParticularNaTela.Cadastrado);
        PrecosParticularNaTela.Concluido(false).Should().Be(PrecosParticularNaTela.Atualizado);
    }

    [Fact]
    public void Pergunta_de_excluir_nomeia_a_linha_e_manda_encerrar_pela_vigencia()
        => PrecosParticularNaTela.PerguntaDeExcluir(Linha(true))
            .Should().Contain("Acupuntura (qualquer especialidade)").And.Contain("ENCERRAR pela vigência");

    [Fact]
    public void Formulario_oferece_os_ativos_e_a_opcao_desligada_do_proprio_preco()
    {
        var catalogo = new[] { ("Acupuntura", "Acupuntura", true), ("Bsv", "BSV", false), ("Consulta", "Consulta", true) };
        PrecosParticularNaTela.Opcoes(catalogo, null).Select(o => o.Codigo).Should().Equal("Acupuntura", "Consulta");
        var naEdicao = PrecosParticularNaTela.Opcoes(catalogo, "bsv");
        naEdicao.Select(o => o.Codigo).Should().Equal("Acupuntura", "Bsv", "Consulta");
        naEdicao[1].Nome.Should().Be("BSV (desativada)");
        PrecosParticularNaTela.Casar(naEdicao, "BSV").Should().Be("Bsv");
        PrecosParticularNaTela.Casar(naEdicao, null).Should().BeNull();
    }

    [Fact]
    public void Formulario_confere_na_ordem_do_WPF_e_le_o_valor_pela_mesma_leitura()
    {
        PrecosParticularNaTela.Conferir(null, "180", out _, out var e1).Should().BeFalse();
        e1.Should().Contain("modalidade");
        PrecosParticularNaTela.Conferir("Acupuntura", "0", out _, out var e2).Should().BeFalse();
        e2.Should().Contain("Informe quanto");
        PrecosParticularNaTela.Conferir("Acupuntura", "1.250,00", out var v, out _).Should().BeTrue();
        v.Should().Be(1250m);
        PrecosParticularNaTela.ParaCampo(62.5m).Should().Be("62,5");
    }

    /// <summary>D30 (homologação 11/12/2026): o preço que começa no futuro não some atrás do filtro "Só o que vale hoje".</summary>
    [Fact]
    public void D30_preco_futuro_gravado_desliga_o_filtro_e_diz_por_que()
    {
        var futuro = PrecosParticularNaTela.LinhaDe(new PrecoParticular
        {
            Id = 9, ModalidadeCodigo = "Acupuntura", Valor = 200m, VigenteDe = new DateOnly(2099, 1, 1), VigenteAte = new DateOnly(2099, 12, 31)
        }, Hoje);

        var (frase, desligar) = PrecosParticularNaTela.DepoisDeGravar(futuro, soValendoHoje: true, novo: true);
        desligar.Should().BeTrue();
        frase.Should().Be("Preço cadastrado. Ele só vale a partir de 01/01/2099 (01/01/2099 a 31/12/2099): desliguei o filtro \"Só o que vale hoje\" para ele aparecer na lista.");

        // Sem o filtro, ou com o preço já valendo, a frase é a de sempre.
        PrecosParticularNaTela.DepoisDeGravar(futuro, soValendoHoje: false, novo: true).Should().Be((PrecosParticularNaTela.Cadastrado, false));
        PrecosParticularNaTela.DepoisDeGravar(Linha(valendo: true), soValendoHoje: true, novo: false).Should().Be((PrecosParticularNaTela.Atualizado, false));
    }

    [Theory]
    [InlineData(false, 2099, "Preço cadastrado. Ele está inativo (desde 01/01/2099): desliguei o filtro \"Só o que vale hoje\" para ele aparecer na lista.")]
    [InlineData(true, 2020, "Preço cadastrado. Ele já teve a vigência encerrada (01/01/2020 a 31/12/2020): desliguei o filtro \"Só o que vale hoje\" para ele aparecer na lista.")]
    public void D30_a_frase_depois_de_gravar_tem_verbo_para_o_inativo_e_o_encerrado(bool ativo, int ano, string esperado)
    {
        // Reteste da rodada 2 na HML: gravar um preço inativo dizia "Ele inativo (desde 31/12/2027)".
        var linha = PrecosParticularNaTela.LinhaDe(new PrecoParticular
        {
            Id = 10, ModalidadeCodigo = "Acupuntura", Valor = 1m, Ativo = ativo,
            VigenteDe = new DateOnly(ano, 1, 1), VigenteAte = ativo ? new DateOnly(ano, 12, 31) : null
        }, Hoje);

        PrecosParticularNaTela.DepoisDeGravar(linha, soValendoHoje: true, novo: true).Should().Be((esperado, true));
    }

    [Fact]
    public void Permissao_e_a_do_catalogo_e_nao_a_da_venda()
    {
        // Decisão do dono (dez/2026, R7-D1/A20): a recepção vende, mas o preço é do gerente e do financeiro.
        PrecosParticularNaTela.QuemEdita.Should().Be(Permissao.EditarCatalogoEPrecos);
        PrecosParticularNaTela.QuemEdita.Should().Be(PacotesNaTela.QuemEditaCatalogo);
    }
}
