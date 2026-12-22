using Clinica.Application.Formatacao;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests.Homologacao20261222;

/// <summary>
/// A sessão particular já concluída que só falta receber (22/12/2026): a janela dizia "Concluir sessão". Agora o título e o
/// botão dizem que é um pagamento; a sessão ainda não concluída fica como estava.
/// </summary>
public class ReceberSessaoConcluidaTests
{
    private static readonly DateOnly Dia = new(2026, 12, 22);

    private static PropostaFechamento Proposta(bool particular = true, bool sugere = true, bool pacote = false, bool insumo = false)
        => new(7, 1, "Maria", Dia,
            pacote ? new SaldoPacote(5, 1, "Maria", "Pacote", TipoPacote.Sessoes, StatusPacote.Ativo, 10, 3, 7, 1000m, Dia, null) : null,
            150m, null, FormaPagamento.Pix, sugere, insumo ? [new InsumoSugerido(1, "Agulha", "un", 1, 10)] : [], particular);

    [Fact]
    public void So_falta_receber_quando_nada_alem_do_dinheiro_resta()
    {
        FechamentoSessaoNaTela.SoFaltaReceber(Proposta()).Should().BeTrue();
        FechamentoSessaoNaTela.SoFaltaReceber(Proposta(particular: false)).Should().BeFalse("convênio não se recebe no balcão");
        FechamentoSessaoNaTela.SoFaltaReceber(Proposta(pacote: true)).Should().BeFalse("há pacote a debitar");
        FechamentoSessaoNaTela.SoFaltaReceber(Proposta(insumo: true)).Should().BeFalse("há material a baixar");
        FechamentoSessaoNaTela.SoFaltaReceber(Proposta(sugere: false)).Should().BeFalse("o parceiro do casal não tem o que receber");
    }

    [Fact]
    public void O_titulo_e_o_botao_dizem_receber_so_na_sessao_ja_concluida()
    {
        FechamentoSessaoNaTela.TituloDaJanela(Proposta(), jaConcluida: true).Should().Be("Receber o pagamento");
        FechamentoSessaoNaTela.TituloDaJanela(Proposta(pacote: true), jaConcluida: true).Should().Be("Fechar sessão");
        FechamentoSessaoNaTela.TituloDaJanela(Proposta(), jaConcluida: false).Should().Be(FechamentoSessaoNaTela.Titulo);

        string Botao(PropostaFechamento p, bool ja, bool gerar = true, bool aReceber = false)
            => FechamentoSessaoNaTela.BotaoPrincipal(p, ja, gerar, aReceber, ocupado: false);
        Botao(Proposta(), true).Should().Be("Registrar pagamento");
        Botao(Proposta(), true, aReceber: true).Should().Be("Deixar a receber");
        Botao(Proposta(), true, gerar: false).Should().Be("Fechar sessão");
        Botao(Proposta(pacote: true), true).Should().Be("Fechar sessão");
        Botao(Proposta(), false).Should().Be("Concluir sessão");
    }

    [Fact]
    public void A_categoria_Particular_ja_vem_escolhida_quando_existe()
    {
        CategoriaFinanceira C(int id, string nome, TipoLancamento tipo = TipoLancamento.Entrada, bool ativa = true)
            => new() { Id = id, Nome = nome, Tipo = tipo, Ativa = ativa };
        FechamentoSessaoNaTela.CategoriaInicial(Proposta(), [C(1, "Convênio"), C(2, " particular ")]).Should().Be(2);
        FechamentoSessaoNaTela.CategoriaInicial(Proposta(), [C(1, "Convênio")]).Should().BeNull();
        FechamentoSessaoNaTela.CategoriaInicial(Proposta(), [C(2, "Particular", ativa: false), C(3, "Particular", TipoLancamento.Saida)]).Should().BeNull();
        FechamentoSessaoNaTela.CategoriaInicial(Proposta(particular: false), [C(2, "Particular")]).Should().BeNull();
    }
}
