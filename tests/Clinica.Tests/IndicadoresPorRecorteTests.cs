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

/// <summary>A tabela "O que vale mais" de Indicadores e metas: os três recortes somam o mesmo total.</summary>
public class IndicadoresPorRecorteTests
{
    private static readonly DateOnly Mes = new(2026, 12, 1);

    private static SessaoNoRecorte S(int dia, decimal valor, string tipo = "Consulta", string quem = "1", string pagador = "Particular",
        decimal? margem = null, bool semPreco = false, int mes = 12)
        => new(new DateOnly(2026, mes, dia), valor, semPreco, margem, new(tipo, tipo), new(quem, "Prof " + quem), new(pagador, pagador));

    private static PainelPorRecorte Painel(IReadOnlyList<SessaoNoRecorte> mes, IReadOnlyList<SessaoNoRecorte>? antes = null)
        => new(Mes, new DateOnly(2026, 12, 21), new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 21), mes, antes ?? []);

    [Fact]
    public void Os_tres_recortes_somam_o_mesmo_total()
    {
        var p = Painel([S(1, 100m, "Consulta", "1", "Unimed", 60m), S(2, 50m, "BSV", "2", "Unimed", 10m), S(3, 0m, "BSV", "1", "Petrobras", semPreco: true)]);

        foreach (var r in PainelPorRecorteNaTela.Recortes)
        {
            var linhas = p.Linhas(r);
            linhas.Sum(l => l.Sessoes).Should().Be(p.Total.Sessoes);
            linhas.Sum(l => l.Producao).Should().Be(p.Total.Producao);
            linhas.Sum(l => l.Margem).Should().Be(p.Total.Margem);
        }
        p.Total.PorSessao.Should().Be(75m, "a sessão sem preço não puxa a média para baixo");
        p.Total.MargemPorSessao.Should().Be(35m);
        p.Linhas(RecorteDosIndicadores.Convenio).Select(l => l.Nome).Should().Equal("Unimed", "Petrobras");
    }

    [Fact]
    public void Sessao_ja_lancada_para_depois_de_hoje_conta_no_mes_mas_nao_na_variacao()
    {
        var p = Painel([S(5, 10m), S(6, 10m), S(28, 10m)], [S(5, 10m, mes: 11), S(6, 10m, mes: 11)]);

        var linha = p.Linhas(RecorteDosIndicadores.Tipo).Should().ContainSingle().Subject;
        linha.Sessoes.Should().Be(3);
        linha.Variacao.Should().Be(0);
    }

    [Fact]
    public void Quem_atendeu_so_no_mes_anterior_continua_na_tabela_e_grupo_sem_preco_nao_vira_zero()
    {
        var p = Painel([S(5, 0m, "Infusao", semPreco: true)],
            [S(5, 10m, "BSV", mes: 11), S(6, 10m, "BSV", mes: 11), S(7, 10m, "BSV", mes: 11)]);

        var linhas = p.Linhas(RecorteDosIndicadores.Tipo);
        linhas.Single(l => l.Chave == "BSV").Situacao.Should().Be(SituacaoTendencia.Sumiu);
        var infusao = linhas.Single(l => l.Chave == "Infusao");
        infusao.PorSessao.Should().BeNull();
        infusao.MargemPorSessao.Should().BeNull();
        PainelPorRecorteNaTela.SemPreco(infusao).Should().Be("1 sessão sem preço, fora da produção");
    }

    [Fact]
    public void Convenio_e_grupo_sem_nome_nao_viram_meta()
    {
        var linha = Painel([S(5, 10m)]).Linhas(RecorteDosIndicadores.Tipo).Single();
        PainelPorRecorteNaTela.AceitaMeta(RecorteDosIndicadores.Tipo, linha).Should().BeTrue();
        PainelPorRecorteNaTela.AceitaMeta(RecorteDosIndicadores.Convenio, linha).Should().BeFalse();
        PainelPorRecorteNaTela.AceitaMeta(RecorteDosIndicadores.Profissional, linha with { Chave = "" }).Should().BeFalse("sem profissional não é uma pessoa");
    }

    [Fact]
    public void O_csv_so_leva_a_margem_de_quem_ve_o_financeiro()
    {
        var p = Painel([S(5, 10m, margem: 4m)]);
        foreach (var comMargem in new[] { true, false })
        {
            var cabecalho = PainelPorRecorteNaTela.CabecalhoDoCsv(comMargem);
            cabecalho.Contains("Margem por sessão").Should().Be(comMargem);
            PainelPorRecorteNaTela.Csv(p, comMargem).Should().HaveCount(3).And.OnlyContain(l => l.Count == cabecalho.Count);
        }
    }
}

/// <summary>A mesma tabela lida do banco: as sessões, a produção e a margem são as das outras telas.</summary>
public sealed class IndicadoresPorRecorteNoBancoTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 21);
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;

    public IndicadoresPorRecorteNoBancoTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task Le_o_mes_e_o_mesmo_trecho_do_anterior_com_a_margem_da_margem_por_sessao()
    {
        var quem = new Profissional { Nome = "Dra. Helena", Ativo = true };
        var doPlano = new Paciente { Nome = "Maria", Convenio = Convenio.UnimedIntercambio, ConvenioCodigo = "UnimedIntercambio" };
        _db.AddRange(quem, doPlano);
        await _db.SaveChangesAsync();
        Consulta(doPlano, quem, new DateOnly(2026, 12, 3), 250m);
        Consulta(doPlano, null, new DateOnly(2026, 12, 4), 150m);
        Consulta(doPlano, quem, new DateOnly(2026, 11, 10), 200m);
        Consulta(doPlano, quem, new DateOnly(2026, 11, 25), 200m);
        await _db.SaveChangesAsync();
        var repo = new ClinicaRepositorio(_db);
        var margem = new MargemService(repo, new EstoqueService(repo), new RepasseService(repo));
        var servico = new IndicadoresPorRecorteService(repo, new ValorDoAtendimentoService(repo, new PrecoConvenioService(repo)), margem);

        var p = await servico.LerAsync(Hoje, Hoje, comMargem: true);

        p.Total.Sessoes.Should().Be(2);
        p.Total.SessoesAntes.Should().Be(1, "25/11 fica fora do trecho de 1 a 21");
        p.Total.Producao.Should().Be(400m);
        p.Linhas(RecorteDosIndicadores.Convenio).Should().ContainSingle().Which.Nome.Should().Be("Particular", "pagou particular, ainda que tenha plano");
        p.Linhas(RecorteDosIndicadores.Profissional).Select(l => l.Nome).Should().Equal(quem.Rotulo, "Sem profissional");
        var total = (await margem.CalcularAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31))).Total;
        p.Total.Margem.Should().Be(total.Margem);
        p.Total.MargemPorSessao.Should().Be(total.MargemPorSessao);

        (await servico.LerAsync(Hoje, Hoje, comMargem: false)).Total.MargemPorSessao.Should().BeNull();
        (await servico.LerAsync(new DateOnly(2027, 1, 1), Hoje, comMargem: true)).NaoComecou.Should().BeTrue();
    }

    /// <summary>Consulta particular realizada e paga no balcão.</summary>
    private void Consulta(Paciente p, Profissional? quem, DateOnly dia, decimal pago)
    {
        var a = new Atendimento
        {
            PacienteId = p.Id, Data = dia, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 0)), Particular = true,
            Modalidade = ModalidadeAtendimento.Consulta, ModalidadeCodigo = "Consulta"
        };
        _db.Atendimentos.Add(a);
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = pago, Data = dia, DataPagamento = dia,
            Descricao = "Consulta", FormaPagamento = FormaPagamento.Pix, Atendimento = a, PacienteId = p.Id
        });
        if (quem is not null)
            _db.Agendamentos.Add(new Agendamento
            {
                PacienteId = p.Id, ProfissionalId = quem.Id, Atendimento = a, DataHora = dia.ToDateTime(new TimeOnly(9, 0)),
                Status = StatusAgendamento.Realizado, ModalidadePrevista = ModalidadeAtendimento.Consulta, ModalidadeCodigo = "Consulta"
            });
    }
}
