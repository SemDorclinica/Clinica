using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Clinica.Tests;

/// <summary>
/// Rentabilidade por convênio, pela ótica da Gestão (dez/2026 — "nada, nada se baseia por guia"):
/// o valor é o ATENDIMENTO realizado × preço da tabela, o mesmo número da Produção pela tabela.
///
/// O que estes testes protegem:
/// 1. **Produção pela tabela** — a sessão realizada vale o preço do convênio, e a sem preço
///    fica marcada em vez de receber um valor inventado.
/// 2. **A guia não muda nada**: baixa e dinheiro ligado ao código não entram.
/// 3. **O pago pelo convênio** é o registrado pela competência (Demonstrativos), à parte.
/// 4. **Valor por atendimento** — o número comparável entre operadoras.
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

    // ---------------- A guia não muda nada ----------------

    [Fact]
    public async Task Baixar_a_guia_e_lancar_dinheiro_nela_nao_mudam_a_rentabilidade()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        var at = await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        var antes = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Single();

        await ReceberAsync(at, 100m, retido: 6.15m, pagamento: Dia.AddDays(20));
        var depois = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Single();

        depois.Should().BeEquivalentTo(antes);
        depois.Producao.Should().Be(290m);
        depois.Recebido.Should().Be(0m, "dinheiro ligado à guia não é o pagamento do convênio pelo mês");

        // E o número é o convênio da aba Produção pela tabela.
        var producao = await new ProducaoPorAtendimentoService(_repo, _precos).LerAsync(Inicio, Fim);
        depois.Producao.Should().Be(producao.Sum(a => a.ValorTabela));
    }

    [Fact]
    public async Task Pagamento_do_mes_entra_a_parte_com_o_retido_e_nao_se_soma_a_producao()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await _repo.AdicionarLancamentoAsync(new LancamentoFinanceiro
        {
            Data = new DateOnly(2025, 9, 1),
            Tipo = TipoLancamento.Entrada,
            Status = StatusLancamento.Realizado,
            Descricao = "Unimed — pagamento de setembro",
            Valor = 500m,
            ValorImposto = 30.75m,
            DataPagamento = new DateOnly(2025, 10, 5),
            Convenio = Convenio.UnimedPadrao,
            ConvenioCodigo = "Unimed"
        });
        await _repo.SalvarAsync();

        var linha = (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().ContainSingle().Subject;

        linha.Producao.Should().Be(145m, "o pago não se soma à produção");
        linha.Recebido.Should().Be(500m);
        linha.Retido.Should().Be(30.75m);
        linha.RecebidoLiquido.Should().Be(469.25m);
        linha.Atendimentos.Should().Be(1);
    }

    [Fact]
    public async Task Convenio_so_com_pagamento_aparece_sem_atendimento_e_sem_media()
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
        linha.Recebido.Should().Be(300m);
        linha.ProducaoPorAtendimento.Should().BeNull("média sobre zero atendimento é invenção");
    }

    [Fact]
    public async Task D111_codigo_fora_do_cadastro_aparece_pelo_codigo_e_nao_pelo_nome_da_familia()
    {
        // Homologação do PR 108: o pagamento gravado no texto "_convenioDoPagamento" (D67) virava uma
        // segunda linha com o nome da Unimed padrão, afirmando a operadora errada. A Previsão e os
        // Demonstrativos mostram o mesmo pagamento pelo código.
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await _repo.AdicionarLancamentoAsync(new LancamentoFinanceiro
        {
            Data = Dia,
            Tipo = TipoLancamento.Entrada,
            Status = StatusLancamento.Realizado,
            Descricao = "pagamento de teste",
            Valor = 10m,
            Convenio = Convenio.UnimedPadrao,
            ConvenioCodigo = "_convenioDoPagamento",
            DataPagamento = Dia
        });
        await _repo.SalvarAsync();

        var linhas = await _rentabilidade.PorConvenioAsync(Inicio, Fim);

        var semCadastro = linhas.Single(l => l.Codigo == "_convenioDoPagamento");
        semCadastro.Convenio.Should().Be("_convenioDoPagamento");
        semCadastro.Convenio.Should().NotBe(CatalogoConvenios.Nome("_convenioDoPagamento"), "o nome da família seria outra operadora");
        semCadastro.Recebido.Should().Be(10m);
        linhas.Single(l => l.Codigo == "Unimed").Atendimentos.Should().Be(1);
    }

    // ---------------- Valor por atendimento ----------------

    [Fact]
    public async Task Valor_por_atendimento_pela_tabela_torna_os_convenios_comparaveis()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 100m);
        await CriarPrecoAsync("Amil", TipoCodigo.Acupuntura, 120m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed");
        await SessaoAsync(Convenio.Amil, "Amil");

        var linhas = await _rentabilidade.PorConvenioAsync(Inicio, Fim);
        linhas.Select(l => l.Codigo).Should().ContainInOrder("Unimed", "Amil");   // pela produção total
        linhas.Single(l => l.Codigo == "Unimed").ProducaoPorAtendimento.Should().Be(100m);

        var resumo = await _rentabilidade.ResumoAsync(Inicio, Fim);
        resumo.MaisRentavel!.Codigo.Should().Be("Amil");
        resumo.MenosRentavel!.Codigo.Should().Be("Unimed");
        resumo.Atendimentos.Should().Be(4);
        resumo.Producao.Should().Be(420m);
    }

    // ---------------- Período ----------------

    [Fact]
    public async Task Periodo_e_o_do_atendimento()
    {
        await CriarPrecoAsync("Unimed", TipoCodigo.Acupuntura, 145m);
        await SessaoAsync(Convenio.UnimedPadrao, "Unimed", dia: new DateOnly(2025, 8, 20));

        (await _rentabilidade.PorConvenioAsync(Inicio, Fim)).Should().BeEmpty("a sessão é de agosto");
    }

    [Fact]
    public async Task Periodo_vazio_nao_quebra()
    {
        var resumo = await _rentabilidade.ResumoAsync(Inicio, Fim);

        resumo.Atendimentos.Should().Be(0);
        resumo.MaisRentavel.Should().BeNull();
        resumo.ProducaoPorAtendimento.Should().BeNull();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}
