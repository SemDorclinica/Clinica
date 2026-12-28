using Clinica.Application.Abstracoes;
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
/// A saúde dos pacientes (Gerente v2, Visão geral): retenção, abandono, ticket médio e LTV. A conta é
/// pura (<see cref="SaudeDosPacientesNaTela"/>) e tem os casos de borda; o serviço de leitura roda
/// contra o SQLite dos testes para provar que a consulta executa.
/// </summary>
public class SaudeDosPacientesTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 18);
    private static readonly DateOnly Mes = new(2026, 12, 1);

    private static SessaoParaSaude S(int paciente, DateOnly data, decimal? valor = 100m) =>
        new(paciente, $"Paciente {paciente}", data, valor);

    // ------------------------------------------------------------------ retenção

    [Fact]
    public void Retencao_mede_quem_tinha_sessao_no_periodo_anterior_e_voltou()
    {
        // Corte de 60 dias: base = sessão entre 120 e 60 dias atrás; retorno = sessão nos últimos 60 dias.
        var sessoes = new List<SessaoParaSaude>
        {
            S(1, Hoje.AddDays(-90)), S(1, Hoje.AddDays(-10)),   // voltou
            S(2, Hoje.AddDays(-80)),                             // não voltou
            S(3, Hoje.AddDays(-30))                              // só no período de retorno: não está na base
        };

        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, sessoes, []);

        s.BaseRetencao.Should().Be(2);
        s.Retornaram.Should().Be(1);
        s.TaxaRetencao.Should().Be(0.5);
    }

    [Fact]
    public void Sem_base_a_retencao_e_nula_e_nao_zero()
    {
        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, [S(1, Hoje.AddDays(-5))], []);

        s.BaseRetencao.Should().Be(0);
        s.TaxaRetencao.Should().BeNull();
        SaudeDosPacientesNaTela.Percentual(s.TaxaRetencao).Should().Be("—");
    }

    // ------------------------------------------------------------------ abandono

    [Fact]
    public void Abandono_e_quem_passou_do_prazo_sem_sessao_e_sem_horario_marcado()
    {
        var sessoes = new List<SessaoParaSaude>
        {
            S(1, Hoje.AddDays(-100)),                 // abandonou
            S(2, Hoje.AddDays(-100)), S(2, Hoje.AddDays(-5)), // voltou: não abandonou
            S(3, Hoje.AddDays(-100))                  // sumiu, mas tem horário marcado amanhã
        };

        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, sessoes, [3]);

        s.SemRetorno.Should().Be(1);
        s.MaisRecentesSemRetorno.Should().ContainSingle(p => p.PacienteId == 1)
            .Which.DiasSemSessao.Should().Be(100);
    }

    [Fact]
    public void A_lista_de_abandono_mostra_quem_saiu_ha_menos_tempo_primeiro()
    {
        var sessoes = Enumerable.Range(1, 12)
            .Select(i => S(i, Hoje.AddDays(-70 - i)))
            .ToList();

        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, sessoes, []);

        s.SemRetorno.Should().Be(12);
        s.MaisRecentesSemRetorno.Should().HaveCount(SaudeDosPacientesNaTela.TamanhoDaLista);
        s.MaisRecentesSemRetorno.First().PacienteId.Should().Be(1, "a sessão mais recente vem primeiro");
    }

    // ------------------------------------------------------------------ ticket

    [Fact]
    public void Ticket_e_a_media_so_dos_atendimentos_com_preco_e_o_sem_preco_fica_de_fora()
    {
        var sessoes = new List<SessaoParaSaude>
        {
            S(1, new DateOnly(2026, 12, 2), 120m),
            S(2, new DateOnly(2026, 12, 9), 80m),
            S(3, new DateOnly(2026, 12, 10), null) // a apurar
        };

        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, sessoes, []);

        s.AtendimentosNoMes.Should().Be(3);
        s.AtendimentosComValorNoMes.Should().Be(2);
        s.ReceitaNoMes.Should().Be(200m);
        s.TicketMedio.Should().Be(100m);
        SaudeDosPacientesNaTela.NotaTicket(s).Should().Contain("1 a apurar");
    }

    [Fact]
    public void Mes_sem_preco_nenhum_tem_ticket_nulo_e_frase_de_a_apurar()
    {
        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, [S(1, new DateOnly(2026, 12, 2), null)], []);

        s.TicketMedio.Should().BeNull();
        SaudeDosPacientesNaTela.NotaTicket(s).Should().Contain("não é zero");
    }

    [Fact]
    public void Sessao_com_data_futura_nao_entra_em_nenhuma_conta()
    {
        var sessoes = new List<SessaoParaSaude> { S(1, Hoje.AddDays(3), 500m) };

        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, sessoes, []);

        s.AtendimentosNoMes.Should().Be(0);
        s.ReceitaNoMes.Should().Be(0m);
        s.PacientesNoHistorico.Should().Be(0);
    }

    // ------------------------------------------------------------------ LTV

    [Fact]
    public void LTV_e_a_receita_observada_dividida_pelos_pacientes_do_historico()
    {
        var sessoes = new List<SessaoParaSaude>
        {
            S(1, Hoje.AddMonths(-3), 100m), S(1, Hoje.AddMonths(-1), 100m),
            S(2, Hoje.AddMonths(-2), 200m)
        };

        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, sessoes, []);

        s.PacientesNoHistorico.Should().Be(2);
        s.ReceitaNoHistorico.Should().Be(400m);
        s.LtvMedio.Should().Be(200m);
    }

    [Fact]
    public void Sessao_antes_da_janela_de_24_meses_nao_entra_no_LTV()
    {
        var s = SaudeDosPacientesNaTela.Montar(Hoje, 60, Mes, [S(1, Hoje.AddMonths(-30), 900m)], []);

        s.PacientesNoHistorico.Should().Be(0);
        s.LtvMedio.Should().BeNull();
    }

    [Fact]
    public void Prazo_fora_da_lista_e_ajustado_para_a_faixa_valida()
    {
        SaudeDosPacientesNaTela.Montar(Hoje, 0, Mes, [], []).DiasDeCorte.Should().Be(1);
        SaudeDosPacientesNaTela.Montar(Hoje, 9999, Mes, [], []).DiasDeCorte.Should().Be(365);
        SaudeDosPacientesNaTela.PrazosDisponiveis.Should().Contain(SaudeDosPacientesNaTela.PrazoPadrao);
    }
}

/// <summary>
/// O serviço de leitura contra o SQLite: a consulta executa e a conta chega à Montar com as sessões reais.
/// </summary>
public class SaudeDosPacientesServicoTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly SaudeDosPacientesService _servico;
    private readonly Paciente _paciente;
    private readonly Profissional _quem;

    public SaudeDosPacientesServicoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(_db);
        _servico = new SaudeDosPacientesService(repo, new ValorDoAtendimentoService(repo, new PrecoConvenioService(repo)));
        _paciente = new Paciente { Nome = "Maria Souza", Convenio = Convenio.UnimedIntercambio, ConvenioCodigo = "UnimedIntercambio" };
        _quem = new Profissional { Nome = "Dra. Agulha", Ativo = true };
        _db.AddRange(_paciente, _quem);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
        GC.SuppressFinalize(this);
    }

    private void Horario(DateOnly dia, StatusAgendamento status) =>
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = _paciente.Id, ProfissionalId = _quem.Id,
            DataHora = dia.ToDateTime(new TimeOnly(9, 0)),
            Status = status,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples,
            ModalidadeCodigo = "Acupuntura"
        });

    [Fact]
    public async Task Le_as_sessoes_e_mede_retorno_e_abandono_pela_consulta_real()
    {
        var hoje = new DateOnly(2026, 12, 18);
        // Um só paciente: duas sessões antigas (entram na base de 60 dias) e duas recentes (o retorno).
        Horario(hoje.AddDays(-100), StatusAgendamento.Realizado);
        Horario(hoje.AddDays(-80), StatusAgendamento.Realizado);
        Horario(hoje.AddDays(-10), StatusAgendamento.Realizado);
        Horario(hoje.AddDays(-5), StatusAgendamento.Realizado);
        _db.SaveChanges();

        var s = await _servico.CalcularAsync(hoje, 60, new DateOnly(2026, 12, 1));

        s.BaseRetencao.Should().Be(1);
        s.Retornaram.Should().Be(1);
        s.TaxaRetencao.Should().Be(1.0);
        s.SemRetorno.Should().Be(0, "o paciente voltou: a última sessão dele é há 5 dias");
    }

    [Fact]
    public async Task Sem_preco_o_atendimento_fica_a_apurar_e_nao_vira_zero()
    {
        var hoje = new DateOnly(2026, 12, 18);
        Horario(new DateOnly(2026, 12, 2), StatusAgendamento.Realizado);
        _db.SaveChanges();

        var s = await _servico.CalcularAsync(hoje, 60, new DateOnly(2026, 12, 1));

        s.AtendimentosNoMes.Should().Be(1);
        s.AtendimentosComValorNoMes.Should().Be(0);
        s.TicketMedio.Should().BeNull();
    }

    [Fact]
    public async Task Horario_marcado_depois_de_hoje_protege_o_paciente_do_abandono()
    {
        var hoje = new DateOnly(2026, 12, 18);
        Horario(hoje.AddDays(-100), StatusAgendamento.Realizado);
        Horario(hoje.AddDays(7), StatusAgendamento.Agendado);
        _db.SaveChanges();

        var s = await _servico.CalcularAsync(hoje, 60, new DateOnly(2026, 12, 1));

        s.SemRetorno.Should().Be(0);
    }
}
