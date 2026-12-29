using Clinica.Application.Servicos;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>
/// O Salvar das Configurações com duas pessoas na mesma tela (21/12/2026): o que esta tela não mudou fica como está no
/// banco, e o que as duas mudaram é recusado, dizendo o quê.
/// </summary>
public class MudancasDaTelaTests
{
    private sealed record Item(string Codigo, string Nome, decimal Preco);

    private static readonly Item A = new("A", "Consulta", 100m);
    private static readonly Item B = new("B", "Retorno", 50m);

    [Fact]
    public void Campo_nao_mexido_fica_com_o_do_banco_e_o_mexido_vale_o_da_tela()
    {
        var m = new MudancasDaTela();
        m.Valor(tela: 10, comoAbriu: 10, banco: 30, "o prazo").Should().Be(30, "outra pessoa mudou, esta tela não");
        m.Valor(tela: 20, comoAbriu: 10, banco: 10, "o prazo").Should().Be(20);
        m.Valor(tela: 20, comoAbriu: 10, banco: 20, "o prazo").Should().Be(20, "as duas chegaram ao mesmo valor");
        m.Invoking(x => x.Conferir()).Should().NotThrow();
    }

    [Fact]
    public void Campo_mudado_aqui_e_la_e_recusado_com_o_nome_dele()
    {
        var m = new MudancasDaTela();
        m.Valor("nossa", "antiga", "deles", "a mensagem");
        m.Invoking(x => x.Conferir()).Should().Throw<InvalidOperationException>().WithMessage("*mudou a mensagem depois*Nada foi gravado*");
    }

    [Fact]
    public void Texto_em_branco_e_nulo_sao_o_mesmo_valor()
    {
        MudancasDaTela.Igual<string?>(null, "  ").Should().BeTrue();
        MudancasDaTela.Igual<string?>(" a ", "a").Should().BeTrue();
        MudancasDaTela.Igual<string?>("a", "b").Should().BeFalse();
        MudancasDaTela.Igual<int?>(null, 0).Should().BeFalse();
    }

    [Fact]
    public void Da_lista_so_vai_a_linha_nova_ou_mudada_aqui()
    {
        var m = new MudancasDaTela();
        var nova = new Item("C", "Infusão", 300m);
        var mudada = A with { Preco = 120m };

        // Outra pessoa mudou o B e esta tela não: o B velho não volta.
        m.Linhas([mudada, B, nova], [A, B], [A, B with { Preco = 60m }], i => i.Codigo, i => i.Nome)
            .Should().Equal(mudada, nova);
        m.Invoking(x => x.Conferir()).Should().NotThrow();
    }

    [Fact]
    public void Linha_excluida_por_outra_pessoa_nao_ressuscita_e_a_mudada_nos_dois_lados_e_conflito()
    {
        var excluida = new MudancasDaTela();
        excluida.Linhas([A, B], [A, B], [A], i => i.Codigo, i => i.Nome).Should().BeEmpty();
        excluida.Invoking(x => x.Conferir()).Should().NotThrow();

        var conflito = new MudancasDaTela();
        conflito.Linhas([A with { Preco = 120m }], [A], [A with { Preco = 90m }], i => i.Codigo, i => i.Nome);
        conflito.Invoking(x => x.Conferir()).Should().Throw<InvalidOperationException>().WithMessage("*\"Consulta\"*");

        var mexidaEExcluida = new MudancasDaTela();
        mexidaEExcluida.Linhas([A with { Preco = 120m }], [A], Array.Empty<Item>(), i => i.Codigo, i => i.Nome);
        mexidaEExcluida.Invoking(x => x.Conferir()).Should().Throw<InvalidOperationException>();
    }
}
