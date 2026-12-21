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

/// <summary>Convênios › A receber (nova Gestão, 21/12/2026): a conta de cada linha, os cartões e a glosa que não mexe em dinheiro.</summary>
public sealed class ConveniosAReceberTests : IDisposable
{
    private static readonly DateOnly Nov = new(2026, 11, 1);
    private static readonly DateOnly Hoje = new(2026, 12, 21);

    private readonly SqliteConnection _conexao = new("Data Source=:memory:");
    private readonly ClinicaDbContext _db;

    public ConveniosAReceberTests()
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

    private static AtendimentoNoDemonstrativo Atendido(int id, string convenio, DateOnly dia, decimal valor, bool semPreco = false)
        => new(id, convenio, $"Paciente {id}", dia, [new ItemDoAtendimento("Consulta", 1)], valor, semPreco, 0m);

    private static PagamentoDoConvenio Pago(string convenio, DateOnly mes, decimal valor)
        => new(1, convenio, mes, new DateOnly(2026, 12, 18), valor, "REF", "Teste");

    private static readonly Dictionary<string, PrazoDePagamento> Prazos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Amil"] = new(30, "Atendimento"), ["Petrobras"] = new(60, "Competencia"), ["SulAmerica"] = new(30, "EnvioDoLote")
    };

    private static PainelDoAReceber Painel(IEnumerable<AtendimentoNoDemonstrativo> atendimentos, IEnumerable<PagamentoDoConvenio>? pagos = null,
        Dictionary<string, DiferencaEncerrada>? encerradas = null, DateOnly? mes = null, DateOnly? hoje = null)
        => ConveniosAReceberNaTela.Montar(mes ?? Nov, hoje ?? Hoje, atendimentos, pagos ?? [], Prazos, encerradas ?? []);

    private static DiferencaEncerrada Glosa(decimal valor) => new(DestinoDaDiferenca.Glosa, valor, "sem autorização", new DateTime(2026, 12, 21), "Teste");

    [Fact]
    public void O_mes_vence_no_ultimo_dia_mais_o_prazo_e_sem_data_conhecida_nada_atrasa()
    {
        ConveniosAReceberNaTela.VenceEm(new(2026, 11, 14), Prazos["Amil"]).Should().Be(new DateOnly(2026, 12, 30));
        ConveniosAReceberNaTela.VenceEm(Nov, Prazos["Petrobras"]).Should().Be(new DateOnly(2027, 1, 29));
        ConveniosAReceberNaTela.VenceEm(Nov, Prazos["SulAmerica"]).Should().BeNull();
        ConveniosAReceberNaTela.VenceEm(Nov, null).Should().BeNull();

        var painel = Painel([Atendido(1, "SulAmerica", new(2026, 1, 5), 100m)], mes: new(2026, 1, 1));
        painel.DoMes.Single().Situacao.Should().Be(SituacaoDoAReceber.NoPrazo);
    }

    [Theory]
    [InlineData(100, 0, 0, SituacaoDoAReceber.NoPrazo, 100)]
    [InlineData(100, 100, 0, SituacaoDoAReceber.Pago, 0)]
    [InlineData(100, 99.96, 0, SituacaoDoAReceber.Pago, 0)]
    [InlineData(100, 80, 0, SituacaoDoAReceber.PagouMenos, 20)]
    [InlineData(100, 80, 20, SituacaoDoAReceber.Encerrado, 0)]
    [InlineData(100, 130, 0, SituacaoDoAReceber.PagouAMais, 0)]
    [InlineData(100, 95, 20, SituacaoDoAReceber.Encerrado, 0)] // o recurso pagou parte: a glosa encolhe, não vira crédito
    public void A_linha_diz_a_situacao_e_o_que_falta(double tabela, double entrou, double tirou, SituacaoDoAReceber situacao, double aberto)
    {
        var (produzido, pago, glosa) = ((decimal)tabela, (decimal)entrou, (decimal)tirou);
        var linha = Painel([Atendido(1, "Amil", new(2026, 11, 10), produzido)], pago > 0m ? [Pago("Amil", Nov, pago)] : [],
            glosa > 0m ? new() { ["Amil|2026-11"] = Glosa(glosa) } : null).DoMes.Single();

        linha.Situacao.Should().Be(situacao);
        linha.Aberto.Should().Be((decimal)aberto);
        (linha.Recebido + linha.Baixado + linha.Aberto).Should().BeGreaterThanOrEqualTo(linha.Produzido - ConveniosAReceberNaTela.Tolerancia);
    }

    [Fact]
    public void O_atendimento_sem_preco_fica_fora_da_soma_e_pede_acao()
    {
        var painel = Painel([Atendido(1, "Amil", new(2026, 11, 3), 120m), Atendido(2, "Amil", new(2026, 11, 4), 0m, semPreco: true),
            Atendido(3, "Petrobras", new(2026, 11, 4), 0m, semPreco: true)]);

        painel.DoMes.Single(l => l.ConvenioCodigo == "Petrobras").Situacao.Should().Be(SituacaoDoAReceber.SemPreco);
        painel.DoMes.Should().OnlyContain(l => l.PedeAcao);
        painel.DoMes.Single(l => l.ConvenioCodigo == "Amil").MediaPorAtendimento.Should().Be(120m);
        painel.Faixa.Should().Be(new FaixaDoAReceber(3, 1, 0));
        (painel.Cartoes.Produzido, painel.Cartoes.SemPreco).Should().Be((120m, 2));
    }

    [Fact]
    public void O_atraso_soma_os_meses_anteriores_e_o_que_ja_foi_pago_nao_volta()
    {
        var painel = Painel(
            [Atendido(1, "Amil", new(2026, 10, 5), 1120m), Atendido(2, "Petrobras", new(2026, 10, 5), 300m), Atendido(3, "Amil", new(2026, 9, 5), 90m),
             Atendido(4, "Amil", new(2026, 11, 5), 500m)],
            [Pago("Amil", new(2026, 9, 1), 90m)]);

        painel.Anteriores.Select(l => (l.ConvenioCodigo, l.Mes.Month, l.Situacao)).Should().Equal(
            ("Amil", 10, SituacaoDoAReceber.Atrasado), ("Petrobras", 10, SituacaoDoAReceber.NoPrazo));
        painel.Cartoes.Atrasado.Should().Be(1120m);
        painel.Cartoes.NotaDoAtraso.Should().Contain("outubro · venceu há 21 dias");
        painel.Cartoes.NoPrazo.Should().Be(800m);
    }

    [Fact]
    public void O_que_falta_depois_do_valor_digitado_so_aparece_quando_falta()
    {
        var linha = Painel([Atendido(1, "Amil", new(2026, 11, 3), 120m)]).DoMes.Single();
        ConveniosAReceberNaTela.FaltaDepoisDe(linha, 100m).Should().Be(20m);
        ConveniosAReceberNaTela.FaltaDepoisDe(linha, 120m).Should().BeNull();
        ConveniosAReceberNaTela.FaltaDepoisDe(linha, 150m).Should().BeNull();
        ConveniosAReceberNaTela.FaltaDepoisDe(linha, null).Should().BeNull();
    }

    [Fact]
    public async Task Pagou_menos_fica_em_aberto_ate_marcar_a_glosa_e_a_glosa_se_desfaz()
    {
        var servico = await ComUmaConsultaAsync(150m);
        var demonstrativos = Demonstrativos();
        await demonstrativos.RegistrarPagamentoAsync("Amil", Nov, new(2026, 12, 18), 130m, "2026/11", "Teste", Hoje);

        var antes = (await servico.PainelAsync(Nov, Hoje)).DoMes.Single();
        (antes.Situacao, antes.Aberto).Should().Be((SituacaoDoAReceber.PagouMenos, 20m));
        var lancamentos = await _db.Lancamentos.AsNoTracking().CountAsync();

        await FluentActions.Awaiting(() => servico.EncerrarAsync("Amil", Nov, DestinoDaDiferenca.Glosa, "  ", Hoje, "Teste"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*motivo*");
        await servico.EncerrarAsync("Amil", Nov, DestinoDaDiferenca.Glosa, "sem autorização", Hoje, "Teste");
        var depois = (await servico.PainelAsync(Nov, Hoje)).DoMes.Single();
        (depois.Situacao, depois.Aberto, depois.Baixado, depois.Recebido).Should().Be((SituacaoDoAReceber.Encerrado, 0m, 20m, 130m));
        (await _db.Lancamentos.AsNoTracking().CountAsync()).Should().Be(lancamentos, "a glosa não é dinheiro: não lança nada");
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == ConveniosAReceberService.AcaoEncerrou).Select(e => e.Detalhe).SingleAsync())
            .Should().Contain("sem autorização");
        (await _db.Auditoria.AsNoTracking().AnyAsync(e => e.Acao == AuditoriaDeConfiguracao.Acao)).Should().BeFalse("a decisão tem o evento dela");

        await servico.ReabrirAsync("Amil", Nov, "Teste");
        (await servico.PainelAsync(Nov, Hoje)).DoMes.Single().Aberto.Should().Be(20m);
        await FluentActions.Awaiting(() => servico.ReabrirAsync("Amil", Nov, "Teste")).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task No_prazo_e_sem_pagamento_nao_ha_diferenca_a_decidir()
    {
        var servico = await ComUmaConsultaAsync(150m);
        await new ParametrosService(new ClinicaRepositorio(_db)).DefinirPrazoDePagamentoAsync("Amil", 30, "Atendimento");

        await FluentActions.Awaiting(() => servico.EncerrarAsync("Amil", Nov, DestinoDaDiferenca.Perda, "engano", Hoje, "Teste"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*no prazo*");
        await servico.EncerrarAsync("Amil", Nov, DestinoDaDiferenca.Perda, "convênio encerrou o contrato", new DateOnly(2027, 1, 5), "Teste");
        (await servico.PainelAsync(Nov, new DateOnly(2027, 1, 5))).DoMes.Single().Situacao.Should().Be(SituacaoDoAReceber.Encerrado);
    }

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
        return new ConveniosAReceberService(repo, Demonstrativos(), new ParametrosService(repo));
    }
}
