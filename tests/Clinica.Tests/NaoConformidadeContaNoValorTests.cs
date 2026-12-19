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
/// 18/12/2026 (direção: "nada se baseia por guia"): a NÃO CONFORMIDADE é problema da GUIA; o atendimento
/// aconteceu. O valor da gestão (Saúde dos pacientes, DRE do Resultado do mês) é o MESMO com e sem ela, bate com
/// a Produção pela tabela, e a guia é avisada à parte.
/// </summary>
public sealed class NaoConformidadeContaNoValorTests : IDisposable
{
    private const string Cod = "UnimedIntercambio";
    private static readonly DateOnly Hoje = new(2026, 12, 18);
    private static readonly DateOnly Mes = new(2026, 12, 1);
    private static readonly DateOnly Fim = new(2026, 12, 31);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly ValorDoAtendimentoService _valores;

    public NaoConformidadeContaNoValorTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _valores = new ValorDoAtendimentoService(_repo, new PrecoConvenioService(_repo));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    /// <summary>Duas sessões realizadas de convênio (acupuntura 100 + eletro 250, e acupuntura 100), tudo baixado.</summary>
    private async Task<List<int>> PrepararAsync()
    {
        var pac = new Paciente { Nome = "Maria Souza", Convenio = Convenio.UnimedIntercambio, ConvenioCodigo = Cod };
        var pro = new Profissional { Nome = "Dra. Agulha", Ativo = true };
        _db.AddRange(pac, pro);
        _db.PrecosConvenio.AddRange(
            new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Acupuntura, Valor = 100m },
            new PrecoConvenio { ConvenioCodigo = Cod, Tipo = TipoCodigo.Eletroacupuntura, Valor = 250m });
        await _db.SaveChangesAsync();

        var ids = new List<int>();
        foreach (var (dia, eletro) in new[] { (new DateOnly(2026, 12, 3), true), (new DateOnly(2026, 12, 10), false) })
        {
            var a = new Atendimento
            {
                PacienteId = pac.Id, Data = dia, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 30)),
                Modalidade = eletro ? ModalidadeAtendimento.AcupunturaComEletro : ModalidadeAtendimento.AcupunturaSimples
            };
            _db.Atendimentos.Add(a);
            await _db.SaveChangesAsync();
            ids.Add(a.Id);
            _db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = a.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
                DataPrevistaFaturamento = dia, Status = StatusCodigo.Baixado, DataBaixa = dia
            });
            if (eletro)
                _db.Codigos.Add(new CodigoFaturamento
                {
                    AtendimentoId = a.Id, Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo,
                    DataPrevistaFaturamento = dia.AddDays(1), Status = StatusCodigo.Baixado, DataBaixa = dia.AddDays(1)
                });
            _db.Agendamentos.Add(new Agendamento
            {
                PacienteId = pac.Id, ProfissionalId = pro.Id, AtendimentoId = a.Id,
                DataHora = dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado,
                ModalidadePrevista = a.Modalidade, ModalidadeCodigo = "Acupuntura"
            });
        }
        await _db.SaveChangesAsync();
        return ids;
    }

    /// <summary>A eletro da primeira sessão vira não conformidade (a guia foi justificada numa rodada).</summary>
    private async Task EletroEmNaoConformidadeAsync()
    {
        _db.ChangeTracker.Clear();
        var eletro = await _db.Codigos.SingleAsync(c => c.Tipo == TipoCodigo.Eletroacupuntura);
        eletro.Status = StatusCodigo.NaoConformidade;
        eletro.DataBaixa = null;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task<decimal> ProducaoPelaTabelaAsync()
        => (await new ProducaoPorAtendimentoService(_repo, new PrecoConvenioService(_repo)).LerAsync(Mes, Fim))
            .Sum(p => p.ValorTabela);

    [Fact]
    public async Task O_valor_de_tabela_com_nao_conformidade_e_igual_ao_sem()
    {
        var ids = await PrepararAsync();
        var sem = await _valores.TabelaDoPeriodoAsync(ids, Mes, Fim);
        sem.ComGuiaEmNaoConformidade.Should().BeEmpty();

        await EletroEmNaoConformidadeAsync();
        var com = await _valores.TabelaDoPeriodoAsync(ids, Mes, Fim);

        com.Valores.Should().BeEquivalentTo(sem.Valores);
        com.Valores.Values.Sum().Should().Be(450m);
        com.ComGuiaEmNaoConformidade.Should().Equal(ids[0]);
        (await _valores.TabelaAsync(ids, Mes, Fim)).Should().BeEquivalentTo(sem.Valores);
    }

    [Fact]
    public async Task Saude_dos_pacientes_bate_com_a_Producao_pela_tabela_e_avisa_a_guia()
    {
        await PrepararAsync();
        await EletroEmNaoConformidadeAsync();
        var saude = new SaudeDosPacientesService(_repo, _valores);

        var s = await saude.CalcularAsync(Hoje, 60, Mes);

        s.ReceitaNoMes.Should().Be(450m).And.Be(await ProducaoPelaTabelaAsync());
        s.AtendimentosComValorNoMes.Should().Be(2);
        s.AtendimentosComGuiaEmNaoConformidadeNoMes.Should().Be(1);
        GuiaEmNaoConformidade.Aviso(s.AtendimentosComGuiaEmNaoConformidadeNoMes).Should().StartWith("1 atendimento com guia em não conformidade");
    }

    [Fact]
    public async Task DRE_produz_o_mesmo_com_e_sem_nao_conformidade_e_avisa_a_guia()
    {
        await PrepararAsync();
        var dre = new DreGerencialService(_repo, _valores, new RepasseService(_repo));
        var sem = await dre.CalcularAsync(2026, 12);
        sem.AtendimentosComGuiaEmNaoConformidade.Should().Be(0);

        await EletroEmNaoConformidadeAsync();
        var com = await dre.CalcularAsync(2026, 12);

        com.Produzido.Should().Be(sem.Produzido).And.Be(450m).And.Be(await ProducaoPelaTabelaAsync());
        com.AtendimentosComPreco.Should().Be(sem.AtendimentosComPreco);
        com.AtendimentosComGuiaEmNaoConformidade.Should().Be(1);
    }

    [Fact]
    public void O_aviso_so_aparece_quando_ha_nao_conformidade()
    {
        GuiaEmNaoConformidade.Aviso(0).Should().BeNull();
        GuiaEmNaoConformidade.Aviso(1).Should().Be(
            "1 atendimento com guia em não conformidade: o valor já conta, a guia se resolve no faturamento.");
        GuiaEmNaoConformidade.Aviso(3).Should().StartWith("3 atendimentos com guia em não conformidade:");
    }
}
