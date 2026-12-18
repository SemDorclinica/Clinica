using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// Rentabilidade por convênio, pela ótica da Gestão (dez/2026): tudo pelo ATENDIMENTO realizado
/// e pelo preço da tabela; o dinheiro é só o que já entrou.
///
/// O que estes testes protegem:
/// 1. **Produção pela tabela** — a sessão realizada vale o preço do convênio, e a sem preço
///    fica marcada em vez de receber um valor inventado.
/// 2. **Recebido só REALIZADO.** Promessa de pagamento não é dinheiro: o previsto não entra.
/// 3. **Pagamento em lote sem guia** entra pela competência, e nenhum atendimento o perde.
/// 4. **Líquido por atendimento** — o número comparável entre operadoras.
/// </summary>
public class RentabilidadeConvenioTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly ClinicaRepositorio _repo;
    private readonly PrecoConvenioService _precos;
    private readonly RentabilidadeConvenioService _rentabilidade;
    private readonly FinanceiroService _financeiro;
    private readonly AtendimentoService _atendimentos;

    private static readonly DateOnly Dia = new(2025, 9, 10);
    private static readonly DateOnly Inicio = new(2025, 9, 1);
    private static readonly DateOnly Fim = new(2025, 9, 30);

    public RentabilidadeConvenioTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var options = new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options;
        _db = new ClinicaDbContext(options);
        _db.Database.EnsureCreated();
        _repo = new ClinicaRepositorio(_db);
        _precos = new PrecoConvenioService(_repo);
        _rentabilidade = new RentabilidadeConvenioService(_repo,
            new ProducaoPorAtendimentoService(_repo, _precos));
        _financeiro = new FinanceiroService(_repo);
        _atendimentos = new AtendimentoService(_repo);
    }

    /// <summary>Preço da tabela do convênio para o tipo de guia da sessão.</summary>
    private Task CriarPrecoAsync(string convenio, TipoCodigo tipo, decimal valor)
        => _precos.SalvarAsync(new PrecoConvenio
        {
            ConvenioCodigo = convenio,
            Tipo = tipo,
            Valor = valor,
            VigenteDe = new DateOnly(2025, 1, 1)
        }, operador: "ana");

    /// <summary>
    /// Uma sessão de convênio lançada no dia. Com <paramref name="realizada"/>, a presença foi
    /// confirmada — é ela que coloca a sessão na produção. Só a primeira guia conta: o teste
    /// mede a rentabilidade, não a regra do segundo código.
    /// </summary>
    private async Task<Atendimento> SessaoAsync(
        Convenio familia, string codigo, DateOnly? dia = null, bool realizada = true)
    {
        var d = dia ?? Dia;
        var paciente = new Paciente
        {
            Nome = $"Paciente {codigo} {Guid.NewGuid():N}",
            Convenio = familia,
            ConvenioCodigo = codigo
        };
        await _repo.AdicionarPacienteAsync(paciente);
        await _repo.SalvarAsync();

        var resultado = await _atendimentos.LancarAsync(
            paciente.Id, d, ModalidadeAtendimento.AcupunturaSimples);
        var at = resultado.Atendimento;
        // O lançamento já carimba a presença; a marcada para depois precisa voltar a nula.
        at.RealizadoEm = realizada ? d.ToDateTime(TimeOnly.MinValue) : null;
        foreach (var c in at.Codigos.Skip(1)) c.Status = StatusCodigo.NaoAplicavel;
        await _repo.SalvarAsync();
        return at;
    }

    /// <summary>
    /// Recebe o dinheiro da guia de uma sessão: a guia é baixada e vira receita, que nasce
    /// PREVISTA e só fica realizada quando o dinheiro cai.
    /// </summary>
    private async Task<LancamentoFinanceiro> ReceberAsync(
        Atendimento at, decimal valor, decimal retido = 0m, DateOnly? pagamento = null)
    {
        var codigo = at.Codigos.First(c => c.Status != StatusCodigo.NaoAplicavel);
        codigo.Status = StatusCodigo.Baixado;
        codigo.DataBaixa = at.Data;
        await _repo.SalvarAsync();

        var guia = (await _financeiro.GuiasSemLancamentoAsync(at.Data, at.Data))
            .First(g => g.CodigoId == codigo.Id);
        var lancamento = await _financeiro.LancarReceitaDaGuiaAsync(
            guia, valor,
            deducoes: retido > 0m
                ? new DeducoesRecebimento(null, null, null, retido, null, null)
                : null);

        if (pagamento is { } dia) await _financeiro.RealizarAsync(lancamento.Id, dia);
        return lancamento;
    }

    // ---------------- Produção pela tabela ----------------

    [Fact]
    public async Task Producao_e_a_sessao_realizada_vezes_o_preco_da_tabela()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Codigo.Should().Be("Unimed");
        linha.Atendimentos.Should().Be(2);
        linha.Producao.Should().Be(290m);
        linha.SemPreco.Should().Be(0);
    }

    [Fact]
    public async Task Sessao_nao_realizada_nao_entra_na_producao()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed", realizada: false);

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Atendimentos.Should().Be(1, "a marcada para depois não aconteceu");
        linha.Producao.Should().Be(145m);
    }

    [Fact]
    public async Task Sessao_sem_preço_na_tabela_fica_marcada_e_sem_valor_inventado()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.Amil, "Amil");   // sem tabela para a Amil

        var linhas = await _rentabilidade.PorConvenioAsync(Inicio, Fim);

        var amil = linhas.Single(l => l.Codigo == "Amil");
        amil.Atendimentos.Should().Be(1, "a sessão aconteceu e conta na produção");
        amil.Producao.Should().Be(0m, "sem preço não se inventa valor");
        amil.SemPreco.Should().Be(1);
        linhas.Single(l => l.Codigo == "Unimed").SemPreco.Should().Be(0);
    }

    [Fact]
    public async Task Sessao_particular_nao_e_de_convenio()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var at = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        at.Particular = true;
        foreach (var c in at.Codigos) c.Status = StatusCodigo.NaoAplicavel;
        await _repo.SalvarAsync();

        (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().BeEmpty();
    }

    // ---------------- Recebido: só o realizado ----------------

    [Fact]
    public async Task Recebido_so_conta_o_realizado_nao_a_promessa()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var at = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await ReceberAsync(at, 100m);   // previsto: a operadora ainda não pagou

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Bruto.Should().Be(0m, "promessa de pagamento não é dinheiro");
        linha.SemRecebimento.Should().Be(1, "o atendimento ainda não tem recebimento realizado");
    }

    [Fact]
    public async Task Recebido_realizado_entra_com_o_retido_e_o_liquido()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var at1 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var at2 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await ReceberAsync(at1, 100m, retido: 6.15m, pagamento: Dia.AddDays(20));
        await ReceberAsync(at2, 200m, retido: 12.30m, pagamento: Dia.AddDays(25));

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Bruto.Should().Be(300m);
        linha.Retido.Should().Be(18.45m);
        linha.Liquido.Should().Be(281.55m);
        linha.SemRecebimento.Should().Be(0);
    }

    [Fact]
    public async Task Pagamento_em_lote_sem_guia_entra_pela_competencia()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await _repo.AdicionarLancamentoAsync(new LancamentoFinanceiro
        {
            Data = new DateOnly(2025, 9, 30),
            Tipo = TipoLancamento.Entrada,
            Status = StatusLancamento.Realizado,
            Descricao = "Repasse Unimed de setembro",
            Valor = 500m,
            ValorImposto = 30.75m,
            DataPagamento = new DateOnly(2025, 10, 5),
            Convenio = Convenio.UnimedPadrao,
            ConvenioCodigo = "Unimed"
        });
        await _repo.SalvarAsync();

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Bruto.Should().Be(500m);
        linha.Retido.Should().Be(30.75m);
        linha.Atendimentos.Should().Be(1);
    }

    [Fact]
    public async Task Convenio_so_com_pagamento_em_lote_aparece_sem_atendimento()
    {
        await _repo.AdicionarLancamentoAsync(new LancamentoFinanceiro
        {
            Data = Dia,
            Tipo = TipoLancamento.Entrada,
            Status = StatusLancamento.Realizado,
            Descricao = "Amil — lote",
            Valor = 300m,
            Convenio = Convenio.Amil,
            ConvenioCodigo = "Amil",
            DataPagamento = Dia
        });
        await _repo.SalvarAsync();

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Atendimentos.Should().Be(0);
        linha.Bruto.Should().Be(300m);
        linha.LiquidoPorAtendimento.Should().BeNull("média sobre zero atendimento é invenção");
    }

    // ---------------- Líquido por atendimento ----------------

    [Fact]
    public async Task LiquidoPorAtendimento_e_o_que_torna_os_convenios_comparaveis()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await CriarPrecoAsync("Amil", TipoCodigo.Acupuntura, 145m);
        // Unimed: 2 sessões, 300 líquido → 150 por sessão. Amil: 1 sessão, 140 → 140.
        var u1 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var u2 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var a1 = await SessaoAsync(Convenio.Amil, "Amil");
        await ReceberAsync(u1, 160m, pagamento: Dia);
        await ReceberAsync(u2, 140m, pagamento: Dia);
        await ReceberAsync(a1, 140m, pagamento: Dia);

        var linhas = await _rentabilidade.PorConvenioAsync(Inicio, Fim);

        linhas.Single(l => l.Codigo == "Unimed").LiquidoPorAtendimento.Should().Be(150m);
        linhas.Single(l => l.Codigo == "Amil").LiquidoPorAtendimento.Should().Be(140m);
        linhas.Select(l => l.Codigo).Should().ContainInOrder("Unimed", "Amil");   // ordenado pelo líquido total
    }

    [Fact]
    public async Task Resumo_aponta_mais_e_menos_rentavel_pelo_liquido_por_atendimento()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await CriarPrecoAsync("Amil", TipoCodigo.Acupuntura, 145m);
        var u1 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var u2 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var u3 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var a1 = await SessaoAsync(Convenio.Amil, "Amil");
        await ReceberAsync(u1, 100m, pagamento: Dia);
        await ReceberAsync(u2, 100m, pagamento: Dia);
        await ReceberAsync(u3, 100m, pagamento: Dia);   // 300 em três sessões: 100 por sessão
        await ReceberAsync(a1, 120m, pagamento: Dia);   // 120 em uma: o melhor por atendimento

        var resumo = await _rentabilidade.ResumoAsync(Inicio, Fim);

        resumo.MaisRentavel!.Codigo.Should().Be("Amil");
        resumo.MenosRentavel!.Codigo.Should().Be("Unimed");
        resumo.Atendimentos.Should().Be(4);
    }

    // ---------------- Glosa e sem recebimento ----------------

    [Fact]
    public async Task Glosa_e_contada_por_atendimento_realizado()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var at1 = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        at1.Codigos.First().Glosa = StatusGlosa.Glosada;
        await _repo.SalvarAsync();

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.ComGlosa.Should().Be(1);
    }

    [Fact]
    public async Task SemRecebimento_conta_o_atendimento_sem_dinheiro_vinculado()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var pago = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await ReceberAsync(pago, 145m, pagamento: Dia);

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.SemRecebimento.Should().Be(1);
    }

    // ---------------- Período e cancelamento ----------------

    [Fact]
    public async Task Periodo_e_o_do_atendimento_e_nao_o_do_recebimento()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var sessao = await SessaoAsync(Convenio.UnimedPadrao, "Unimed", dia: new DateOnly(2025, 8, 20));
        await ReceberAsync(sessao, 145m, pagamento: new DateOnly(2025, 9, 15));

        (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().BeEmpty(
            "a sessão é de agosto; o dinheiro de setembro não a traz para o balanço de setembro");
    }

    [Fact]
    public async Task Lancamento_cancelado_nao_conta()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var sessao = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var lancamento = await ReceberAsync(sessao, 145m, pagamento: Dia);
        lancamento.Status = StatusLancamento.Cancelado;
        await _repo.SalvarAsync();

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Bruto.Should().Be(0m);
    }

    [Fact]
    public async Task Periodo_vazio_nao_quebra()
    {
        var resumo = await _rentabilidade.ResumoAsync(Inicio, Fim);

        resumo.Atendimentos.Should().Be(0);
        resumo.MaisRentavel.Should().BeNull();
        resumo.TaxaGlosa.Should().BeNull();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
