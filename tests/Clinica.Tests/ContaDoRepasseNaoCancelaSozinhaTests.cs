using Clinica.Application.Servicos;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Teste de Contas a pagar/receber na homologação (21/12/2026): a conta a pagar de um repasse apurado, cancelada
/// em Contas, sumia da lista, mas o Repasse seguia mostrando o valor como "Apurado · já lançado a pagar no caixa".
/// Os dois números deixavam de bater. Agora Contas recusa e manda cancelar a apuração, que leva a conta junto.
/// </summary>
public sealed class ContaDoRepasseNaoCancelaSozinhaTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public ContaDoRepasseNaoCancelaSozinhaTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private async Task<(LancamentoFinanceiro Conta, RepasseApurado Apurado)> ApuradoAsync()
    {
        var pro = new Profissional { Nome = "Dr. Teste", RegistroConselho = "CRM-RJ 2" };
        _db.Add(pro);
        await _db.SaveChangesAsync();
        var fim = new DateOnly(2026, 12, 31);
        var conta = new LancamentoFinanceiro
        {
            Data = fim, DataVencimento = fim, Tipo = TipoLancamento.Saida, Status = StatusLancamento.Previsto,
            Descricao = "Repasse Dr. Teste — 01/12/2026 a 31/12/2026", Valor = 60m
        };
        var apurado = new RepasseApurado
        {
            ProfissionalId = pro.Id, Inicio = new DateOnly(2026, 12, 1), Fim = fim, Atendimentos = 1,
            BaseCalculo = 100m, Valor = 60m, RegraDescricao = "R$ 60,00 por atendimento", Lancamento = conta
        };
        _db.Add(apurado);
        await _db.SaveChangesAsync();
        return (conta, apurado);
    }

    [Fact]
    public async Task A_conta_do_repasse_apurado_nao_cancela_por_Contas()
    {
        var (conta, _) = await ApuradoAsync();

        var cancelar = () => new FinanceiroService(_repo).CancelarAsync(conta.Id, "teste", "gerente");

        await cancelar.Should().ThrowAsync<InvalidOperationException>().WithMessage("*cancele a apuração*");
        _db.ChangeTracker.Clear();
        (await _db.Lancamentos.SingleAsync(l => l.Id == conta.Id)).Status.Should().Be(StatusLancamento.Previsto);
    }

    [Fact]
    public async Task Depois_de_cancelar_a_apuracao_a_conta_ja_saiu_junto()
    {
        var (conta, apurado) = await ApuradoAsync();

        await new RepasseService(_repo).CancelarApuracaoAsync(apurado.Id, "refazer", "gerente");

        _db.ChangeTracker.Clear();
        (await _db.Lancamentos.SingleAsync(l => l.Id == conta.Id)).Status.Should().Be(StatusLancamento.Cancelado);
    }

    [Fact]
    public async Task Conta_a_pagar_comum_continua_cancelando()
    {
        var conta = new LancamentoFinanceiro
        {
            Data = new DateOnly(2026, 12, 26), DataVencimento = new DateOnly(2026, 12, 26), Tipo = TipoLancamento.Saida,
            Status = StatusLancamento.Previsto, Descricao = "Fornecedor", Valor = 100m
        };
        _db.Add(conta);
        await _db.SaveChangesAsync();

        await new FinanceiroService(_repo).CancelarAsync(conta.Id, "lançada errada", "gerente");

        _db.ChangeTracker.Clear();
        (await _db.Lancamentos.SingleAsync(l => l.Id == conta.Id)).Status.Should().Be(StatusLancamento.Cancelado);
    }
}
