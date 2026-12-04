using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Clinica.Tests;

/// <summary>A linha diária da Mesa da direção: qual dia ela escolhe, o que soma e o que escreve.</summary>
public class LinhaDoDiaTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 7);   // segunda-feira
    private const string Petro = nameof(Convenio.Petrobras);

    private static readonly IReadOnlyList<PrecoConvenio> Tabela =
        [new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 100m }];

    private static int _id;

    private static SessaoDoDemonstrativo Sessao(int dia, bool particular = false, TipoCodigo tipo = TipoCodigo.Acupuntura,
        StatusCodigo status = StatusCodigo.Aberto)
        => new(++_id, new DateOnly(2026, 12, dia), ModalidadeAtendimento.AcupunturaSimples, null, particular, null,
            Convenio.Petrobras, Petro, particular ? [] : [new GuiaDoDemonstrativo(tipo, null, status)]);

    private static LancamentoDatado Caixa(int dia, decimal valor, TipoLancamento tipo = TipoLancamento.Entrada,
        StatusLancamento status = StatusLancamento.Realizado)
        => new(new DateOnly(2026, 12, dia), null, status == StatusLancamento.Realizado ? new DateOnly(2026, 12, dia) : null,
            tipo, status, valor, null);

    [Fact]
    public void Na_segunda_a_linha_fala_do_ultimo_dia_com_movimento_e_nao_de_um_domingo_vazio()
    {
        var l = LinhaDoDiaService.Montar(Hoje, [Sessao(3), Sessao(4), Sessao(4, particular: true)],
            [Caixa(4, 180m), Caixa(4, 50m, TipoLancamento.Saida), Caixa(3, 999m)], Tabela)!;

        l.Dia.Should().Be(new DateOnly(2026, 12, 4));
        (l.SessoesDeConvenio, l.SessoesParticulares, l.Sessoes).Should().Be((1, 1, 2));
        l.ProduzidoEmConvenio.Should().Be(100m);
        l.Recebido.Should().Be(180m, "a saída não entra: a clínica só registra o que recebe");
        LeituraDoDia.Frase(l, Hoje).Should().Be(
            "Sexta-feira, 04/12: 2 sessões lançadas (1 de convênio, 1 particular) · R$ 100,00 produzidos em convênio a preço de tabela · R$ 180,00 recebidos");
    }

    [Fact]
    public void Ontem_se_chama_ontem()
    {
        var l = LinhaDoDiaService.Montar(Hoje, [Sessao(6, particular: true)], [], Tabela)!;
        LeituraDoDia.Frase(l, Hoje).Should().Be("Ontem: 1 sessão lançada (particular) · nenhum recebimento registrado");
    }

    [Fact]
    public void Hoje_previsto_e_mais_velho_que_uma_semana_ficam_de_fora()
    {
        // Sessão de hoje, sessão de 8 dias atrás e conta só PREVISTA: nada disso é "o último dia".
        LinhaDoDiaService.Montar(Hoje, [Sessao(7), new SessaoDoDemonstrativo(++_id, Hoje.AddDays(-8),
                ModalidadeAtendimento.AcupunturaSimples, null, false, null, Convenio.Petrobras, Petro, [])],
            [Caixa(5, 300m, status: StatusLancamento.Previsto)], Tabela).Should().BeNull();
    }

    [Fact]
    public void Dia_so_com_recebimento_ainda_e_um_dia_de_movimento_e_saida_sozinha_nao()
    {
        var l = LinhaDoDiaService.Montar(Hoje, [], [Caixa(5, 40m)], Tabela)!;
        LeituraDoDia.Frase(l, Hoje).Should().Be("Sábado, 05/12: nenhuma sessão lançada · R$ 40,00 recebidos");
        LinhaDoDiaService.Montar(Hoje, [], [Caixa(5, 40m, TipoLancamento.Saida)], Tabela).Should().BeNull();
    }

    [Fact]
    public void Guia_sem_preco_ou_que_nao_conta_fica_fora_do_produzido_e_a_frase_diz()
    {
        var l = LinhaDoDiaService.Montar(Hoje,
            [Sessao(6), Sessao(6, tipo: TipoCodigo.Consulta), Sessao(6, status: StatusCodigo.NaoAplicavel)], [], Tabela)!;

        l.ProduzidoEmConvenio.Should().Be(100m);
        l.GuiasSemPreco.Should().Be(1);
        LeituraDoDia.Produzido(l).Should().Be("R$ 100,00 produzidos em convênio a preço de tabela (1 guia sem preço ficou fora)");
    }
}
