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
/// Demonstrativos (Gerente v2, Convênios, #108 etapa B item 4), pelo ATENDIMENTO (decisão da direção,
/// 18/12/2026): previsto = atendimentos × tabela, sem depender de baixa de guia; recebido = o pagamento
/// do convênio registrado pelo mês. A mesma fonte vira o Recebido da Previsão e da Mesa.
/// </summary>
public class DemonstrativosDoMesTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 17);

    private static AtendimentoNoDemonstrativo Atendimento(int id, decimal? previsto, string convenio = "Unimed", decimal vinculado = 0m)
        => new(id, convenio, $"Paciente {id}", Hoje.AddDays(-id), [new ItemDoAtendimento("Acupuntura", 1)],
            previsto ?? 0m, previsto is null, vinculado);

    [Fact]
    public void O_atendimento_descreve_os_itens_e_diz_quando_falta_preco()
    {
        var a = new AtendimentoNoDemonstrativo(1, "Unimed", "P", Hoje,
            [new ItemDoAtendimento("Acupuntura", 1), new ItemDoAtendimento("Eletroacupuntura", 1)], 106.33m, false, 0m);
        a.Descricao.Should().Be("Acupuntura + Eletroacupuntura (2 itens)");
        a.NotaDePreco.Should().BeNull();
        (a with { Itens = [new ItemDoAtendimento("Acupuntura", 1)] }).Descricao.Should().Be("Acupuntura");
        (a with { Itens = [new ItemDoAtendimento("Eletroacupuntura", 2)] }).Descricao.Should().Be("Eletroacupuntura ×2 (2 itens)");
        (a with { SemPreco = true }).NotaDePreco.Should().Be("parte sem preço");
        (a with { SemPreco = true, Previsto = 0m }).NotaDePreco.Should().Be("sem preço");
    }

    private static PagamentoDoConvenio Pagamento(decimal valor, string convenio = "Unimed", string? referencia = "Dep. 55")
        => new(1, convenio, new DateOnly(2026, 12, 1), Hoje, valor, referencia, "gerente");

    [Fact]
    public void Convenio_que_pagou_dentro_da_tolerancia_esta_pago()
    {
        var l = DemonstrativosDoMes.Montar([Atendimento(1, 106.33m), Atendimento(2, 106.33m)], [Pagamento(212.62m)]).Single();
        l.Situacao.Should().Be(SituacaoDoDemonstrativo.Pago);
        l.Referencias.Should().Equal("Dep. 55");
    }

    [Fact]
    public void Abaixo_do_previsto_vem_primeiro_e_sem_pagamento_e_espera()
    {
        var linhas = DemonstrativosDoMes.Montar(
            [Atendimento(1, 100m, "Unimed"), Atendimento(2, 100m, "Unimed"), Atendimento(3, 300m, "Amil"), Atendimento(4, 50m, "Petrobras")],
            [Pagamento(150m, "Unimed"), Pagamento(50m, "Petrobras")]);
        linhas.Select(l => l.ConvenioCodigo).Should().Equal("Unimed", "Amil", "Petrobras");
        linhas[0].Situacao.Should().Be(SituacaoDoDemonstrativo.AbaixoDoPrevisto);
        linhas[0].Diferenca.Should().Be(-50m);
        linhas[1].Situacao.Should().Be(SituacaoDoDemonstrativo.Aguardando);
        linhas[1].Diferenca.Should().BeNull();

        var r = DemonstrativosDoMes.Resumir(linhas);
        r.Previsto.Should().Be(550m);
        r.Recebido.Should().Be(200m);
        r.AbaixoDoPrevisto.Should().Be(50m);
        r.FaltaReceber.Should().Be(300m, "só o convênio que não pagou nada no mês");
        r.Atendimentos.Should().Be(4);
    }

    [Fact]
    public void Sem_preco_e_contado_fora_do_previsto_e_pagamento_sem_atendimento_aparece()
    {
        var linhas = DemonstrativosDoMes.Montar([Atendimento(1, null), Atendimento(2, 100m)], [Pagamento(80m, "Amil")]);
        var unimed = linhas.Single(l => l.ConvenioCodigo == "Unimed");
        unimed.SemPreco.Should().Be(1);
        unimed.Previsto.Should().Be(100m);
        var amil = linhas.Single(l => l.ConvenioCodigo == "Amil");
        amil.Situacao.Should().Be(SituacaoDoDemonstrativo.AcimaDoPrevisto);
    }

    [Fact]
    public void Na_previsao_o_pagamento_quita_o_mais_antigo_e_o_previsto_nao_muda()
    {
        var nome = Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo("Unimed");
        IReadOnlyList<LinhaDaFaixa> faixas =
        [
            new(nome, FaixaDeVencimento.AVencer, 2, 200m, 0m, 0),
            new(nome, FaixaDeVencimento.De61Mais, 1, 100m, 0m, 0)
        ];
        var depois = DemonstrativosDoMes.AplicarNaPrevisao(faixas, [Pagamento(150m)]);
        depois.Sum(l => l.Previsto).Should().Be(300m);
        depois.Sum(l => l.Recebido).Should().Be(150m);
        depois.Single(l => l.Faixa == FaixaDeVencimento.De61Mais).Recebido.Should().Be(100m);
        depois.Single(l => l.Faixa == FaixaDeVencimento.AVencer).Recebido.Should().Be(50m);

        var aMais = DemonstrativosDoMes.AplicarNaPrevisao(faixas, [Pagamento(400m)]);
        aMais.Sum(l => l.Recebido).Should().Be(400m);
        aMais.Single(l => l.Faixa == FaixaDeVencimento.Quitada).Recebido.Should().Be(100m);
    }

    [Fact]
    public void D112_o_pagamento_do_sem_preco_fica_na_linha_do_convenio_e_nao_abate_o_que_falta_dos_outros()
    {
        // F1.7: a Unimed com 100 previstos e 10 pagos; a Amil só com um atendimento sem preço e 10 pagos.
        var unimed = Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo("Unimed");
        var amil = Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo("Amil");
        IReadOnlyList<LinhaDaFaixa> faixas =
        [
            new(unimed, FaixaDeVencimento.AVencer, 1, 100m, 0m, 0),
            new(amil, FaixaDeVencimento.SemPrazo, 1, 0m, 0m, 1)
        ];

        var linhas = DemonstrativosDoMes.AplicarNaPrevisao(faixas, [Pagamento(10m, "Unimed"), Pagamento(10m, "Amil")]);

        linhas.Should().NotContain(l => l.Faixa == FaixaDeVencimento.Quitada, "o pagamento do sem preço fica na linha do convênio");
        var daAmil = linhas.Single(l => l.Convenio == amil);
        daAmil.Recebido.Should().Be(10m);
        DemonstrativosDoMes.SoSemPreco(daAmil).Should().BeTrue("a tela diz \"sem preço\" no previsto e na diferença, não R$ 0,00");
        DemonstrativosDoMes.SoSemPreco(linhas.Single(l => l.Convenio == unimed)).Should().BeFalse();
        var (falta, alem) = DemonstrativosDoMes.FaltaNaPrevisao(linhas);
        falta.Should().Be(90m, "os 10 da Amil não abatem o que falta da Unimed");
        alem.Should().Be(10m);

        // No Demonstrativos, o convênio só com sem preço não está "Acima do previsto": não há previsto para comparar.
        var demonstrativo = DemonstrativosDoMes.Montar([Atendimento(1, 100m, "Unimed"), Atendimento(2, null, "Amil")],
            [Pagamento(10m, "Unimed"), Pagamento(10m, "Amil")]);
        demonstrativo.Single(l => l.ConvenioCodigo == "Amil").Situacao.Should().Be(SituacaoDoDemonstrativo.SemPrecoParaComparar);
        DemonstrativosDoMes.Rotulo(SituacaoDoDemonstrativo.SemPrecoParaComparar).Should().Be("Sem preço para comparar");
    }

    [Fact]
    public void D68_o_pago_alem_do_previsto_diz_o_que_e_e_o_filtro_de_faixa_nao_tira_dinheiro_do_recebido()
    {
        // F1.4: a Unimed com 40 previstos em 1–30 dias e 100 pagos (60 além do previsto); a Amil com um atendimento
        // sem preço e 10 pagos.
        var unimed = Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo("Unimed");
        var amil = Clinica.Domain.Regras.CatalogoConvenios.NomeOuCodigo("Amil");
        IReadOnlyList<LinhaDaFaixa> faixas =
        [
            new(unimed, FaixaDeVencimento.De1a30, 1, 40m, 0m, 0),
            new(amil, FaixaDeVencimento.SemPrazo, 1, 0m, 0m, 1)
        ];
        var linhas = DemonstrativosDoMes.AplicarNaPrevisao(faixas, [Pagamento(100m, "Unimed"), Pagamento(10m, "Amil")]);

        PrevisaoPorFaixa.Rotulo(FaixaDeVencimento.Quitada).Should().Be("Pago além do previsto");
        linhas.Single(l => l.Faixa == FaixaDeVencimento.Quitada).Recebido.Should().Be(60m);

        var todas = PrevisaoPorFaixa.Resumir(linhas, null);
        var semPrazo = PrevisaoPorFaixa.Resumir(linhas, FaixaDeVencimento.SemPrazo);
        todas.DoMes.Recebido.Should().Be(110m);
        semPrazo.DoMes.Recebido.Should().Be(110m, "o filtro de faixa não tira dinheiro recebido do cartão Recebido");
        semPrazo.DoMes.Should().Be(todas.DoMes);
        semPrazo.Tabela.Should().ContainSingle().Which.Convenio.Should().Be(amil);
        semPrazo.DaTabela.Recebido.Should().Be(10m, "a tabela, ela sim, mostra só a faixa marcada");
    }

    // ---- O serviço, contra o banco ----

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;

    public DemonstrativosDoMesTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        // O "Unimed" destes testes está no catálogo: o pagamento recusa o código que ele não conhece (D67).
        _db.Convenios.Add(new ConvenioCadastro { Codigo = "Unimed", Nome = "Unimed Costa do Sol", Familia = Convenio.UnimedPadrao, Ativo = true });
        _db.SaveChanges();
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    /// <summary>
    /// Homologação do PR 108 (D67): o formulário mandava o TEXTO "_convenioDoPagamento" como convênio, e o
    /// serviço gravava o pagamento nele. Código que o catálogo não conhece é recusado sem lançar nada; o
    /// conhecido entra com o código como está no catálogo.
    /// </summary>
    [Fact]
    public async Task Pagamento_em_codigo_fora_do_catalogo_e_recusado_e_nada_entra_no_caixa()
    {
        var precos = new PrecoConvenioService(_repo);
        var previsao = new PrevisaoDeRecebimentoService(_repo, precos, new ParametrosService(_repo));
        var servico = new DemonstrativosService(_repo, precos, previsao, new FinanceiroService(_repo));

        await FluentActions.Awaiting(() => servico.RegistrarPagamentoAsync("_convenioDoPagamento", Hoje, Hoje, 120m, null, "gerente", Hoje))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Escolha o convênio que pagou.");
        (await _db.Lancamentos.CountAsync()).Should().Be(0);

        var lancado = await servico.RegistrarPagamentoAsync(" unimed ", Hoje, Hoje, 120m, null, "gerente", Hoje);
        lancado.ConvenioCodigo.Should().Be("Unimed");
        (await previsao.PagamentosDoConvenioAsync(Hoje)).Should().ContainSingle().Which.ConvenioCodigo.Should().Be("Unimed");
    }

    [Fact]
    public async Task Sem_baixa_de_guia_o_atendimento_conta_e_o_pagamento_registrado_e_o_recebido_da_previsao()
    {
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        await _db.SaveChangesAsync();
        var atendimentos = new AtendimentoService(_repo);
        for (var i = 0; i < 3; i++)
        {
            var paciente = new Paciente { Nome = $"P {i} {Guid.NewGuid():N}", Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "Unimed" };
            await _repo.AdicionarPacienteAsync(paciente);
            await _repo.SalvarAsync();
            var r = await atendimentos.LancarAsync(paciente.Id, Hoje.AddDays(-3), ModalidadeAtendimento.AcupunturaSimples);
            foreach (var c in r.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
            await _repo.SalvarAsync();   // NENHUMA baixa: ninguém deu baixa em guia
        }

        var precos = new PrecoConvenioService(_repo);
        var parametros = new ParametrosService(_repo);
        var previsao = new PrevisaoDeRecebimentoService(_repo, precos, parametros);
        var servico = new DemonstrativosService(_repo, precos, previsao, new FinanceiroService(_repo));

        var antes = (await servico.MesAsync(Hoje)).Single();
        antes.Atendimentos.Should().HaveCount(3);
        antes.Atendimentos.Should().OnlyContain(a => a.Descricao == "Acupuntura");
        antes.Previsto.Should().Be(318.99m);
        antes.Situacao.Should().Be(SituacaoDoDemonstrativo.Aguardando);

        // Recusas: valor zerado, crédito no futuro, particular.
        await FluentActions.Awaiting(() => servico.RegistrarPagamentoAsync("Unimed", Hoje, Hoje, 0m, null, "gerente", Hoje))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => servico.RegistrarPagamentoAsync("Unimed", Hoje, Hoje.AddDays(1), 10m, null, "gerente", Hoje))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => servico.RegistrarPagamentoAsync(ConvenioCadastro.CodigoParticular, Hoje, Hoje, 10m, null, "gerente", Hoje))
            .Should().ThrowAsync<InvalidOperationException>();

        // A competência é o mês de atendimento: dezembro pago em janeiro continua sendo dezembro.
        var lancado = await servico.RegistrarPagamentoAsync("Unimed", Hoje, Hoje.AddDays(-1), 300m, " Dep. 77 ", "gerente", Hoje);
        lancado.Data.Should().Be(new DateOnly(2026, 12, 1));
        lancado.DocumentoReferencia.Should().Be("Dep. 77");

        var depois = (await servico.MesAsync(Hoje)).Single();
        depois.Recebido.Should().Be(300m);
        depois.Situacao.Should().Be(SituacaoDoDemonstrativo.AbaixoDoPrevisto);
        depois.Pagamentos.Single().Operador.Should().Be("gerente");
        (await servico.MesAsync(Hoje.AddMonths(-1))).Should().BeEmpty("o pagamento é do mês de atendimento, não de outro");

        // A Mesa e a Previsão leem o MESMO recebido, à parte da produção (que o pagamento não muda).
        var mesa = await previsao.MesAsync(Hoje, meta: null);
        mesa.RecebidoDoMes.Should().Be(300m);
        mesa.Total.Should().Be(318.99m, "o total é a produção pela tabela; o pago pelo mês não se soma a ela");
        mesa.Fecha.Should().BeTrue();
        var faixas = DemonstrativosDoMes.AplicarNaPrevisao(
            PrevisaoPorFaixa.Montar(await previsao.AtendimentosDoMesAsync(Hoje), Hoje), await previsao.PagamentosDoConvenioAsync(Hoje));
        faixas.Sum(l => l.Recebido).Should().Be(depois.Recebido);
    }

    /// <summary>
    /// Uma linha por ATENDIMENTO (decisão da direção, 18/12/2026), com os itens dentro: o total do mês —
    /// pela tabela e o recebido — é o MESMO da conta item a item de antes, e o pela tabela é o convênio
    /// da Produção pela tabela. O item sem preço fica fora da soma e marca o atendimento.
    /// </summary>
    [Fact]
    public async Task Uma_linha_por_atendimento_com_os_itens_e_o_total_nao_muda_e_bate_com_a_producao()
    {
        _db.PrecosConvenio.AddRange(
            new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m },
            new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Eletroacupuntura, Valor = 40m },
            new PrecoConvenio { ConvenioCodigo = "Amil", Tipo = TipoCodigo.Acupuntura, Valor = 80m });
        await _db.SaveChangesAsync();
        var lancar = new AtendimentoService(_repo);

        async Task<Atendimento> AtendeAsync(string codigo, Convenio familia, bool eletro)
        {
            var paciente = new Paciente { Nome = $"P {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
            await _repo.AdicionarPacienteAsync(paciente);
            await _repo.SalvarAsync();
            var r = await lancar.LancarAsync(paciente.Id, Hoje.AddDays(-3), ModalidadeAtendimento.AcupunturaSimples);
            foreach (var c in r.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
            if (eletro) r.Atendimento.Codigos.Add(new CodigoFaturamento { Tipo = TipoCodigo.Eletroacupuntura, Ordem = OrdemCodigo.Segundo, Status = StatusCodigo.Aberto, DataPrevistaFaturamento = Hoje });
            await _repo.SalvarAsync();
            return r.Atendimento;
        }

        await AtendeAsync("Unimed", Convenio.UnimedPadrao, eletro: false);
        var comEletro = await AtendeAsync("Unimed", Convenio.UnimedPadrao, eletro: true);
        await AtendeAsync("Amil", Convenio.Amil, eletro: true);            // a eletro da Amil sem preço: parte sem preço
        await AtendeAsync("Petrobras", Convenio.Petrobras, eletro: false); // nada com preço

        // Dinheiro que entrou ligado a um item do atendimento (o recebimento de antes).
        var eletroId = comEletro.Codigos.Single(c => c.Tipo == TipoCodigo.Eletroacupuntura).Id;
        _db.Lancamentos.Add(new LancamentoFinanceiro { Descricao = "Eletro", Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado,
            Valor = 40m, Data = Hoje, DataPagamento = Hoje, CodigoFaturamentoId = eletroId });
        await _db.SaveChangesAsync();

        var precos = new PrecoConvenioService(_repo);
        var previsao = new PrevisaoDeRecebimentoService(_repo, precos, new ParametrosService(_repo));
        var servico = new DemonstrativosService(_repo, precos, previsao, new FinanceiroService(_repo));
        await servico.RegistrarPagamentoAsync("Unimed", Hoje, Hoje, 200m, null, "gerente", Hoje);

        var atendimentos = await servico.AtendimentosDoMesAsync(Hoje);
        atendimentos.Should().HaveCount(4, "uma linha por atendimento, não por item");
        var linhaComEletro = atendimentos.Single(a => a.AtendimentoId == comEletro.Id);
        linhaComEletro.Descricao.Should().Be("Acupuntura + Eletroacupuntura (2 itens)");
        linhaComEletro.Previsto.Should().Be(146.33m);
        linhaComEletro.RecebidoVinculado.Should().Be(40m);
        var amil = atendimentos.Single(a => a.ConvenioCodigo == "Amil");
        (amil.Previsto, amil.NotaDePreco).Should().Be((80m, "parte sem preço"));
        var petrobras = atendimentos.Single(a => a.ConvenioCodigo == "Petrobras");
        (petrobras.Previsto, petrobras.NotaDePreco).Should().Be((0m, "sem preço"));

        // A conta item a item (como a aba contava antes): cada item com o seu preço, cada lançamento pelo seu item.
        var itens = (await _repo.AtendimentosNoPeriodoAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)))
            .SelectMany(a => a.Codigos.Where(c => c.Status != StatusCodigo.NaoAplicavel).Select(c => (a, c))).ToList();
        var porItem = 0m;
        foreach (var (a, c) in itens)
            porItem += (await precos.ResolverAsync(a.Paciente!.ConvenioCodigo, c.Tipo, a.Data, a.EspecialidadeConsulta))?.Valor ?? 0m;
        var recebidoPorItem = (await _repo.LancamentosDeCodigosAsync(itens.Select(x => x.c.Id).ToList()))
            .Where(l => l.Tipo == TipoLancamento.Entrada && l.Status == StatusLancamento.Realizado).Sum(l => l.Valor);

        var r = DemonstrativosDoMes.Resumir(await servico.MesAsync(Hoje));
        porItem.Should().Be(332.66m);
        r.Previsto.Should().Be(porItem, "agrupar por atendimento não muda o total pela tabela");
        r.Recebido.Should().Be(recebidoPorItem + 200m, "nem o recebido");
        r.Atendimentos.Should().Be(4);
        r.SemPreco.Should().Be(2);

        var producao = await new ProducaoPorAtendimentoService(_repo, precos).LerAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        r.Previsto.Should().Be(producao.Sum(a => a.ValorTabela), "é o convênio da Produção pela tabela");
    }
}
