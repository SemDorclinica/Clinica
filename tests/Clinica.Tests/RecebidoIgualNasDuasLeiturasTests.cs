using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// D208 (homologação do PR 112): os Demonstrativos diziam R$ 4.710,00 "o mesmo da Previsão" e a Previsão, R$ 4.420,00. A
/// diferença era o dinheiro ligado ao atendimento. As duas telas saíram do menu e levam a Convênios › A receber, que soma
/// as duas partes, como os Demonstrativos: o ligado ao atendimento e o pagamento do convênio.
/// </summary>
public sealed class RecebidoIgualNasDuasLeiturasTests : IDisposable
{
    private static readonly DateOnly Nov = new(2026, 11, 1);
    private static readonly DateOnly Hoje = new(2026, 12, 21);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly ClinicaDbContext _db;

    public RecebidoIgualNasDuasLeiturasTests()
    {
        _conexao.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conexao).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conexao.Dispose();
    }

    [Fact]
    public async Task D208_o_ligado_ao_atendimento_e_o_do_convenio_dao_o_mesmo_total_nas_duas_leituras()
    {
        var servico = await ComUmaConsultaAsync(150m);
        var codigoId = await _db.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel).Select(c => c.Id).SingleAsync();
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Descricao = "Recebido no atendimento", Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = 45m,
            Data = new(2026, 11, 10), DataPagamento = new(2026, 11, 10), CodigoFaturamentoId = codigoId
        });
        await _db.SaveChangesAsync();
        await Demonstrativos().RegistrarPagamentoAsync("Amil", Nov, new(2026, 12, 18), 60m, "2026/11", "Teste", Hoje);

        var demonstrativos = await Demonstrativos().MesAsync(Nov);
        var painel = await servico.PainelAsync(Nov, Hoje);

        demonstrativos.Single(l => l.ConvenioCodigo == "Amil").Recebido.Should().Be(105m);
        painel.DoMes.Single(l => l.ConvenioCodigo == "Amil").Recebido.Should().Be(105m, "o mesmo da linha dos Demonstrativos");
        painel.Cartoes.Recebido.Should().Be(DemonstrativosDoMes.Resumir(demonstrativos).Recebido, "o mesmo total nas duas");
    }

    private ResumoDoDinheiro Resumo() => new(new ClinicaRepositorio(_db), Demonstrativos(), new ParametrosService(new ClinicaRepositorio(_db)));
    private FechamentoDoMesService Fechamento() => new(new ClinicaRepositorio(_db), Resumo());

    private DemonstrativosService Demonstrativos()
    {
        var repo = new ClinicaRepositorio(_db);
        var precos = new PrecoConvenioService(repo);
        var parametros = new ParametrosService(repo);
        return new DemonstrativosService(repo, precos, new PrevisaoDeRecebimentoService(repo, precos, parametros), new FinanceiroService(repo));
    }

    /// <summary>Uma sessão do Amil em 10/11, com o preço pedido na tabela.</summary>
    private async Task<ConveniosAReceberService> ComUmaConsultaAsync(decimal preco)
    {
        var repo = new ClinicaRepositorio(_db);
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Amil", Tipo = TipoCodigo.Acupuntura, Valor = preco });
        var paciente = new Paciente { Nome = "Paciente Teste", Convenio = Convenio.Amil, ConvenioCodigo = "Amil" };
        await repo.AdicionarPacienteAsync(paciente);
        await repo.SalvarAsync();
        var lancado = await new AtendimentoService(repo).LancarAsync(paciente.Id, new DateOnly(2026, 11, 10), ModalidadeAtendimento.AcupunturaSimples);
        foreach (var c in lancado.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
        await repo.SalvarAsync();
        return new ConveniosAReceberService(repo, Demonstrativos(), new ParametrosService(repo), Fechamento());
    }
}
