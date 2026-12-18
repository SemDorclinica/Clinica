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
/// Demonstrativos (Gerente v2, Convênios, #108 etapa B item 4): o pago por lote contra o previsto. As
/// regras: diferença só das guias PAGAS (a que não entrou é espera), tolerância de centavos, guia sem
/// preço contada e fora do previsto, e o recebido é o MESMO da Previsão de recebimento.
/// </summary>
public class DemonstrativosDoMesTests : IDisposable
{
    private static readonly DateOnly Hoje = new(2026, 12, 17);

    private static GuiaNoDemonstrativo Guia(int id, decimal? previsto, decimal recebido, int? lote = 1, bool enviado = true,
        string convenio = "Unimed", bool glosada = false)
        => new(id, convenio, $"Paciente {id}", $"G{id}", Hoje.AddDays(-id), "Acupuntura",
            lote, lote, enviado ? Hoje.AddDays(-1) : null, enviado, previsto, recebido, recebido > 0 ? ["GRD 55"] : [], glosada);

    [Fact]
    public void Lote_pago_inteiro_dentro_da_tolerancia_e_pago()
    {
        var linha = DemonstrativosDoMes.Montar([Guia(1, 106.33m, 106.30m), Guia(2, 106.33m, 106.33m)]).Single();
        linha.Situacao.Should().Be(SituacaoDoDemonstrativo.Pago);
        linha.Referencias.Should().Equal("GRD 55");
    }

    [Fact]
    public void Pago_a_menor_vem_primeiro_e_a_diferenca_e_so_das_pagas()
    {
        var linhas = DemonstrativosDoMes.Montar([
            Guia(1, 100m, 100m, lote: 1), Guia(2, 100m, 100m, lote: 1),
            Guia(3, 100m, 80m, lote: 2), Guia(4, 100m, 100m, lote: 2)]);
        linhas[0].LoteNumero.Should().Be(2);
        linhas[0].Situacao.Should().Be(SituacaoDoDemonstrativo.PagoAMenor);
        linhas[0].Diferenca.Should().Be(-20m);

        var emParte = DemonstrativosDoMes.Montar([Guia(1, 100m, 100m), Guia(2, 100m, 0m)]).Single();
        emParte.Situacao.Should().Be(SituacaoDoDemonstrativo.PagoEmParte);
        emParte.Diferenca.Should().Be(0m, "a guia que não entrou é espera, não diferença");
    }

    [Fact]
    public void O_resumo_nao_compensa_pago_a_menor_com_pago_a_mais_e_glosada_nao_falta()
    {
        var linhas = DemonstrativosDoMes.Montar([
            Guia(1, 100m, 80m, lote: 1), Guia(2, 100m, 130m, lote: 2),
            Guia(3, 100m, 0m, lote: 3), Guia(4, 100m, 0m, lote: 3, glosada: true), Guia(5, null, 0m, lote: 3)]);
        var r = DemonstrativosDoMes.Resumir(linhas);
        r.PagoAMenor.Should().Be(20m);
        r.FaltaReceber.Should().Be(100m);
        r.Recebido.Should().Be(210m);
        r.Previsto.Should().Be(400m);
        r.SemPreco.Should().Be(1);
        r.Guias.Should().Be(5);
    }

    [Fact]
    public void Sem_pagamento_a_situacao_diz_onde_a_guia_esta()
    {
        DemonstrativosDoMes.Montar([Guia(1, 100m, 0m, lote: null)]).Single().Situacao.Should().Be(SituacaoDoDemonstrativo.ForaDeLote);
        DemonstrativosDoMes.Montar([Guia(1, 100m, 0m, enviado: false)]).Single().Situacao.Should().Be(SituacaoDoDemonstrativo.LoteNaoEnviado);
        DemonstrativosDoMes.Montar([Guia(1, 100m, 0m)]).Single().Situacao.Should().Be(SituacaoDoDemonstrativo.Aguardando);
        DemonstrativosDoMes.Montar([Guia(1, 100m, 0m)]).Single().Diferenca.Should().BeNull();
    }

    [Fact]
    public void Guia_glosada_nao_deixa_o_lote_em_parte_e_sem_preco_fica_fora_do_previsto()
    {
        var linha = DemonstrativosDoMes.Montar([Guia(1, 100m, 100m), Guia(2, 100m, 0m, glosada: true), Guia(3, null, 0m, glosada: true)]).Single();
        linha.Situacao.Should().Be(SituacaoDoDemonstrativo.Pago);
        linha.SemPreco.Should().Be(1);
        linha.Previsto.Should().Be(200m);
        linha.Glosadas.Should().Be(2);
    }

    // ---- O serviço, contra o banco: o recebido é o da Previsão ----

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
    public async Task O_recebido_do_demonstrativo_e_o_recebido_da_previsao()
    {
        _db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Unimed", Tipo = TipoCodigo.Acupuntura, Valor = 106.33m });
        await _db.SaveChangesAsync();
        var atendimentos = new AtendimentoService(_repo);
        var financeiro = new FinanceiroService(_repo);

        async Task<Atendimento> AtendeAsync(string codigo, Convenio familia, bool baixar)
        {
            var paciente = new Paciente { Nome = $"P {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
            await _repo.AdicionarPacienteAsync(paciente);
            await _repo.SalvarAsync();
            var r = await atendimentos.LancarAsync(paciente.Id, Hoje.AddDays(-3), ModalidadeAtendimento.AcupunturaSimples);
            foreach (var c in r.Atendimento.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
            if (baixar)
            {
                r.Atendimento.Codigos[0].Status = StatusCodigo.Baixado;
                r.Atendimento.Codigos[0].DataBaixa = Hoje.AddDays(-2);
            }
            await _repo.SalvarAsync();
            return r.Atendimento;
        }

        var paga = await AtendeAsync("Unimed", Convenio.UnimedPadrao, baixar: true);
        await AtendeAsync("Unimed", Convenio.UnimedPadrao, baixar: true);    // baixada, esperando
        await AtendeAsync("Unimed", Convenio.UnimedPadrao, baixar: false);   // sem número: não está em demonstrativo

        var guia = (await financeiro.GuiasSemLancamentoAsync(Hoje.AddDays(-3), Hoje)).First(g => g.CodigoId == paga.Codigos[0].Id);
        var lancamento = await financeiro.LancarReceitaDaGuiaAsync(guia, 100m);
        await financeiro.RealizarAsync(lancamento.Id, Hoje.AddDays(-1));

        var precos = new PrecoConvenioService(_repo);
        var demonstrativo = await new DemonstrativosService(_repo, precos).GuiasDoMesAsync(Hoje);
        var previsao = await new PrevisaoDeRecebimentoService(_repo, precos, new ParametrosService(_repo)).GuiasDoMesAsync(Hoje);

        demonstrativo.Should().HaveCount(2);
        demonstrativo.Sum(g => g.Recebido).Should().Be(previsao.Sum(g => g.Guia.Recebido)).And.Be(100m);
        var linha = DemonstrativosDoMes.Montar(demonstrativo).Single();
        linha.Situacao.Should().Be(SituacaoDoDemonstrativo.PagoEmParte);
        linha.Diferenca.Should().Be(100m - 106.33m);
    }
}
