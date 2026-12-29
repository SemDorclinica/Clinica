using Clinica.Application.Modelos;
using Clinica.Domain.Entities;
using FluentAssertions;

namespace Clinica.Tests;

/// <summary>Fornecedores (Gerente v2, #108): o nome da conta a pagar e da compra do estoque, sem cadastro novo.</summary>
public class FornecedoresDaClinicaTests
{
    private static readonly DateOnly Hoje = new(2026, 7, 15);
    private static int _id;

    private static LancamentoFinanceiro Conta(string? quem, decimal valor, StatusLancamento status, DateOnly venc,
        TipoLancamento tipo = TipoLancamento.Saida, DateOnly? pago = null)
        => new() { Id = ++_id, Contraparte = quem, Valor = valor, Status = status, Tipo = tipo, Data = venc, DataVencimento = venc, DataPagamento = pago };

    [Fact]
    public void Agrupa_o_nome_sem_acento_nem_caixa_e_separa_aberto_vencido_e_pago()
    {
        var contas = new[]
        {
            Conta("Distribuidora Vida", 100m, StatusLancamento.Previsto, Hoje.AddDays(-3)),
            Conta("  distribuidora   vida ", 50m, StatusLancamento.Previsto, Hoje.AddDays(10)),
            Conta("Distribuidora Vída", 70m, StatusLancamento.Realizado, Hoje.AddDays(-40), pago: Hoje.AddDays(-40)),
            Conta("Móveis Conforto", 300m, StatusLancamento.Realizado, new DateOnly(2025, 12, 1), pago: new DateOnly(2025, 12, 1)),
        };
        var q = FornecedoresDaClinica.Montar(2026, contas, [], [], Hoje);

        var vida = q.Fornecedores.Single(f => FornecedoresDaClinica.Chave(f.Nome) == "distribuidora vida");
        vida.EmAberto.Should().Be(150m);
        vida.Vencido.Should().Be(100m);
        vida.ContasEmAberto.Should().Be(2);
        vida.ProximoVencimento.Should().Be(Hoje.AddDays(10));
        vida.PagoNoAno.Should().Be(70m);
        q.Fornecedores.Should().NotContain(f => f.Nome.StartsWith("Móveis"), "o pago de 2025 não é de 2026 e não há nada em aberto");
        q.Vencido.Should().Be(100m);
    }

    [Fact]
    public void Repasse_entrada_cancelada_e_conta_sem_nome_nao_viram_fornecedor()
    {
        var contas = new[]
        {
            Conta("Dra. Helena Teste", 900m, StatusLancamento.Previsto, Hoje),                         // repasse
            Conta("Paciente Teste", 200m, StatusLancamento.Previsto, Hoje, TipoLancamento.Entrada),     // a receber
            Conta("Gráfica", 80m, StatusLancamento.Cancelado, Hoje),
            Conta(null, 40m, StatusLancamento.Previsto, Hoje),
            Conta("  ", 60m, StatusLancamento.Realizado, Hoje, pago: Hoje),
        };
        var q = FornecedoresDaClinica.Montar(2026, contas, [], ["Dra. Helena Teste"], Hoje);

        q.Fornecedores.Should().BeEmpty();
        q.ContasSemFornecedor.Should().Be(2);
        q.ValorSemFornecedor.Should().Be(100m);
    }

    [Fact]
    public void Compra_do_estoque_conta_a_entrada_sem_somar_dinheiro_de_novo()
    {
        var contas = new[] { Conta("Ponto Zen", 120m, StatusLancamento.Realizado, Hoje, pago: Hoje) };
        var movimentos = new[]
        {
            new MovimentoEstoque { Fornecedor = "ponto zen", Data = Hoje.AddDays(-1) },
            new MovimentoEstoque { Fornecedor = "Ponto Zen", Data = new DateOnly(2025, 3, 1) },
        };
        var q = FornecedoresDaClinica.Montar(2026, contas, movimentos, [], Hoje);

        var f = q.Fornecedores.Single();
        f.EntradasNoEstoque.Should().Be(1);
        f.PagoNoAno.Should().Be(120m);
        f.UltimoMovimento.Should().Be(Hoje);
    }

    [Fact]
    public void Vencido_diz_desde_quando_e_competencia_futura_nao_e_ultimo_movimento()
    {
        var contas = new[]
        {
            Conta("Clima Frio", 640m, StatusLancamento.Previsto, Hoje.AddDays(-2)),
            Conta("Clima Frio", 300m, StatusLancamento.Previsto, Hoje.AddDays(-9)),
            Conta("Seguradora", 500m, StatusLancamento.Previsto, Hoje.AddDays(40)),
        };
        var q = FornecedoresDaClinica.Montar(2026, contas, [], [], Hoje);

        var clima = q.Fornecedores.Single(f => f.Nome == "Clima Frio");
        clima.VencidoDesde.Should().Be(Hoje.AddDays(-9), "é o vencimento mais antigo sem pagar");
        clima.ProximoVencimento.Should().BeNull();
        clima.UltimoMovimento.Should().Be(Hoje.AddDays(-2));

        var seguradora = q.Fornecedores.Single(f => f.Nome == "Seguradora");
        seguradora.VencidoDesde.Should().BeNull();
        seguradora.UltimoMovimento.Should().BeNull("a competência dela ainda não chegou");
    }
}
