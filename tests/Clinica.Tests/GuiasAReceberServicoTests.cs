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
/// A leitura da fila "Guias a receber" (dez/2026) executada no banco: o que entra, quem sobe por vir
/// hoje, e que a baixa tira a guia da fila — o mesmo critério do painel de pendências. Dados fictícios.
/// </summary>
public class GuiasAReceberServicoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly PainelRecepcaoService _painel;
    private static readonly DateOnly Hoje = new(2026, 12, 3);

    public GuiasAReceberServicoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _painel = new PainelRecepcaoService(_repo, new AgendaService(_repo, new AtendimentoService(_repo)), new PendenciaService(_repo));
    }

    private async Task<Paciente> PacienteComSessaoAsync(string nome, int diasAtras)
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino, Telefone = "(21) 90000-0000" };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        await new AtendimentoService(_repo).LancarAsync(p.Id, Hoje.AddDays(-diasAtras), ModalidadeAtendimento.AcupunturaSimples);
        return p;
    }

    [Fact]
    public async Task A_fila_traz_quem_deve_guia_com_quem_vem_hoje_em_cima_e_a_baixa_tira_da_fila()
    {
        var antiga = await PacienteComSessaoAsync("Antiga Exemplo", 20);
        var deHoje = await PacienteComSessaoAsync("Hoje Exemplo", 3);
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = deHoje.Id, DataHora = Hoje.ToDateTime(new TimeOnly(15, 0)),
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var fila = await _painel.GuiasAReceberAsync(Hoje);

        fila.Select(p => p.PacienteId).Should().Equal(deHoje.Id, antiga.Id);
        fila[0].VemHoje.Should().BeTrue();
        fila[1].VemHoje.Should().BeFalse();
        var esperado = (await new PendenciaService(_repo).CodigosPendentesAsync(Hoje)).Count;
        GuiasAReceberNaTela.Guias(fila).Should().Be(esperado, "a fila, o selo e o Início contam com o critério do painel de pendências");

        foreach (var guia in fila[1].Guias)
            await new FaturamentoService(_repo).DarBaixaAsync(guia.CodigoId, Hoje, "9001" + guia.CodigoId, "sec", null);
        _db.ChangeTracker.Clear();

        (await _painel.GuiasAReceberAsync(Hoje)).Select(p => p.PacienteId).Should().NotContain(antiga.Id);
    }

    [Fact]
    public async Task Sem_guia_pendente_a_fila_vem_vazia()
        => (await _painel.GuiasAReceberAsync(Hoje)).Should().BeEmpty();

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
