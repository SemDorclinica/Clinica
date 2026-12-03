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
/// A PROVISÃO POR OPERADORA (dez/2026). O que estes testes prendem: o esperado é a tabela menos a
/// perda CADASTRADA (sem cadastro é "não cadastrada", nunca um percentual inventado); o depósito abate a
/// competência mais antiga; o que passa do esperado aparece como excedente, não some; e a idade do a
/// receber conta do FIM do mês da competência. Dados fictícios.
/// </summary>
public class ProvisaoPorOperadoraTests
{
    private static readonly DateOnly Inicio = new(2026, 7, 1);
    private static readonly DateOnly Hoje = new(2026, 12, 3);
    private const string Petro = nameof(Convenio.Petrobras);
    private const string Amil = nameof(Convenio.Amil);

    private static readonly IReadOnlyList<PrecoConvenio> Tabela =
    [
        new() { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 100m },
        new() { ConvenioCodigo = Amil, Tipo = TipoCodigo.Acupuntura, Valor = 80m },
    ];

    private static int _id;

    private static SessaoDoDemonstrativo Sessao(string convenio, int mes, bool particular = false,
        TipoCodigo tipo = TipoCodigo.Acupuntura, StatusCodigo status = StatusCodigo.Aberto)
        => new(++_id, new DateOnly(2026, mes, 10), ModalidadeAtendimento.AcupunturaSimples, null, particular, null,
            Enum.Parse<Convenio>(convenio), convenio, [new GuiaDoDemonstrativo(tipo, null, status)]);

    private static EntradaDeConvenio Entrada(string convenio, decimal valor, int mes = 11, int? guia = null)
        => new(++_id, convenio, Enum.Parse<Convenio>(convenio), new DateOnly(2026, mes, 20), valor, guia, null, "Depósito", "gestora");

    private static ProvisaoPorOperadora Montar(IReadOnlyList<SessaoDoDemonstrativo> sessoes,
        IReadOnlyDictionary<string, decimal>? perdas = null, params EntradaDeConvenio[] entradas)
        => ProvisaoPorOperadoraService.Montar(Inicio, Hoje, sessoes, Tabela, perdas ?? new Dictionary<string, decimal>(), entradas);

    [Fact]
    public void O_esperado_e_a_tabela_menos_a_perda_cadastrada()
    {
        var p = Montar([Sessao(Petro, 11), Sessao(Petro, 11)], new Dictionary<string, decimal> { [Petro] = 12.5m });

        var petro = p.Linhas.Single();
        petro.Produzido.Should().Be(200m);
        petro.PerdaPercentual.Should().Be(12.5m);
        petro.PerdaEsperada.Should().Be(25m);
        petro.Esperado.Should().Be(175m);
        petro.AReceber.Should().Be(175m);
        p.SemPerdaCadastrada.Should().Be(0);
    }

    [Fact]
    public void Sem_perda_cadastrada_a_conta_usa_zero_e_diz_que_usou()
    {
        var p = Montar([Sessao(Petro, 11)]);

        p.Linhas.Single().PerdaPercentual.Should().BeNull("não cadastrada não é 0%");
        p.Linhas.Single().Esperado.Should().Be(100m);
        p.SemPerdaCadastrada.Should().Be(1);
        LeituraDaProvisao.Perda(null).Should().Be("não cadastrada");
        LeituraDaProvisao.Perda(0m).Should().Be("0%");
        LeituraDaProvisao.AvisoSemPerda(1).Should().Contain("usa 0%");
        LeituraDaProvisao.AvisoSemPerda(0).Should().BeNull();
    }

    [Fact]
    public void O_deposito_abate_a_competencia_mais_antiga_primeiro()
    {
        var p = Montar([Sessao(Petro, 8), Sessao(Petro, 9), Sessao(Petro, 11)], null, Entrada(Petro, 150m));

        var c = p.Linhas.Single().Competencias;
        c.Select(x => x.Mes.Month).Should().Equal(8, 9, 11);
        c.Select(x => x.Recebido).Should().Equal(100m, 50m, 0m);
        c.Select(x => x.AReceber).Should().Equal(0m, 50m, 100m);
        p.Linhas.Single().Recebido.Should().Be(150m);
        p.Linhas.Single().AReceber.Should().Be(150m);
        p.Linhas.Single().Excedente.Should().Be(0m);
    }

    [Fact]
    public void O_que_entra_alem_do_esperado_vira_excedente_e_nao_some()
    {
        var p = Montar([Sessao(Petro, 11)], new Dictionary<string, decimal> { [Petro] = 20m }, Entrada(Petro, 95m));

        p.Linhas.Single().AReceber.Should().Be(0m);
        p.Linhas.Single().Excedente.Should().Be(15m);
        p.Total.Excedente.Should().Be(15m);
    }

    [Fact]
    public void A_idade_conta_do_fim_do_mes_da_competencia()
    {
        // Hoje é 03/12: dezembro é o mês corrente; novembro acabou há 3 dias; outubro há 33; setembro há 64; agosto há 94.
        new[] { 12, 11, 10, 9, 8 }.Select(m => LeituraDaProvisao.FaixaDe(new DateOnly(2026, m, 1), Hoje)).Should().Equal(0, 1, 2, 3, 4);

        var p = Montar([Sessao(Petro, 8), Sessao(Petro, 11), Sessao(Petro, 12)]);
        p.Linhas.Single().Faixas.Should().Equal(100m, 100m, 0m, 0m, 100m);
        p.Total.Faixas.Sum().Should().Be(p.Total.AReceber);
        LeituraDaProvisao.TomDaFaixa(4).Should().Be("perigo");
    }

    [Fact]
    public void A_faixa_vai_do_sem_o_dinheiro_velho_ate_a_tabela_cheia()
    {
        // Agosto (mais de 90 dias) e novembro, perda de 10%, e um depósito que quita metade de agosto.
        var p = Montar([Sessao(Petro, 8), Sessao(Petro, 11)], new Dictionary<string, decimal> { [Petro] = 10m }, Entrada(Petro, 45m));

        var f = p.Faixa();
        f.Provavel.Should().Be(135m);    // 45 que faltam de agosto + 90 de novembro
        f.Pessimista.Should().Be(90m);   // sem agosto, que passou de 90 dias
        f.Otimista.Should().Be(155m);    // (100 − 45) + 100: as mesmas competências a tabela cheia
    }

    [Fact]
    public void Sem_nada_a_receber_a_faixa_e_zero_nas_tres_pontas()
    {
        var f = Montar([Sessao(Petro, 11)], null, Entrada(Petro, 100m)).Faixa();
        (f.Pessimista, f.Provavel, f.Otimista).Should().Be((0m, 0m, 0m));
    }

    [Fact]
    public void Particular_fica_de_fora_e_guia_sem_preco_e_contada()
    {
        var p = Montar([Sessao(Petro, 11, particular: true), Sessao(Amil, 11, tipo: TipoCodigo.Consulta), Sessao(Amil, 11),
            Sessao(Amil, 11, status: StatusCodigo.NaoAplicavel)]);

        var amil = p.Linhas.Single();
        amil.Codigo.Should().Be(Amil);
        amil.Produzido.Should().Be(80m);
        amil.GuiasSemPreco.Should().Be(1);
        LeituraDaProvisao.AvisoSemPreco(1).Should().Contain("1 guia sem preço");
    }

    [Fact]
    public void Operadora_que_pagou_sem_producao_na_janela_aparece_com_o_excedente()
    {
        var p = Montar([Sessao(Petro, 11)], null, Entrada(Amil, 300m, guia: 9));

        p.Linhas.Select(l => l.Codigo).Should().Equal(Petro, Amil); // maior a receber primeiro
        p.Linhas[1].Excedente.Should().Be(300m);
        p.Total.Recebido.Should().Be(300m);
        LeituraDaProvisao.OrigemDaEntrada(p.Entradas.Single()).Should().Be("Receita de guia");
    }

    [Fact]
    public void Operadora_so_com_guia_que_nao_vale_nada_nao_ganha_linha()
    {
        var semGuia = new SessaoDoDemonstrativo(++_id, new DateOnly(2026, 11, 10), ModalidadeAtendimento.AcupunturaSimples, null, false, null,
            Convenio.Amil, Amil, [new GuiaDoDemonstrativo(TipoCodigo.Acupuntura, null, StatusCodigo.NaoAplicavel)]);

        Montar([semGuia]).Linhas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("12,5", 12.5)]
    [InlineData(" 8% ", 8)]
    [InlineData("0", 0)]
    public void O_percentual_digitado_aceita_virgula_e_o_sinal(string texto, double esperado)
        => LeituraDaProvisao.LerPercentual(texto).Should().Be((decimal)esperado);

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("101")]
    [InlineData("-1")]
    public void Percentual_invalido_e_nulo(string texto) => LeituraDaProvisao.LerPercentual(texto).Should().BeNull();

    [Fact]
    public async Task O_servico_registra_o_deposito_no_caixa_e_a_conta_o_enxerga()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(db);
        var parametros = new ParametrosService(repo);
        var servico = new ProvisaoPorOperadoraService(repo, new PrecoConvenioService(repo), parametros, new FinanceiroService(repo));

        var paciente = new Paciente { Nome = "Rui Exemplo", Convenio = Convenio.Petrobras, ConvenioCodigo = Petro, Sexo = Sexo.Masculino };
        db.Pacientes.Add(paciente);
        db.Add(new PrecoConvenio { ConvenioCodigo = Petro, Tipo = TipoCodigo.Acupuntura, Valor = 100m });
        db.SaveChanges();
        foreach (var data in new[] { new DateOnly(2026, 6, 20), new DateOnly(2026, 9, 5), new DateOnly(2026, 11, 5) })
            db.Add(new Atendimento
            {
                PacienteId = paciente.Id, Data = data, Modalidade = ModalidadeAtendimento.AcupunturaSimples,
                Codigos = { new CodigoFaturamento { Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = data, Status = StatusCodigo.Baixado } }
            });
        // Não contam: previsto, de antes do início, e entrada que não é de convênio.
        db.Add(new LancamentoFinanceiro { Data = Hoje, Tipo = TipoLancamento.Entrada, Descricao = "previsto", Valor = 999m,
            Status = StatusLancamento.Previsto, FormaPagamento = FormaPagamento.Convenio, ConvenioCodigo = Petro });
        db.Add(new LancamentoFinanceiro { Data = new DateOnly(2026, 6, 1), DataPagamento = new DateOnly(2026, 6, 1), Tipo = TipoLancamento.Entrada,
            Descricao = "antigo", Valor = 999m, Status = StatusLancamento.Realizado, FormaPagamento = FormaPagamento.Convenio, ConvenioCodigo = Petro });
        db.Add(new LancamentoFinanceiro { Data = Hoje, DataPagamento = Hoje, Tipo = TipoLancamento.Entrada, Descricao = "pix", Valor = 999m,
            Status = StatusLancamento.Realizado, FormaPagamento = FormaPagamento.Pix });
        db.SaveChanges();

        await parametros.DefinirInicioDaProvisaoAsync(Inicio, Hoje);
        await parametros.DefinirPerdaEsperadaAsync(Petro, 10m);
        var deposito = await servico.RegistrarDepositoAsync(Petro, new DateOnly(2026, 11, 28), 120m, "GRD 123", null, "gestora", Hoje);
        db.ChangeTracker.Clear();

        var p = await servico.GerarAsync(Hoje);

        p.Inicio.Should().Be(Inicio);
        var petro = p.Linhas.Single();
        petro.Produzido.Should().Be(200m, "a sessão de junho é de antes do início da conta");
        petro.Esperado.Should().Be(180m);
        petro.Recebido.Should().Be(120m);
        petro.AReceber.Should().Be(60m);
        petro.Competencias.Select(c => c.AReceber).Should().Equal(0m, 60m);
        var entrada = p.Entradas.Single();
        entrada.Id.Should().Be(deposito.Id);
        entrada.Referencia.Should().Be("GRD 123");
        entrada.CriadoPor.Should().Be("gestora");
        LeituraDaProvisao.OrigemDaEntrada(entrada).Should().Be("Depósito");

        await parametros.DefinirPerdaEsperadaAsync(Petro, null);
        (await parametros.PerdaEsperadaPorConvenioAsync()).Should().BeEmpty("nulo remove o cadastro: volta a 'não cadastrada'");
    }

    [Fact]
    public void O_gerencial_troca_o_que_a_operadora_pagou_no_mes_pelo_que_o_mes_produziu()
    {
        Clinica.Application.Modelos.LancamentoDatado L(TipoLancamento tipo, decimal valor, bool operadora = false, int mes = 11,
            StatusLancamento status = StatusLancamento.Realizado)
            => new(new DateOnly(2026, mes, 15), null, new DateOnly(2026, mes, 15), tipo, status, valor, null) { DeOperadora = operadora };
        var lancamentos = new[]
        {
            L(TipoLancamento.Entrada, 1000m),                       // particular do mês
            L(TipoLancamento.Entrada, 400m, operadora: true),       // depósito que caiu no mês (produção antiga)
            L(TipoLancamento.Entrada, 999m, operadora: true, status: StatusLancamento.Cancelado),
            L(TipoLancamento.Entrada, 999m, operadora: true, mes: 10),
            L(TipoLancamento.Saida, 300m),
        };
        var provisao = ProvisaoPorOperadoraService.Montar(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30),
            [Sessao(Petro, 11), Sessao(Petro, 11)], Tabela, new Dictionary<string, decimal> { [Petro] = 10m }, []);

        var g = ResultadoGerencialService.Apurar(2026, 11, lancamentos, provisao);

        g.ReceitaDaCompetencia.Should().Be(1400m);
        g.ConveniosNaCompetencia.Should().Be(400m);
        g.ProvisaoDosConvenios.Should().Be(180m);
        g.Receita.Should().Be(1180m);
        g.Resultado.Should().Be(880m);
        g.OperadorasSemPerda.Should().Be(0);
        LeituraDaProvisao.ResumoGerencial(g).Should().Contain("saem").And.Contain("400");
        LeituraDaProvisao.RessalvaDoGerencial(g).Should().BeNull();
    }

    [Fact]
    public async Task Deposito_futuro_sem_operadora_ou_sem_valor_e_recusado()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var repo = new ClinicaRepositorio(db);
        var servico = new ProvisaoPorOperadoraService(repo, new PrecoConvenioService(repo), new ParametrosService(repo), new FinanceiroService(repo));

        await FluentActions.Awaiting(() => servico.RegistrarDepositoAsync(Petro, Hoje.AddDays(1), 10m, null, null, "g", Hoje))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*data futura*");
        await FluentActions.Awaiting(() => servico.RegistrarDepositoAsync(" ", Hoje, 10m, null, null, "g", Hoje))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*operadora*");
        await FluentActions.Awaiting(() => servico.RegistrarDepositoAsync(Petro, Hoje, 0m, null, null, "g", Hoje))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*valor*");
        db.Lancamentos.Should().BeEmpty();
    }

    [Fact]
    public async Task O_inicio_da_conta_sem_cadastro_e_seis_meses_atras()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();

        (await new ParametrosService(new ClinicaRepositorio(db)).InicioDaProvisaoAsync(Hoje)).Should().Be(new DateOnly(2026, 6, 1));
    }
}
