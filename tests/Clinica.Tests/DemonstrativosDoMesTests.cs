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
        => new(id, convenio, $"Paciente {id}", Hoje.AddDays(-id), "Acupuntura", previsto, vinculado);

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
        _repo = new ClinicaRepositorio(_db);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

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
}
