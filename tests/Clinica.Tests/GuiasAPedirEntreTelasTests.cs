using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// D44 (homologação do PR 108): a Mesa dizia 164 guias a pedir e Guias › Pendências e baixas 163, sem
/// dizer por quê. A Mesa, a Visão geral e o "Pendentes" dos Relatórios contam também a guia cujo prazo
/// de faturamento ainda não chegou; Pendências e baixas e o envelhecimento não. Cada tela que conta mais
/// diz quantas ainda estão no prazo, pela mesma regra (PendenciasDoMes.AindaNoPrazo), e o total menos
/// essa parte é o número de Pendências e baixas.
/// </summary>
public sealed class GuiasAPedirEntreTelasTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ParametrosService _parametros;

    public GuiasAPedirEntreTelasTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _parametros = new ParametrosService(_repo);
    }

    [Fact]
    public async Task D44_a_guia_ainda_no_prazo_e_a_diferenca_entre_a_Mesa_e_Pendencias_e_baixas_e_cada_tela_diz_quantas_sao()
    {
        // O caso da homologação: o 2º código (eletro) da Unimed Intercâmbio é de amanhã; o 1º vence hoje.
        var hoje = new DateOnly(2026, 7, 10);
        var atendimentos = new AtendimentoService(_repo);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício A")).Id, hoje, ModalidadeAtendimento.AcupunturaComEletro);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício B")).Id, hoje.AddDays(-7), ModalidadeAtendimento.AcupunturaSimples);

        // O que cada tela lê.
        var previsao = new PrevisaoDeRecebimentoService(_repo, new PrecoConvenioService(_repo), _parametros);
        var guias = await previsao.GuiasDoMesAsync(hoje);
        var mesa = MesaDaDirecaoNaTela.GuiasAPedir(guias, hoje);
        var visaoGeral = PendenciasDoMes.Montar(guias, JanelaDaPendencia.Mes, hoje);
        var pendenciasEBaixas = await new PendenciaService(_repo, _parametros).CodigosPendentesAsync(hoje);
        var relatorio = await new RelatorioService(_repo).GerarAsync(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), hoje);

        mesa.Total.Should().Be(3);
        mesa.AindaNoPrazo.Should().Be(1, "só o 2º código, de amanhã, ainda está no prazo");
        pendenciasEBaixas.Should().HaveCount(2, "Pendências e baixas só conta a guia que já chegou à data");
        (mesa.Total - mesa.AindaNoPrazo).Should().Be(pendenciasEBaixas.Count);
        (visaoGeral.Count - PendenciasDoMes.AindaNoPrazo(visaoGeral, hoje)).Should().Be(pendenciasEBaixas.Count);
        relatorio.Resumo.Pendentes.Should().Be(3);
        relatorio.Resumo.AindaNoPrazo.Should().Be(mesa.AindaNoPrazo);
        (relatorio.Resumo.Pendentes - relatorio.Resumo.AindaNoPrazo).Should().Be(pendenciasEBaixas.Count);
        relatorio.Envelhecimento.Sum(f => f.Quantidade).Should().Be(pendenciasEBaixas.Count);

        mesa.Nota.Should().Be("1 com prazo vencido, 1 ainda no prazo");
        PendenciasDoMes.FraseAindaNoPrazo(relatorio.Resumo.AindaNoPrazo).Should().Be("1 ainda no prazo");
    }

    [Fact]
    public async Task D44_mes_que_ja_passou_nao_tem_guia_no_prazo_e_a_nota_some()
    {
        var atendimentos = new AtendimentoService(_repo);
        await atendimentos.LancarAsync((await Paciente("Paciente Fictício C")).Id, new DateOnly(2026, 6, 30), ModalidadeAtendimento.AcupunturaComEletro);

        var relatorio = await new RelatorioService(_repo).GerarAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), new DateOnly(2026, 7, 10));

        relatorio.Resumo.Pendentes.Should().Be(2);
        relatorio.Resumo.AindaNoPrazo.Should().Be(0);
        PendenciasDoMes.FraseAindaNoPrazo(relatorio.Resumo.AindaNoPrazo).Should().BeNull();
        new GuiasAPedirNaMesa(2, 0).Nota.Should().Be("nenhuma com prazo vencido");
        PendenciasDoMes.FraseAindaNoPrazo(3).Should().Be("3 ainda no prazo");
    }

    private async Task<Paciente> Paciente(string nome)
    {
        var p = new Paciente { Nome = nome, Convenio = Convenio.UnimedIntercambio, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(p);
        await _db.SaveChangesAsync();
        return p;
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
