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

/// <summary>Equipe e repasse › Profissionais (nova Gestão, 21/12/2026): a sala que sai da agenda, o resumo do repasse e a ausência.</summary>
public sealed class EquipeDaClinicaTests : IDisposable
{
    private static readonly DateTime Agora = new(2026, 12, 21, 10, 0, 0);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly ClinicaDbContext _db;

    public EquipeDaClinicaTests()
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

    private static RegraRepasse Regra(TipoCodigo tipo, decimal valor, string? convenio = null) => new()
    {
        ProfissionalId = 1, TipoGuia = tipo, ConvenioCodigo = convenio, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor, Ativa = true
    };

    private static string? Resumo(params RegraRepasse[] regras)
        => EquipeDaClinicaNaTela.ResumoDoRepasse(ValoresDoRepasseNaTela.Montar([new Profissional { Id = 1, Nome = "Dra. Ana" }], regras, new(2026, 12, 1)).Single());

    [Fact]
    public void O_resumo_do_repasse_conta_valores_excecoes_e_diz_a_regra_antiga()
    {
        Resumo().Should().Be("sem valor");
        Resumo(Regra(TipoCodigo.Acupuntura, 80m)).Should().Be("1 valor");
        Resumo(Regra(TipoCodigo.Acupuntura, 80m), Regra(TipoCodigo.Bsv, 150m), Regra(TipoCodigo.Acupuntura, 65m, "Amil"))
            .Should().Be("2 valores · 1 exceção");
        Resumo(new RegraRepasse { ProfissionalId = 1, Base = BaseRepasse.PercentualDaReceita, Percentual = 35m, Ativa = true }).Should().Be("regra antiga");
    }

    [Fact]
    public async Task A_lista_junta_a_sala_da_agenda_e_a_ausencia_que_vem_do_fechamento()
    {
        var ana = new Profissional { Nome = "Dra. Ana", Ordem = 1 };
        var bruno = new Profissional { Nome = "Dr. Bruno", Ordem = 2 };
        var saiu = new Profissional { Nome = "Dr. Antigo", Ativo = false };
        var azul = new Sala { Nome = "Azul", Ordem = 1 };
        var verde = new Sala { Nome = "Verde", Ordem = 2 };
        var paciente = new Paciente { Nome = "Paciente Teste", Convenio = Convenio.Amil, ConvenioCodigo = "Amil" };
        _db.AddRange(ana, bruno, saiu, azul, verde, paciente);
        await _db.SaveChangesAsync();
        _db.AddRange(
            new Agendamento { PacienteId = paciente.Id, ProfissionalId = ana.Id, SalaId = azul.Id, DataHora = Agora.AddDays(-3), DuracaoMinutos = 30 },
            new Agendamento { PacienteId = paciente.Id, ProfissionalId = bruno.Id, SalaId = verde.Id, DataHora = Agora.AddDays(-200), DuracaoMinutos = 30 },
            new BloqueioAgenda { ProfissionalId = ana.Id, Inicio = Agora.Date.AddDays(-1), Fim = Agora.Date.AddDays(3), Motivo = "Férias" },
            new BloqueioAgenda { ProfissionalId = bruno.Id, Inicio = Agora.Date.AddDays(20), Fim = Agora.Date.AddDays(21), Motivo = "Folga" });
        await _db.SaveChangesAsync();

        // ListarAsync corta pelo relógio do computador; o quadro do ano é o de "agora".
        var painel = await Servico().LerAsync(Agora, comRepasse: true);

        painel.Profissionais.Select(p => p.Cadastro.Nome).Should().Equal("Dra. Ana", "Dr. Bruno", "Dr. Antigo");
        painel.Ativos.Should().Be(2);
        var daAna = painel.Profissionais[0];
        daAna.Salas.Select(s => s.Nome).Should().Equal("Azul");
        daAna.Ausencia.Should().Be("Férias até 23/12");
        daAna.DiasNoAno(2026).Should().Be("4 dias de férias em 2026");
        daAna.Repasse.Should().Be("sem valor");
        painel.ForaHoje.Should().Be(1);
        painel.Profissionais[1].Salas.Should().BeEmpty("o horário de meses atrás não diz onde ele atende hoje");
        painel.Profissionais.Where(p => EquipeDaClinicaNaTela.AtendeNaSala(p, azul.Id)).Should().ContainSingle();
        painel.Profissionais.Should().OnlyContain(p => EquipeDaClinicaNaTela.AtendeNaSala(p, null));

        (await Servico().LerAsync(Agora, comRepasse: false)).Profissionais.Should().OnlyContain(p => p.Repasse == null);
    }

    private EquipeDaClinicaService Servico()
    {
        var repo = new ClinicaRepositorio(_db);
        return new EquipeDaClinicaService(repo, new EquipeService(repo), new BloqueioAgendaService(repo, new AgendaService(repo, new AtendimentoService(repo))), new RepasseService(repo));
    }
}
