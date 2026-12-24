using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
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
        IEnumerable<GlosaDoConvenioNoMes>? glosas = null, DateOnly? mes = null, DateOnly? hoje = null)
        => ConveniosAReceberNaTela.Montar(mes ?? Nov, hoje ?? Hoje, atendimentos, pagos ?? [], Prazos, glosas ?? []);

    private static GlosaDoConvenioNoMes Glosa(decimal valor, DateOnly? mes = null)
        => new() { Id = 1, ConvenioCodigo = "Amil", Mes = mes ?? Nov, Valor = valor, Motivo = "sem autorização", CriadaPor = "Teste" };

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
            glosa > 0m ? [Glosa(glosa)] : null).DoMes.Single();

        linha.Situacao.Should().Be(situacao);
        linha.Aberto.Should().Be((decimal)aberto);
        (linha.Recebido + linha.Baixado + linha.Aberto).Should().BeGreaterThanOrEqualTo(linha.Produzido - ConveniosAReceberNaTela.Tolerancia);
    }

    /// <summary>Sem prazo e com o mês correndo, o pagamento parcial não é "pagou menos"; com o mês acabado ou com prazo, é.</summary>
    [Theory]
    [InlineData("Unimed", 11, 30, SituacaoDoAReceber.SemPrazo)]
    [InlineData("Unimed", 12, 1, SituacaoDoAReceber.PagouMenos)]
    [InlineData("Amil", 11, 30, SituacaoDoAReceber.PagouMenos)]
    [InlineData("SulAmerica", 11, 30, SituacaoDoAReceber.PagouMenos)] // contado do envio da cobrança também é prazo
    public void Sem_prazo_e_com_o_mes_aberto_o_convenio_nao_pagou_menos(string convenio, int mes, int dia, SituacaoDoAReceber situacao)
    {
        var linha = Painel([Atendido(1, convenio, new(2026, 11, 10), 100m)], [Pago(convenio, Nov, 80m)], hoje: new(2026, mes, dia)).DoMes.Single();

        (linha.Situacao, linha.Aberto).Should().Be((situacao, 20m));
        var pede = situacao == SituacaoDoAReceber.PagouMenos;
        (linha.PedeAcao, linha.PodeDecidir).Should().Be((pede, pede));
        if (!pede)
            (ConveniosAReceberNaTela.Rotulo(situacao), ConveniosAReceberNaTela.Tom(situacao)).Should().Be(("Sem prazo cadastrado", "neutro"));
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

    /// <summary>D292: "3 atendimentos pela tabela · 1 sem preço, fora da soma" se contradizia. O cartão e a linha aberta seguem a mesma regra.</summary>
    [Fact]
    public void Pela_tabela_so_quando_todos_os_atendimentos_tem_preco()
    {
        AtendimentoNoDemonstrativo[] comPreco = [Atendido(1, "Amil", new(2026, 11, 3), 120m), Atendido(2, "Amil", new(2026, 11, 4), 80m)];

        var todos = Painel(comPreco);
        todos.Cartoes.NotaDoProduzido.Should().Be("2 atendimentos pela tabela");
        SemEspacoQueNaoQuebra(ConveniosAReceberNaTela.Conta(todos.DoMes.Single()))
            .Should().Be("2 atendimentos de novembro pela tabela: R$ 200,00 · nada recebido ainda · média de R$ 100,00 por atendimento");

        var falta = Painel([.. comPreco, Atendido(3, "Amil", new(2026, 11, 5), 0m, semPreco: true)]);
        falta.Cartoes.NotaDoProduzido.Should().Be("3 atendimentos · 1 sem preço, fora da soma");
        SemEspacoQueNaoQuebra(ConveniosAReceberNaTela.Conta(falta.DoMes.Single()))
            .Should().Be("3 atendimentos de novembro: R$ 200,00 · nada recebido ainda · média de R$ 100,00 por atendimento · 1 sem preço, fora da soma");
    }

    /// <summary>D294: o atendimento com parte do valor na soma não está "fora da soma"; fora dela ficou só a parte sem preço.</summary>
    [Fact]
    public void Com_parte_do_valor_na_soma_a_frase_diz_que_so_a_parte_ficou_fora()
    {
        AtendimentoNoDemonstrativo parte = Atendido(1, "Amil", new(2026, 11, 3), 120m, semPreco: true), inteiro = Atendido(2, "Amil", new(2026, 11, 4), 0m, semPreco: true),
            outroConvenio = Atendido(3, "Petrobras", new(2026, 11, 5), 0m, semPreco: true);

        var soParte = Painel([parte]);
        soParte.Cartoes.NotaDoProduzido.Should().Be("1 atendimento · 1 com parte sem preço, fora da soma");
        SemEspacoQueNaoQuebra(ConveniosAReceberNaTela.Conta(soParte.DoMes.Single()))
            .Should().Be("1 atendimento de novembro: R$ 120,00 · nada recebido ainda · 1 com parte sem preço, fora da soma");

        // Misturado, basta um com parte na soma. A linha do convênio em que todos estão inteiros sem preço não muda.
        var misturado = Painel([parte, inteiro, outroConvenio]);
        misturado.Cartoes.NotaDoProduzido.Should().Be("3 atendimentos · 3 com parte sem preço, fora da soma");
        ConveniosAReceberNaTela.Conta(misturado.DoMes.Single(l => l.ConvenioCodigo == "Amil")).Should().EndWith("2 com parte sem preço, fora da soma");
        ConveniosAReceberNaTela.Conta(misturado.DoMes.Single(l => l.ConvenioCodigo == "Petrobras")).Should().EndWith(" · 1 sem preço, fora da soma");
        misturado.Cartoes.Produzido.Should().Be(120m, "a frase não mexe na conta");

        static string? EmContas(params AtendimentoNoDemonstrativo[] atendimentos) => DinheiroDaClinica.NotaDoSemPreco(new("Amil", Nov, atendimentos, [], [], []));
        EmContas(parte).Should().Be("1 atendimento tem parte sem preço, que não entrou na soma");
        EmContas(parte, inteiro).Should().Be("2 atendimentos têm parte sem preço, que não entrou na soma");
        EmContas(inteiro).Should().Be("1 atendimento está sem preço na tabela e não entrou na soma");
        EmContas(inteiro, outroConvenio).Should().Be("2 atendimentos estão sem preço na tabela e não entraram na soma");
        EmContas(Atendido(4, "Amil", new(2026, 11, 6), 80m)).Should().BeNull();
    }

    private static string SemEspacoQueNaoQuebra(string texto) => texto.Replace('\u00a0', ' ');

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

    /// <summary>D295: "Unimed sem data, Unimed sem data e mais 1" era o mesmo convênio em três meses. Com prazo, cada mês é um vencimento.</summary>
    [Fact]
    public void O_convenio_sem_data_aparece_uma_vez_na_nota_do_prazo()
    {
        AtendimentoNoDemonstrativo[] semData = [Atendido(1, "Unimed", new(2026, 9, 5), 100m), Atendido(2, "Unimed", new(2026, 10, 5), 100m), Atendido(3, "Unimed", new(2026, 11, 5), 100m)];
        var nome = Painel(semData).DoMes.Single().Convenio;
        var petrobras = CatalogoConvenios.NomeOuCodigo("Petrobras");

        var so = Painel(semData).Cartoes;
        (so.NotaDoPrazo, so.NoPrazo).Should().Be(($"{nome} sem data", 300m));

        // "e mais N" conta o que sobra depois de juntar: dois vencimentos da Petrobras, a Unimed e a SulAmérica.
        var todos = Painel([.. semData, Atendido(4, "Petrobras", new(2026, 10, 5), 50m), Atendido(5, "Petrobras", new(2026, 11, 5), 50m),
            Atendido(6, "SulAmerica", new(2026, 10, 5), 10m), Atendido(7, "SulAmerica", new(2026, 11, 5), 10m)]).Cartoes;
        (todos.NotaDoPrazo, todos.NoPrazo).Should().Be(($"{petrobras} vence 30/12, {petrobras} vence 29/01 e mais 2", 420m));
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

        await FluentActions.Awaiting(() => servico.MarcarGlosaAsync("Amil", Nov, "  ", Hoje, "Teste"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*motivo*");
        var glosa = await servico.MarcarGlosaAsync("Amil", Nov, "sem autorização", Hoje, "Teste");
        var depois = (await servico.PainelAsync(Nov, Hoje)).DoMes.Single();
        (depois.Situacao, depois.Aberto, depois.Baixado, depois.Recebido).Should().Be((SituacaoDoAReceber.Encerrado, 0m, 20m, 130m));
        (await _db.Lancamentos.AsNoTracking().CountAsync()).Should().Be(lancamentos, "a glosa não é dinheiro: não lança nada");
        (await _db.Auditoria.AsNoTracking().Where(e => e.Acao == "GlosaDoConvenioMarcada").Select(e => e.Detalhe).SingleAsync())
            .Should().Contain("sem autorização");
        (await _db.Auditoria.AsNoTracking().AnyAsync(e => e.Acao == AuditoriaDeConfiguracao.Acao)).Should().BeFalse("a glosa não mora em configuração");

        await servico.DesfazerGlosaAsync(glosa.Id, "Teste");
        (await servico.PainelAsync(Nov, Hoje)).DoMes.Single().Aberto.Should().Be(20m);
        await servico.DesfazerGlosaAsync(glosa.Id, "Teste");
        (await _db.Auditoria.AsNoTracking().CountAsync(e => e.Acao == "GlosaDoConvenioDesfeita")).Should().Be(1, "o segundo clique não desfaz de novo");
    }

    [Fact]
    public async Task No_prazo_e_sem_pagamento_nao_ha_diferenca_a_decidir()
    {
        var servico = await ComUmaConsultaAsync(150m);
        await new ParametrosService(new ClinicaRepositorio(_db)).DefinirPrazoDePagamentoAsync("Amil", 30, "Atendimento");

        await FluentActions.Awaiting(() => servico.MarcarGlosaAsync("Amil", Nov, "engano", Hoje, "Teste"))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*no prazo*");
        await servico.MarcarGlosaAsync("Amil", Nov, "convênio encerrou o contrato", new DateOnly(2027, 1, 5), "Teste");
        (await servico.PainelAsync(Nov, new DateOnly(2027, 1, 5))).DoMes.Single().Situacao.Should().Be(SituacaoDoAReceber.Encerrado);
    }

    [Fact]
    public async Task A_glosa_marcada_em_Contas_aparece_aqui_e_a_daqui_aparece_em_Contas()
    {
        var servico = await ComUmaConsultaAsync(150m);
        await Demonstrativos().RegistrarPagamentoAsync("Amil", Nov, new(2026, 12, 18), 100m, "2026/11", "Teste", Hoje);

        // Em Contas, só uma parte: o resto continua em aberto nas duas telas.
        await Fechamento().MarcarGlosaAsync("Amil", Nov, 30m, "sem autorização", "Teste", Hoje);
        var linha = (await servico.PainelAsync(Nov, Hoje)).DoMes.Single();
        (linha.Situacao, linha.Baixado, linha.Aberto).Should().Be((SituacaoDoAReceber.PagouMenos, 30m, 20m));
        (await Resumo().EmAbertoAsync(Hoje)).Contas.Single(c => c.Convenio is not null).Falta.Should().Be(20m);

        // Aqui, o resto: some de Contas, e as duas glosas ficam na linha, cada uma com o seu motivo.
        await servico.MarcarGlosaAsync("Amil", Nov, "recurso negado", Hoje, "Teste");
        (await Resumo().EmAbertoAsync(Hoje)).Contas.Should().NotContain(c => c.Convenio != null);
        linha = (await servico.PainelAsync(Nov, Hoje)).DoMes.Single();
        linha.Glosas.Select(g => (g.Valor, g.Motivo)).Should().Equal((30m, "sem autorização"), (20m, "recurso negado"));

        // Desfazer uma não mexe na outra.
        await servico.DesfazerGlosaAsync(linha.Glosas[0].Id, "Teste");
        (await Resumo().EmAbertoAsync(Hoje)).Contas.Single(c => c.Convenio is not null).Falta.Should().Be(30m);
    }

    [Fact]
    public async Task O_mes_antigo_que_a_tela_mostra_tambem_aceita_a_glosa()
    {
        // Contas lista seis meses de convênio e esta tela, doze: a glosa vale para os dois.
        var servico = await ComUmaConsultaAsync(150m);
        var depois = new DateOnly(2027, 8, 10);
        await new ParametrosService(new ClinicaRepositorio(_db)).DefinirPrazoDePagamentoAsync("Amil", 30, "Atendimento");
        (await servico.PainelAsync(new(2027, 8, 1), depois)).Anteriores.Should().ContainSingle(l => l.Mes == Nov);

        await servico.MarcarGlosaAsync("Amil", Nov, "contrato encerrado", depois, "Teste");
        (await servico.PainelAsync(new(2027, 8, 1), depois)).Anteriores.Should().BeEmpty();
    }

    [Fact]
    public void A_glosa_so_vale_para_o_mes_e_o_convenio_dela()
    {
        var painel = Painel([Atendido(1, "Amil", new(2026, 11, 3), 100m), Atendido(2, "Petrobras", new(2026, 11, 3), 100m)],
            [Pago("Amil", Nov, 80m), Pago("Petrobras", Nov, 80m)], [Glosa(20m, new(2026, 10, 1)), Glosa(20m)]);
        painel.DoMes.Single(l => l.ConvenioCodigo == "Amil").Situacao.Should().Be(SituacaoDoAReceber.Encerrado);
        painel.DoMes.Single(l => l.ConvenioCodigo == "Petrobras").Aberto.Should().Be(20m);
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
